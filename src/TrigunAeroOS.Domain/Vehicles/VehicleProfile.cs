using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Vehicles;

/// <summary>
/// A named vehicle profile (VEH-001). Vehicle families and protocols are not chosen yet
/// (ADR-0006), so type and protocol are free-text labels rather than enums.
/// A profile is configuration only; it says nothing about a vehicle's health or readiness.
/// </summary>
public sealed class VehicleProfile
{
    public const int MaxNameLength = 128;
    public const int MaxTypeLength = 64;
    public const int MaxProtocolLength = 64;

    private VehicleProfile(Guid id, string name, string vehicleType, string? protocolProfile, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc)
    {
        Id = id;
        Name = name;
        VehicleType = vehicleType;
        ProtocolProfile = protocolProfile;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; }

    public string Name { get; private set; }

    /// <summary>Free-text vehicle class, for example "Quadcopter". Becomes a checked list once families are approved.</summary>
    public string VehicleType { get; private set; }

    /// <summary>Identifier of the documented protocol adapter to use, or null when none is assigned.</summary>
    public string? ProtocolProfile { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static VehicleProfile Create(Guid id, string name, string vehicleType, string? protocolProfile, DateTimeOffset nowUtc)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        return new VehicleProfile(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            Guard.RequiredText(vehicleType, MaxTypeLength, nameof(VehicleType)),
            Guard.OptionalText(protocolProfile, MaxProtocolLength, nameof(ProtocolProfile)),
            nowUtc,
            nowUtc);
    }

    public static VehicleProfile Rehydrate(Guid id, string name, string vehicleType, string? protocolProfile, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc) =>
        new(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            Guard.RequiredText(vehicleType, MaxTypeLength, nameof(VehicleType)),
            Guard.OptionalText(protocolProfile, MaxProtocolLength, nameof(ProtocolProfile)),
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)),
            Guard.Utc(updatedAtUtc, nameof(UpdatedAtUtc)));

    public void Update(string name, string vehicleType, string? protocolProfile, DateTimeOffset nowUtc)
    {
        Name = Guard.RequiredText(name, MaxNameLength, nameof(Name));
        VehicleType = Guard.RequiredText(vehicleType, MaxTypeLength, nameof(VehicleType));
        ProtocolProfile = Guard.OptionalText(protocolProfile, MaxProtocolLength, nameof(ProtocolProfile));
        UpdatedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));
    }
}
