namespace TrigunAeroOS.Application.Abstractions.Persistence;

/// <summary>Paging for list queries (blueprint 7.9). Page size is capped so no query loads an unbounded result.</summary>
public readonly record struct PageRequest
{
    public const int MaxPageSize = 500;

    public PageRequest(int offset, int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxPageSize);
        Offset = offset;
        Limit = limit;
    }

    public int Offset { get; }

    public int Limit { get; }

    public static PageRequest First(int limit = 100) => new(0, limit);
}
