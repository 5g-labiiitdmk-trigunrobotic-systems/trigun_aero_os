using System.Text.Json;
using System.Text.RegularExpressions;
using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Audit;

/// <summary>
/// An append-only audit record (IAM-005, MIS-007, SEC-007). Audit events are never edited or deleted
/// by the application. Details must not contain secrets; callers pass only safe, structured facts.
/// </summary>
public sealed partial class AuditEvent
{
    public const int MaxEventTypeLength = 64;
    public const int MaxEntityTypeLength = 64;
    public const int MaxEntityIdLength = 64;
    public const int MaxDetailsLength = 8 * 1024;

    private AuditEvent(Guid id, Guid? userId, string eventType, string? entityType, string? entityId, DateTimeOffset occurredAtUtc, string? detailsJson)
    {
        Id = id;
        UserId = userId;
        EventType = eventType;
        EntityType = entityType;
        EntityId = entityId;
        OccurredAtUtc = occurredAtUtc;
        DetailsJson = detailsJson;
    }

    public Guid Id { get; }

    /// <summary>The acting user, or null for system actions such as the startup recovery scan.</summary>
    public Guid? UserId { get; }

    /// <summary>Stable dotted event code, for example <c>mission.archived</c>.</summary>
    public string EventType { get; }

    public string? EntityType { get; }

    public string? EntityId { get; }

    public DateTimeOffset OccurredAtUtc { get; }

    /// <summary>Optional JSON object with safe details. Size-limited and checked to be a JSON object.</summary>
    public string? DetailsJson { get; }

    [GeneratedRegex("^[a-z][a-z0-9_]*(\\.[a-z][a-z0-9_]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex EventTypePattern();

    public static AuditEvent Create(Guid id, Guid? userId, string eventType, string? entityType, string? entityId, DateTimeOffset occurredAtUtc, string? detailsJson = null)
    {
        var type = Guard.RequiredText(eventType, MaxEventTypeLength, nameof(EventType));
        if (!EventTypePattern().IsMatch(type))
        {
            throw new DomainValidationException("EventType must be a lower-case dotted code such as 'mission.archived'.");
        }

        if (userId == Guid.Empty)
        {
            throw new DomainValidationException("UserId must not be empty when set.");
        }

        if (detailsJson is not null && detailsJson.Length > MaxDetailsLength)
        {
            throw new DomainValidationException($"Audit details must be at most {MaxDetailsLength} characters.");
        }

        if (!string.IsNullOrWhiteSpace(detailsJson) && !IsJsonObject(detailsJson))
        {
            throw new DomainValidationException("Audit details must be a JSON object.");
        }

        return new AuditEvent(
            Guard.NotEmpty(id, nameof(Id)),
            userId,
            type,
            Guard.OptionalText(entityType, MaxEntityTypeLength, nameof(EntityType)),
            Guard.OptionalText(entityId, MaxEntityIdLength, nameof(EntityId)),
            Guard.Utc(occurredAtUtc, nameof(OccurredAtUtc)),
            string.IsNullOrWhiteSpace(detailsJson) ? null : detailsJson);
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
