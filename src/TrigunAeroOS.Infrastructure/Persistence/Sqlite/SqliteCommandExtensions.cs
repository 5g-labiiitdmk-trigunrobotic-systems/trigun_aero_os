using Microsoft.Data.Sqlite;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>Helpers that keep repository code short. All SQL is parameterized (blueprint 7.9, CA2100).</summary>
internal static class SqliteCommandExtensions
{
    public static SqliteCommand Command(this SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
#pragma warning disable CA2100 // Callers pass compile-time constant SQL; values always go through parameters.
        command.CommandText = sql;
#pragma warning restore CA2100
        return command;
    }

    public static SqliteCommand With(this SqliteCommand command, string name, object value)
    {
        command.Parameters.AddWithValue(name, value);
        return command;
    }
}
