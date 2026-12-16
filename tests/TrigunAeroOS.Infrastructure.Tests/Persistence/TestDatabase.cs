using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

/// <summary>A real SQLite database in a fresh temporary folder. No shared state between tests.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private TestDatabase(string root)
    {
        Root = root;
        Reopen();
    }

    public string Root { get; }

    public AppDataPaths Paths { get; private set; } = null!;

    public SqliteConnectionFactory ConnectionFactory { get; private set; } = null!;

    public IUnitOfWorkFactory UnitOfWork { get; private set; } = null!;

    public SqliteDatabaseMaintenance Maintenance { get; private set; } = null!;

    /// <param name="initialize">Whether to create the schema.</param>
    /// <param name="parentDirectory">Where to create the database folder; a new temporary folder when null.</param>
    public static async Task<TestDatabase> CreateAsync(bool initialize = true, string? parentDirectory = null)
    {
        var root = parentDirectory is null
            ? Directory.CreateTempSubdirectory("trigun-db-").FullName
            : Directory.CreateDirectory(Path.Combine(parentDirectory, "trigun-db-" + Guid.NewGuid().ToString("N"))).FullName;
        var db = new TestDatabase(root);
        if (initialize)
        {
            await db.Maintenance.InitializeAsync(CancellationToken.None);
        }

        return db;
    }

    /// <summary>Drops pooled connections and builds new service instances, like an application restart.</summary>
    public void Reopen()
    {
        SqliteConnection.ClearAllPools();
        Paths = new AppDataPaths(Root, "Data/test.db");
        ConnectionFactory = new SqliteConnectionFactory(Paths.DatabaseFile);
        UnitOfWork = new SqliteUnitOfWorkFactory(ConnectionFactory);
        Maintenance = new SqliteDatabaseMaintenance(ConnectionFactory, Paths, TimeProvider.System, NullLogger<SqliteDatabaseMaintenance>.Instance);
    }

    public async Task ExecuteRawAsync(string sql)
    {
        await using var connection = await ConnectionFactory.OpenAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Test-only SQL.
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await ConnectionFactory.OpenAsync(CancellationToken.None);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Test-only SQL.
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync();
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a lingering handle on Windows must not fail the test itself.
        }

        return ValueTask.CompletedTask;
    }
}
