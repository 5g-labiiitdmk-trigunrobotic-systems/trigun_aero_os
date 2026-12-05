using Microsoft.Data.Sqlite;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Opens SQLite connections with the project's safety settings (blueprint 8.1):
/// foreign keys on, a busy timeout instead of instant lock failures, and full fsync on commit so
/// committed records survive power loss.
/// </summary>
public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(string databaseFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseFile);
        DatabaseFile = databaseFile;
        _connectionString = BuildConnectionString(databaseFile, SqliteOpenMode.ReadWriteCreate);
    }

    public string DatabaseFile { get; }

    public static string BuildConnectionString(string databaseFile, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = databaseFile,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 30,
        }.ToString();

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ApplyPragmasAsync(connection, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Closes idle pooled connections to this database so the file is no longer held open.
    /// Needed on Windows before the file can be inspected, copied or replaced.
    /// </summary>
    public void ReleasePooledConnections()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
    }

    internal static async Task ApplyPragmasAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        // Wait up to 5 s for a competing writer rather than failing at once.
        command.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA synchronous = FULL;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
