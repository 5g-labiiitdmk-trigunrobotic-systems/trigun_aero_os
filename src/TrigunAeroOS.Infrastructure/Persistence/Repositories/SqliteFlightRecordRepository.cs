using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

/// <summary>Recorded telemetry. Rows are appended in batches inside the caller's transaction (LOG-003).</summary>
internal sealed class SqliteFlightRecordRepository(SqliteConnection connection, SqliteTransaction transaction) : IFlightRecordRepository
{
    private const string Columns = """
        session_id, record_index, received_at_utc, source_timestamp_utc, source_sequence, protocol_id, source_id, is_heartbeat,
        latitude, longitude, altitude_msl_m, altitude_rel_m, ground_speed_mps, heading_deg, roll_deg, pitch_deg, battery_v, battery_pct, rejected_fields
        """;

    private static readonly string[] ParameterNames =
    [
        "$session", "$index", "$received", "$source_ts", "$source_seq", "$protocol", "$source_id", "$heartbeat", "$lat", "$lon",
        "$alt_msl", "$alt_rel", "$speed", "$heading", "$roll", "$pitch", "$volt", "$pct", "$rejected",
    ];

    public Task AppendAsync(IReadOnlyList<FlightRecord> records, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(records);

            // One prepared statement reused for the whole batch.
            await using var command = connection.Command(transaction, $"""
                INSERT INTO telemetry_records ({Columns})
                VALUES ($session, $index, $received, $source_ts, $source_seq, $protocol, $source_id, $heartbeat,
                        $lat, $lon, $alt_msl, $alt_rel, $speed, $heading, $roll, $pitch, $volt, $pct, $rejected);
                """);
            var p = ParameterNames.Select(name => command.Parameters.Add(name, SqliteType.Text)).ToArray();
            foreach (var r in records)
            {
                var s = r.Sample;
                object[] values =
                [
                    ToText(r.SessionId), r.Index, ToText(s.ReceivedAtUtc), ToDb(s.SourceTimestampUtc), s.Sequence is { } q ? q : DBNull.Value,
                    s.ProtocolId, ToDb(s.SourceId), s.IsHeartbeat ? 1 : 0,
                    ToDb(s.Latitude), ToDb(s.Longitude), ToDb(s.AltitudeMslMeters), ToDb(s.AltitudeRelativeMeters), ToDb(s.GroundSpeedMetersPerSecond),
                    ToDb(s.HeadingDegrees), ToDb(s.RollDegrees), ToDb(s.PitchDegrees), ToDb(s.BatteryVoltage), ToDb(s.BatteryRemainingPercent),
                    string.Join(',', s.RejectedFields),
                ];
                for (var i = 0; i < values.Length; i++)
                {
                    p[i].Value = values[i];
                    p[i].SqliteType = values[i] switch
                    {
                        long or int => SqliteType.Integer,
                        double => SqliteType.Real,
                        _ => SqliteType.Text,
                    };
                }

                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        });

    public Task<IReadOnlyList<FlightRecord>> ReadAsync(Guid sessionId, long fromIndex, int limit, CancellationToken cancellationToken) =>
        QueryAsync(
            $"SELECT {Columns} FROM telemetry_records WHERE session_id = $session AND record_index >= $from ORDER BY record_index LIMIT $limit;",
            c => c.With("$session", ToText(sessionId)).With("$from", fromIndex).With("$limit", CheckLimit(limit)),
            cancellationToken);

    public Task<IReadOnlyList<FlightRecord>> ReadForReplayAsync(Guid sessionId, ReplayCursor? after, int limit, CancellationToken cancellationToken) =>
        QueryAsync(
            $"""
            SELECT {Columns} FROM telemetry_records
            WHERE session_id = $session
              AND ($after_ts IS NULL
                   OR coalesce(source_timestamp_utc, received_at_utc) > $after_ts
                   OR (coalesce(source_timestamp_utc, received_at_utc) = $after_ts AND record_index > $after_index))
            ORDER BY coalesce(source_timestamp_utc, received_at_utc), record_index
            LIMIT $limit;
            """,
            c => c.With("$session", ToText(sessionId))
                .With("$after_ts", after is { } a ? ToText(a.SortTimeUtc) : DBNull.Value)
                .With("$after_index", after?.Index ?? -1L)
                .With("$limit", CheckLimit(limit)),
            cancellationToken);

    public Task<FlightRecordSequence> GetSequenceAsync(Guid sessionId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, "SELECT count(*), min(record_index), max(record_index) FROM telemetry_records WHERE session_id = $session;")
                .With("$session", ToText(sessionId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            return new FlightRecordSequence(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2));
        });

    public Task<FlightSessionSummary> SummarizeAsync(Guid sessionId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            // Aggregates run in SQLite; no rows are loaded into memory (blueprint 7.9).
            await using var command = connection.Command(transaction, """
                SELECT count(*), min(received_at_utc), max(received_at_utc), count(latitude),
                       min(latitude), min(longitude), max(latitude), max(longitude),
                       max(altitude_rel_m), max(altitude_msl_m), max(ground_speed_mps), min(battery_pct),
                       sum(CASE WHEN rejected_fields <> '' THEN 1 ELSE 0 END)
                FROM telemetry_records WHERE session_id = $session;
                """).With("$session", ToText(sessionId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            return new FlightSessionSummary(
                sessionId,
                reader.GetInt64(0),
                ReadNullableTimestamp(reader, 1),
                ReadNullableTimestamp(reader, 2),
                reader.GetInt64(3),
                ReadNullableDouble(reader, 4),
                ReadNullableDouble(reader, 5),
                ReadNullableDouble(reader, 6),
                ReadNullableDouble(reader, 7),
                ReadNullableDouble(reader, 8),
                ReadNullableDouble(reader, 9),
                ReadNullableDouble(reader, 10),
                ReadNullableDouble(reader, 11),
                reader.IsDBNull(12) ? 0 : reader.GetInt64(12));
        });

    private static int CheckLimit(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 10_000);
        return limit;
    }

    private Task<IReadOnlyList<FlightRecord>> QueryAsync(string sql, Action<SqliteCommand> bind, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<FlightRecord>>(async () =>
        {
            await using var command = connection.Command(transaction, sql);
            bind(command);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<FlightRecord>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(Read(reader));
            }

            return list;
        });

    private static FlightRecord Read(SqliteDataReader r)
    {
        var rejected = r.GetString(18);
        var sample = new TelemetrySample
        {
            ReceivedAtUtc = ReadTimestamp(r, 2),
            SourceTimestampUtc = ReadNullableTimestamp(r, 3),
            Sequence = r.IsDBNull(4) ? null : checked((int)r.GetInt64(4)),
            ProtocolId = r.GetString(5),
            SourceId = ReadNullableString(r, 6),
            IsHeartbeat = r.GetInt64(7) == 1,
            Latitude = ReadNullableDouble(r, 8),
            Longitude = ReadNullableDouble(r, 9),
            AltitudeMslMeters = ReadNullableDouble(r, 10),
            AltitudeRelativeMeters = ReadNullableDouble(r, 11),
            GroundSpeedMetersPerSecond = ReadNullableDouble(r, 12),
            HeadingDegrees = ReadNullableDouble(r, 13),
            RollDegrees = ReadNullableDouble(r, 14),
            PitchDegrees = ReadNullableDouble(r, 15),
            BatteryVoltage = ReadNullableDouble(r, 16),
            BatteryRemainingPercent = ReadNullableDouble(r, 17),
            RejectedFields = rejected.Length == 0 ? [] : [.. rejected.Split(',').Select(ParseField)],
        };
        return new FlightRecord(ReadGuid(r, 0), r.GetInt64(1), sample);
    }

    private static TelemetryField ParseField(string text) =>
        Enum.TryParse<TelemetryField>(text, ignoreCase: false, out var f) && Enum.IsDefined(f)
            ? f
            : throw new PersistenceException(PersistenceErrorKind.Corrupt, "A recorded telemetry row lists an unknown field.");
}
