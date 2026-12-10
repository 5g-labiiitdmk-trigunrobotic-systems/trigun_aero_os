namespace TrigunAeroOS.Domain.Telemetry;

/// <summary>
/// The application's own telemetry vocabulary (TEL-003). Protocol adapters map their messages
/// onto these fields; nothing outside an adapter sees protocol-specific message types.
/// </summary>
public enum TelemetryField
{
    Heartbeat,
    Position,
    AltitudeMsl,
    AltitudeRelative,
    GroundSpeed,
    Heading,
    Roll,
    Pitch,
    BatteryVoltage,
    BatteryRemaining,
}

/// <summary>How far a displayed value can be trusted (blueprint 7.3). Never show Stale as current.</summary>
public enum TelemetryValidity
{
    /// <summary>Nothing received for this field since the connection started.</summary>
    Unknown = 0,

    /// <summary>The last value received was out of range, not a number, or otherwise unusable.</summary>
    Invalid = 1,

    /// <summary>A valid value was received, but it is older than the field's freshness threshold.</summary>
    Stale = 2,

    Valid = 3,
}
