using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>A migration script embedded in this assembly.</summary>
internal sealed record Migration(int Version, string Name, string Sql, string Checksum);

/// <summary>
/// Forward-only schema migrations (APP-005). Scripts are embedded resources named
/// <c>NNNN_description.sql</c>. Each runs in its own transaction and is recorded with a SHA-256
/// checksum; an applied script whose checksum no longer matches stops startup, because it means
/// the history was edited. A database newer than this build is refused rather than guessed at.
/// </summary>
internal static class SqliteMigrator
{
    private const string ResourcePrefix = "Migrations.";

    private static readonly Lazy<IReadOnlyList<Migration>> Embedded = new(LoadEmbedded);

    public static IReadOnlyList<Migration> Migrations => Embedded.Value;

    public static int LatestVersion => Migrations.Count == 0 ? 0 : Migrations[^1].Version;

    /// <summary>Reads the applied version, verifying recorded checksums. Returns 0 for an empty database.</summary>
    public static async Task<int> GetCurrentVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(connection, "schema_migrations", cancellationToken).ConfigureAwait(false))
        {
            return 0;
        }

        var applied = new List<(int Version, string Checksum)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT version, checksum FROM schema_migrations ORDER BY version;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                applied.Add((reader.GetInt32(0), reader.GetString(1)));
            }
        }

        foreach (var (version, checksum) in applied)
        {
            if (version > LatestVersion)
            {
                throw new PersistenceException(
                    PersistenceErrorKind.Corrupt,
                    $"The database schema (version {applied[^1].Version}) is newer than this build supports (version {LatestVersion}). Use a newer Trigun AeroOS build.");
            }

            var known = Migrations.FirstOrDefault(m => m.Version == version);
            if (known is null || !string.Equals(known.Checksum, checksum, StringComparison.Ordinal))
            {
                throw new PersistenceException(
                    PersistenceErrorKind.Corrupt,
                    $"Applied migration {version} does not match the migration shipped with this build.");
            }
        }

        return applied.Count == 0 ? 0 : applied[^1].Version;
    }

    /// <summary>Applies every migration newer than the current version. Returns the new version.</summary>
    public static async Task<int> MigrateAsync(SqliteConnection connection, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        await EnsureHistoryTableAsync(connection, cancellationToken).ConfigureAwait(false);
        var current = await GetCurrentVersionAsync(connection, cancellationToken).ConfigureAwait(false);

        foreach (var migration in Migrations.Where(m => m.Version > current))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
#pragma warning disable CA2100 // SQL comes from scripts embedded in this assembly, never from input.
                command.CommandText = migration.Sql;
#pragma warning restore CA2100
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var record = connection.CreateCommand())
            {
                record.Transaction = transaction;
                record.CommandText = "INSERT INTO schema_migrations (version, name, checksum, applied_at_utc) VALUES ($version, $name, $checksum, $applied);";
                record.Parameters.AddWithValue("$version", migration.Version);
                record.Parameters.AddWithValue("$name", migration.Name);
                record.Parameters.AddWithValue("$checksum", migration.Checksum);
                record.Parameters.AddWithValue("$applied", SqliteValues.ToText(timeProvider.GetUtcNow()));
                await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            current = migration.Version;
        }

        return current;
    }

    private static async Task EnsureHistoryTableAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version         INTEGER NOT NULL PRIMARY KEY,
                name            TEXT    NOT NULL,
                checksum        TEXT    NOT NULL,
                applied_at_utc  TEXT    NOT NULL
            ) STRICT;
            """;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string table, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        var count = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L);
        return count > 0;
    }

    private static List<Migration> LoadEmbedded()
    {
        var assembly = typeof(SqliteMigrator).Assembly;
        var migrations = new List<Migration>();

        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            var fileName = resource[ResourcePrefix.Length..];
            var underscore = fileName.IndexOf('_', StringComparison.Ordinal);
            if (underscore != 4 || !int.TryParse(fileName[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var version))
            {
                throw new InvalidOperationException($"Migration resource '{fileName}' must be named NNNN_description.sql.");
            }

            var sql = ReadResource(assembly, resource);
            var checksum = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
            migrations.Add(new Migration(version, Path.GetFileNameWithoutExtension(fileName), sql, checksum));
        }

        migrations.Sort((a, b) => a.Version.CompareTo(b.Version));
        for (var i = 0; i < migrations.Count; i++)
        {
            if (migrations[i].Version != i + 1)
            {
                throw new InvalidOperationException("Migration versions must start at 1 and have no gaps or duplicates.");
            }
        }

        return migrations;
    }

    private static string ReadResource(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"Missing migration resource '{name}'.");
        using var reader = new StreamReader(stream, Encoding.UTF8);

        // Normalise line endings so the checksum is the same on Windows and Linux checkouts.
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
