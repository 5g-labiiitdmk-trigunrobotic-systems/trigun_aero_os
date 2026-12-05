namespace TrigunAeroOS.Application.Missions;

/// <summary>Audit codes for mission, vehicle and map changes (MIS-007).</summary>
public static class MissionEventTypes
{
    public const string MissionCreated = "mission.created";
    public const string MissionRenamed = "mission.renamed";
    public const string MissionVehicleChanged = "mission.vehicle_changed";
    public const string MissionWaypointsChanged = "mission.waypoints_changed";
    public const string MissionDuplicated = "mission.duplicated";
    public const string MissionArchived = "mission.archived";
    public const string MissionValidated = "mission.validated";
    public const string MissionImported = "mission.imported";
    public const string MissionExported = "mission.exported";
    public const string VehicleCreated = "vehicle.created";
    public const string VehicleUpdated = "vehicle.updated";
    public const string VehicleLimitsChanged = "vehicle.limits_changed";
    public const string MapLayerImported = "map_layer.imported";
    public const string MapLayerRejected = "map_layer.rejected";
}
