using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Missions;

/// <summary>
/// One ordered mission point (MIS-002, MIS-003). Only structural rules are checked here.
/// Altitude and speed limits are not invented; they will come from vehicle profiles and
/// approved operational policy (blueprint 7.4).
/// </summary>
public sealed record Waypoint
{
    public Waypoint(GeoCoordinate coordinate, double? altitudeMeters = null, AltitudeReference altitudeReference = AltitudeReference.None, double? speedMetersPerSecond = null)
    {
        Guard.Defined(altitudeReference, nameof(AltitudeReference));

        if (altitudeMeters is { } altitude)
        {
            if (!double.IsFinite(altitude))
            {
                throw new DomainValidationException("Waypoint altitude must be a finite number.");
            }

            if (altitudeReference == AltitudeReference.None)
            {
                throw new DomainValidationException("Waypoint altitude needs an altitude reference.");
            }
        }
        else if (altitudeReference != AltitudeReference.None)
        {
            throw new DomainValidationException("Waypoint altitude reference is set but no altitude is given.");
        }

        if (speedMetersPerSecond is { } speed && (!double.IsFinite(speed) || speed < 0))
        {
            throw new DomainValidationException("Waypoint speed must be a finite, non-negative number.");
        }

        Coordinate = coordinate;
        AltitudeMeters = altitudeMeters;
        AltitudeReference = altitudeReference;
        SpeedMetersPerSecond = speedMetersPerSecond;
    }

    public GeoCoordinate Coordinate { get; }

    public double? AltitudeMeters { get; }

    public AltitudeReference AltitudeReference { get; }

    public double? SpeedMetersPerSecond { get; }
}
