namespace TrigunAeroOS.Domain.Missions;

/// <summary>
/// What a waypoint altitude is measured from. An altitude without a reference is ambiguous,
/// so the domain requires one whenever an altitude is given.
/// </summary>
public enum AltitudeReference
{
    /// <summary>No altitude is specified.</summary>
    None = 0,

    /// <summary>Relative to the vehicle's home / take-off position.</summary>
    RelativeToHome = 1,

    /// <summary>Above mean sea level.</summary>
    AboveMeanSeaLevel = 2,

    /// <summary>Above the terrain directly below.</summary>
    AboveTerrain = 3,
}
