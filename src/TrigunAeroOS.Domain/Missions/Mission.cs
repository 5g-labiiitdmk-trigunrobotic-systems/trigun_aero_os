using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Missions;

/// <summary>
/// A mission record with ordered waypoints (MIS-001 to MIS-003). Missions are data only:
/// nothing here uploads or executes anything on a vehicle.
/// </summary>
public sealed class Mission
{
    public const int MaxNameLength = 128;

    /// <summary>Engineering bound against runaway input, not a flight limit.</summary>
    public const int MaxWaypoints = 10_000;

    /// <summary>Version of the mission data shape. Bump it when waypoint fields change.</summary>
    public const int CurrentSchemaVersion = 1;

    private readonly List<Waypoint> _waypoints;

    private Mission(Guid id, Guid ownerUserId, Guid? vehicleId, string name, MissionStatus status, int schemaVersion, List<Waypoint> waypoints, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc)
    {
        Id = id;
        OwnerUserId = ownerUserId;
        VehicleId = vehicleId;
        Name = name;
        Status = status;
        SchemaVersion = schemaVersion;
        _waypoints = waypoints;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; }

    public Guid OwnerUserId { get; }

    /// <summary>The vehicle profile this mission targets, if chosen.</summary>
    public Guid? VehicleId { get; private set; }

    public string Name { get; private set; }

    public MissionStatus Status { get; private set; }

    public int SchemaVersion { get; }

    /// <summary>Waypoints in flight order. A waypoint's sequence number is its index.</summary>
    public IReadOnlyList<Waypoint> Waypoints => _waypoints;

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Mission Create(Guid id, Guid ownerUserId, string name, Guid? vehicleId, DateTimeOffset nowUtc)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        return new Mission(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(ownerUserId, nameof(OwnerUserId)),
            ValidateVehicle(vehicleId),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            MissionStatus.Draft,
            CurrentSchemaVersion,
            [],
            nowUtc,
            nowUtc);
    }

    public static Mission Rehydrate(
        Guid id,
        Guid ownerUserId,
        Guid? vehicleId,
        string name,
        MissionStatus status,
        int schemaVersion,
        IEnumerable<Waypoint> waypoints,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        Guard.Defined(status, nameof(Status));
        if (schemaVersion is < 1 or > CurrentSchemaVersion)
        {
            throw new DomainValidationException("Mission schema version is not supported by this build.");
        }

        var list = waypoints.ToList();
        if (list.Count > MaxWaypoints)
        {
            throw new DomainValidationException($"A mission may hold at most {MaxWaypoints} waypoints.");
        }

        return new Mission(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(ownerUserId, nameof(OwnerUserId)),
            ValidateVehicle(vehicleId),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            status,
            schemaVersion,
            list,
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)),
            Guard.Utc(updatedAtUtc, nameof(UpdatedAtUtc)));
    }

    public void Rename(string name, DateTimeOffset nowUtc)
    {
        EnsureEditable();
        Name = Guard.RequiredText(name, MaxNameLength, nameof(Name));
        Touch(nowUtc);
    }

    public void AssignVehicle(Guid? vehicleId, DateTimeOffset nowUtc)
    {
        EnsureEditable();
        VehicleId = ValidateVehicle(vehicleId);
        Touch(nowUtc);
    }

    public void AddWaypoint(Waypoint waypoint, DateTimeOffset nowUtc) => InsertWaypoint(_waypoints.Count, waypoint, nowUtc);

    public void InsertWaypoint(int index, Waypoint waypoint, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(waypoint);
        EnsureEditable();
        if (index < 0 || index > _waypoints.Count)
        {
            throw new DomainValidationException("Waypoint position is outside the mission.");
        }

        if (_waypoints.Count >= MaxWaypoints)
        {
            throw new DomainValidationException($"A mission may hold at most {MaxWaypoints} waypoints.");
        }

        _waypoints.Insert(index, waypoint);
        Touch(nowUtc);
    }

    public void ReplaceWaypoint(int index, Waypoint waypoint, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(waypoint);
        EnsureEditable();
        EnsureIndex(index);
        _waypoints[index] = waypoint;
        Touch(nowUtc);
    }

    public void RemoveWaypointAt(int index, DateTimeOffset nowUtc)
    {
        EnsureEditable();
        EnsureIndex(index);
        _waypoints.RemoveAt(index);
        Touch(nowUtc);
    }

    public void MoveWaypoint(int fromIndex, int toIndex, DateTimeOffset nowUtc)
    {
        EnsureEditable();
        EnsureIndex(fromIndex);
        EnsureIndex(toIndex);
        var item = _waypoints[fromIndex];
        _waypoints.RemoveAt(fromIndex);
        _waypoints.Insert(toIndex, item);
        Touch(nowUtc);
    }

    /// <summary>Archives the mission (MIS-001). Archived missions are read-only.</summary>
    public void Archive(DateTimeOffset nowUtc)
    {
        EnsureEditable();
        Status = MissionStatus.Archived;
        Touch(nowUtc);
    }

    /// <summary>Creates an editable Draft copy with a new id, owner and name (MIS-001).</summary>
    public Mission Duplicate(Guid newId, Guid newOwnerUserId, string newName, DateTimeOffset nowUtc)
    {
        var copy = Create(newId, newOwnerUserId, newName, VehicleId, nowUtc);
        copy._waypoints.AddRange(_waypoints);
        return copy;
    }

    private void EnsureEditable()
    {
        if (Status == MissionStatus.Archived)
        {
            throw new DomainValidationException("Archived missions cannot be changed. Duplicate the mission to edit it.");
        }
    }

    private void EnsureIndex(int index)
    {
        if (index < 0 || index >= _waypoints.Count)
        {
            throw new DomainValidationException("Waypoint position is outside the mission.");
        }
    }

    private void Touch(DateTimeOffset nowUtc) => UpdatedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));

    private static Guid? ValidateVehicle(Guid? vehicleId) =>
        vehicleId == Guid.Empty ? throw new DomainValidationException("VehicleId must not be empty when set.") : vehicleId;
}
