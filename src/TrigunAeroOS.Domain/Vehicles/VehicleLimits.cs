using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Domain.Vehicles;

/// <summary>
/// Documented limits of a vehicle profile, used to check missions against it (MIS-005).
/// Every limit is optional and none has a default: the application never invents altitude,
/// speed or envelope limits (blueprint 7.4). Whoever enters a limit must say where it comes
/// from (for example "Airframe manual rev C, section 4"), so a reviewer can check it.
/// </summary>
public sealed record VehicleLimits
{
    public const int MaxSourceLength = 256;

    public VehicleLimits(
        double? maxAltitudeMeters,
        AltitudeReference maxAltitudeReference,
        double? maxSpeedMetersPerSecond,
        int? maxWaypoints,
        IEnumerable<AltitudeReference>? supportedAltitudeReferences,
        string? source)
    {
        if (maxAltitudeMeters is { } altitude && (!double.IsFinite(altitude) || altitude <= 0))
        {
            throw new DomainValidationException("Maximum altitude must be a positive number.");
        }

        Guard.Defined(maxAltitudeReference, nameof(MaxAltitudeReference));
        if ((maxAltitudeMeters is null) != (maxAltitudeReference == AltitudeReference.None))
        {
            throw new DomainValidationException("A maximum altitude needs the altitude reference it is measured from, and only then.");
        }

        if (maxSpeedMetersPerSecond is { } speed && (!double.IsFinite(speed) || speed <= 0))
        {
            throw new DomainValidationException("Maximum speed must be a positive number.");
        }

        if (maxWaypoints is { } count && (count < 1 || count > Mission.MaxWaypoints))
        {
            throw new DomainValidationException($"Maximum waypoint count must be between 1 and {Mission.MaxWaypoints}.");
        }

        var references = (supportedAltitudeReferences ?? []).Distinct().Order().ToArray();
        foreach (var reference in references)
        {
            Guard.Defined(reference, nameof(SupportedAltitudeReferences));
            if (reference == AltitudeReference.None)
            {
                throw new DomainValidationException("'None' is not an altitude reference a vehicle can support.");
            }
        }

        MaxAltitudeMeters = maxAltitudeMeters;
        MaxAltitudeReference = maxAltitudeReference;
        MaxSpeedMetersPerSecond = maxSpeedMetersPerSecond;
        MaxWaypoints = maxWaypoints;
        SupportedAltitudeReferences = references;
        Source = Guard.OptionalText(source, MaxSourceLength, nameof(Source));

        if (HasAnyLimit && Source is null)
        {
            throw new DomainValidationException("Say where the vehicle limits come from (document and section).");
        }
    }

    /// <summary>No documented limits. Profile checks are skipped and reported as such.</summary>
    public static VehicleLimits None { get; } = new(null, AltitudeReference.None, null, null, null, null);

    public double? MaxAltitudeMeters { get; }

    /// <summary>What <see cref="MaxAltitudeMeters"/> is measured from, as stated in the source document.</summary>
    public AltitudeReference MaxAltitudeReference { get; }

    public double? MaxSpeedMetersPerSecond { get; }

    public int? MaxWaypoints { get; }

    /// <summary>Empty means "not documented", not "none supported".</summary>
    public IReadOnlyList<AltitudeReference> SupportedAltitudeReferences { get; }

    public string? Source { get; }

    public bool HasAnyLimit =>
        MaxAltitudeMeters is not null || MaxSpeedMetersPerSecond is not null || MaxWaypoints is not null || SupportedAltitudeReferences.Count > 0;

    public bool Equals(VehicleLimits? other) =>
        other is not null
        && MaxAltitudeMeters == other.MaxAltitudeMeters
        && MaxAltitudeReference == other.MaxAltitudeReference
        && MaxSpeedMetersPerSecond == other.MaxSpeedMetersPerSecond
        && MaxWaypoints == other.MaxWaypoints
        && SupportedAltitudeReferences.SequenceEqual(other.SupportedAltitudeReferences)
        && string.Equals(Source, other.Source, StringComparison.Ordinal);

    public override int GetHashCode() => HashCode.Combine(MaxAltitudeMeters, MaxSpeedMetersPerSecond, MaxWaypoints, SupportedAltitudeReferences.Count, Source);
}
