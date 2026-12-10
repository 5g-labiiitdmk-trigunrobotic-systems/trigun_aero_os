using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>Translates SQLite errors into <see cref="PersistenceException"/> so callers never see driver codes.</summary>
internal static class SqliteErrors
{
    // Result codes from https://sqlite.org/rescode.html
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteCorrupt = 11;
    private const int SqliteFull = 13;
    private const int SqliteNotADatabase = 26;
    private const int ConstraintUnique = 2067;
    private const int ConstraintPrimaryKey = 1555;
    private const int ConstraintForeignKey = 787;

    public static async Task<T> TranslateAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            throw Translate(ex);
        }
        catch (DomainValidationException ex)
        {
            // A stored row that no longer satisfies domain rules is corrupt, not trusted.
            throw new PersistenceException(PersistenceErrorKind.Corrupt, "Stored data failed validation.", ex);
        }
    }

    public static async Task TranslateAsync(Func<Task> action) =>
        await TranslateAsync(async () =>
        {
            await action().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);

    public static PersistenceException Translate(SqliteException ex)
    {
        var kind = ex.SqliteExtendedErrorCode switch
        {
            ConstraintUnique or ConstraintPrimaryKey => PersistenceErrorKind.Duplicate,
            ConstraintForeignKey => PersistenceErrorKind.MissingReference,
            _ => ex.SqliteErrorCode switch
            {
                SqliteBusy or SqliteLocked => PersistenceErrorKind.Busy,
                SqliteCorrupt or SqliteNotADatabase => PersistenceErrorKind.Corrupt,
                SqliteFull => PersistenceErrorKind.StorageFull,
                _ => PersistenceErrorKind.Unknown,
            },
        };

        // The SQLite message names constraints and tables, never row values, so it is safe to keep.
        return new PersistenceException(kind, $"Database operation failed ({kind}).", ex);
    }
}
