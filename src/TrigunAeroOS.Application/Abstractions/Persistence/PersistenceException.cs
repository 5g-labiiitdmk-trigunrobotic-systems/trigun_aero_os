namespace TrigunAeroOS.Application.Abstractions.Persistence;

/// <summary>Why a persistence operation failed, in terms the application can act on.</summary>
public enum PersistenceErrorKind
{
    Unknown = 0,

    /// <summary>A unique rule was broken, for example a duplicate username.</summary>
    Duplicate = 1,

    /// <summary>A referenced record does not exist, for example a mission owner.</summary>
    MissingReference = 2,

    /// <summary>The record to update does not exist.</summary>
    NotFound = 3,

    /// <summary>Another process holds the database lock for too long.</summary>
    Busy = 4,

    /// <summary>Stored data failed validation or an integrity check.</summary>
    Corrupt = 5,

    /// <summary>The disk or database is full.</summary>
    StorageFull = 6,
}

/// <summary>
/// A storage failure translated out of the database driver, so application code never depends on
/// SQLite error codes. Messages carry no record contents.
/// </summary>
public sealed class PersistenceException : Exception
{
    public PersistenceException()
    {
    }

    public PersistenceException(string message)
        : base(message)
    {
    }

    public PersistenceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PersistenceException(PersistenceErrorKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public PersistenceErrorKind Kind { get; }
}
