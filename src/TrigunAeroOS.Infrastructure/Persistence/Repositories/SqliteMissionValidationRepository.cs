using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteMissionValidationRepository(SqliteConnection connection, SqliteTransaction transaction) : IMissionValidationRepository
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public Task AddAsync(MissionValidationResult result, Guid validatedByUserId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(result);
            await using var command = connection.Command(transaction, """
                INSERT INTO mission_validations (mission_id, content_hash, rule_set_version, is_valid, error_count, warning_count, issues_json, checked_at_utc, validated_by_user_id)
                VALUES ($mission, $hash, $rules, $valid, $errors, $warnings, $issues, $checked, $user);
                """)
                .With("$mission", ToText(result.MissionId))
                .With("$hash", result.ContentHash)
                .With("$rules", result.RuleSetVersion)
                .With("$valid", result.IsValid ? 1 : 0)
                .With("$errors", result.Errors.Count)
                .With("$warnings", result.Warnings.Count)
                .With("$issues", JsonSerializer.Serialize(result.Issues, Json))
                .With("$checked", ToText(result.CheckedAtUtc))
                .With("$user", ToText(validatedByUserId));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task<MissionValidationResult?> GetLatestAsync(Guid missionId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, """
                SELECT mission_id, content_hash, rule_set_version, checked_at_utc, issues_json
                FROM mission_validations WHERE mission_id = $mission ORDER BY id DESC LIMIT 1;
                """).With("$mission", ToText(missionId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            List<ValidationIssue>? issues;
            try
            {
                issues = JsonSerializer.Deserialize<List<ValidationIssue>>(reader.GetString(4), Json);
            }
            catch (JsonException)
            {
                issues = null;
            }

            return issues is null
                ? throw new PersistenceException(PersistenceErrorKind.Corrupt, "A stored validation result could not be read.")
                : new MissionValidationResult(ReadGuid(reader, 0), reader.GetString(1), reader.GetString(2), ReadTimestamp(reader, 3), issues);
        });
}
