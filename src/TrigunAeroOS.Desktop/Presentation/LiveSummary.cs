using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Video;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>
/// Turns the live state of the services into the words and colours on screen. Pure functions, so
/// the rules ("stale data is never shown as good") are tested without a window.
/// </summary>
public static class LiveSummary
{
    public static StatusItem Link(ConnectionState state) => state switch
    {
        ConnectionState.Connected => new("Link", "Connected", Tone.Good),
        ConnectionState.Degraded => new("Link", "Degraded", Tone.Warning),
        ConnectionState.Connecting => new("Link", "Connecting", Tone.Warning),
        ConnectionState.Disconnecting => new("Link", "Disconnecting", Tone.Neutral),
        ConnectionState.Faulted => new("Link", "Lost", Tone.Bad),
        _ => new("Link", "Not connected", Tone.Neutral),
    };

    public static StatusItem Field(string label, FieldReading reading, string validText)
    {
        ArgumentNullException.ThrowIfNull(reading);
        return reading.Validity switch
        {
            TelemetryValidity.Valid => new(label, validText, Tone.Good),
            TelemetryValidity.Stale => new(label, "Stale", Tone.Warning),
            TelemetryValidity.Invalid => new(label, "Invalid", Tone.Bad),
            _ => new(label, "No data", Tone.Neutral),
        };
    }

    public static StatusItem Battery(FieldReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        if (reading.Validity != TelemetryValidity.Valid || reading.Value is not { } pct)
        {
            return Field("Battery", reading, string.Empty);
        }

        // Display thresholds only. They are not vehicle limits and trigger no action (ADR-0006).
        var tone = pct >= 30 ? Tone.Good : pct >= 15 ? Tone.Warning : Tone.Bad;
        return new("Battery", Display.Number(pct, "%", 0), tone);
    }

    public static StatusItem Recording(RecorderStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.State switch
        {
            RecorderState.Recording when status.RecordsDropped > 0 => new("Data recording", $"Active, {status.RecordsDropped} dropped", Tone.Warning),
            RecorderState.Recording => new("Data recording", "Active", Tone.Good),
            RecorderState.Stopping => new("Data recording", "Stopping", Tone.Neutral),
            RecorderState.Failed => new("Data recording", "Failed", Tone.Bad),
            _ => new("Data recording", "Off", Tone.Neutral),
        };
    }

    public static StatusItem Video(VideoHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return health.State switch
        {
            VideoStreamState.Streaming => new("Camera", "Streaming", Tone.Good),
            VideoStreamState.Connecting => new("Camera", "Connecting", Tone.Warning),
            VideoStreamState.Stalled => new("Camera", "Stalled", Tone.Warning),
            VideoStreamState.Faulted => new("Camera", "Lost", Tone.Bad),
            _ => new("Camera", "Off", Tone.Neutral),
        };
    }

    /// <summary>The overall badge: the worst tone among the items, ignoring ones that are simply off.</summary>
    public static Tone Overall(IEnumerable<StatusItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var tones = items.Select(i => i.Tone).ToList();
        return tones.Contains(Tone.Bad) ? Tone.Bad : tones.Contains(Tone.Warning) ? Tone.Warning : Tone.Good;
    }
}
