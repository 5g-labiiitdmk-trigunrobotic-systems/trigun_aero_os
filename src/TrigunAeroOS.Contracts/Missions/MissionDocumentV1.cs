namespace TrigunAeroOS.Contracts.Missions;

/// <summary>
/// Trigun AeroOS native mission file, version 1 (MIS-006). A documented JSON shape owned by this
/// project; see docs/formats/mission-v1.md. It is a planning record only and contains nothing a
/// vehicle could execute. Unknown properties are rejected on import.
/// </summary>
public sealed class MissionDocumentV1
{
    public const string FormatName = "trigun-mission";
    public const int Version = 1;

    public string Format { get; set; } = FormatName;

    public int FormatVersion { get; set; } = Version;

    public string Name { get; set; } = string.Empty;

    /// <summary>Display name of the vehicle profile at export time. Informational; profiles are matched by the user on import.</summary>
    public string? VehicleName { get; set; }

    public DateTimeOffset? ExportedAtUtc { get; set; }

    public List<WaypointDocumentV1> Waypoints { get; set; } = [];
}

public sealed class WaypointDocumentV1
{
    /// <summary>0-based position in flight order. Must be unique and contiguous.</summary>
    public int Sequence { get; set; }

    /// <summary>WGS 84 degrees.</summary>
    public double Latitude { get; set; }

    /// <summary>WGS 84 degrees.</summary>
    public double Longitude { get; set; }

    public double? AltitudeMeters { get; set; }

    /// <summary>One of RelativeToHome, AboveMeanSeaLevel, AboveTerrain; required with an altitude.</summary>
    public string? AltitudeReference { get; set; }

    public double? SpeedMetersPerSecond { get; set; }
}
