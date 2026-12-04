using System.Globalization;
using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>
/// One place for converting between .NET values and their stored text form, so every table uses
/// the same representation (blueprint 8.1: consistent UTC timestamps).
/// </summary>
internal static class SqliteValues
{
    /// <summary>Fixed-width, lexically sortable UTC timestamp, for example 2026-12-04T14:15:45.1234567Z.</summary>
    public const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public static string ToText(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    public static object ToDb(Guid? id) => id is { } value ? ToText(value) : DBNull.Value;

    public static string ToText(DateTimeOffset utc) =>
        utc.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    public static object ToDb(DateTimeOffset? utc) => utc is { } value ? ToText(value) : DBNull.Value;

    public static object ToDb(string? text) => text is null ? DBNull.Value : text;

    public static object ToDb(double? number) => number is { } value ? value : DBNull.Value;

    public static string ToText<TEnum>(TEnum value)
        where TEnum : struct, Enum => value.ToString();

    public static Guid ReadGuid(SqliteDataReader reader, int ordinal) =>
        Guid.TryParseExact(reader.GetString(ordinal), "D", out var id)
            ? id
            : throw Corrupt("an identifier");

    public static Guid? ReadNullableGuid(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : ReadGuid(reader, ordinal);

    public static DateTimeOffset ReadTimestamp(SqliteDataReader reader, int ordinal) =>
        DateTimeOffset.TryParseExact(
            reader.GetString(ordinal),
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var value)
            ? value
            : throw Corrupt("a timestamp");

    public static DateTimeOffset? ReadNullableTimestamp(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : ReadTimestamp(reader, ordinal);

    public static string? ReadNullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    public static double? ReadNullableDouble(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);

    public static TEnum ReadEnum<TEnum>(SqliteDataReader reader, int ordinal)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(reader.GetString(ordinal), ignoreCase: false, out var value) && Enum.IsDefined(value)
            ? value
            : throw Corrupt("a status or type value");

    private static PersistenceException Corrupt(string what) =>
        new(PersistenceErrorKind.Corrupt, $"Stored data contains {what} that could not be read.");
}
