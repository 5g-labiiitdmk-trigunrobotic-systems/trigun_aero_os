namespace TrigunAeroOS.Domain.Common;

/// <summary>Small helpers that enforce common invariants and throw <see cref="DomainValidationException"/>.</summary>
public static class Guard
{
    /// <summary>Requires a non-empty, trimmed name no longer than <paramref name="maxLength"/>. Returns the trimmed value.</summary>
    public static string RequiredText(string? value, int maxLength, string field)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException($"{field} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException($"{field} must be at most {maxLength} characters.");
        }

        if (trimmed.Any(char.IsControl))
        {
            throw new DomainValidationException($"{field} must not contain control characters.");
        }

        return trimmed;
    }

    /// <summary>Like <see cref="RequiredText"/>, but null or blank returns null.</summary>
    public static string? OptionalText(string? value, int maxLength, string field) =>
        string.IsNullOrWhiteSpace(value) ? null : RequiredText(value, maxLength, field);

    public static Guid NotEmpty(Guid id, string field) =>
        id == Guid.Empty ? throw new DomainValidationException($"{field} must not be empty.") : id;

    /// <summary>Requires a UTC timestamp. Stored timestamps are always UTC (blueprint 8.1).</summary>
    public static DateTimeOffset Utc(DateTimeOffset value, string field) =>
        value.Offset == TimeSpan.Zero ? value : throw new DomainValidationException($"{field} must be in UTC.");

    public static void Defined<TEnum>(TEnum value, string field)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new DomainValidationException($"{field} has an unknown value.");
        }
    }
}
