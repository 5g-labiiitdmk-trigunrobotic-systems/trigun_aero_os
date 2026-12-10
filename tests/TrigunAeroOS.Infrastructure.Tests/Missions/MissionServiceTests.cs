using System.Text.Json.Nodes;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Domain.Vehicles;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Missions;

/// <summary>Mission repository, validation and readiness over a real database (blueprint 13.3 "Mission planning").</summary>
public sealed class MissionServiceTests : IAsyncLifetime
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static readonly VehicleLimits Documented = new(120, AltitudeReference.RelativeToHome, 15, 50, [AltitudeReference.RelativeToHome], "Airframe manual rev C, 4.2");

    private SecurityHarness _h = null!;
    private MissionService _missions = null!;
    private VehicleService _vehicles = null!;

    public async Task InitializeAsync()
    {
        _h = await SecurityHarness.CreateAsync();
        await _h.SignInAdminAsync();
        (_missions, _vehicles) = Services(_h.Desk);
    }

    public async Task DisposeAsync() => await _h.DisposeAsync();

    private (MissionService, VehicleService) Services(Desk desk) =>
        (new MissionService(_h.Db.UnitOfWork, desk.Authorization, new TrigunAeroOS.Infrastructure.Gis.NtsGeometryService(), _h.Clock), new VehicleService(_h.Db.UnitOfWork, desk.Authorization, _h.Clock));

    private static Waypoint Wp(double lat, double alt = 50) => new(new GeoCoordinate(lat, 20), alt, AltitudeReference.RelativeToHome, 10);

    private async Task<(Guid Mission, Guid Vehicle)> ValidMissionAsync()
    {
        var vehicle = await _vehicles.CreateAsync("Quad 1", "multirotor", null, Documented, Ct);
        var mission = await _missions.CreateAsync("Survey A", vehicle, Ct);
        await _missions.SetWaypointsAsync(mission, [Wp(10), Wp(10.001), Wp(10.002)], Ct);
        return (mission, vehicle);
    }

    [Fact]
    public async Task Vehicle_limits_survive_a_save_and_reload()
    {
        var id = await _vehicles.CreateAsync("Quad 1", "multirotor", "trigun-sim/1", Documented, Ct);
        _h.Db.Reopen();
        (_missions, _vehicles) = Services(_h.Desk);
        var loaded = await _vehicles.GetAsync(id, Ct);
        Assert.Equal(Documented, loaded!.Limits);

        var plain = await _vehicles.CreateAsync("Quad 2", "multirotor", null, null, Ct);
        Assert.Equal(VehicleLimits.None, (await _vehicles.GetAsync(plain, Ct))!.Limits);
    }

    [Fact]
    public async Task A_mission_is_ready_only_after_a_passing_validation()
    {
        var (mission, _) = await ValidMissionAsync();
        Assert.False((await _missions.GetReadinessAsync(mission, Ct)).IsReady);

        var result = await _missions.ValidateAsync(mission, Ct);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Code)));

        var readiness = await _missions.GetReadinessAsync(mission, Ct);
        Assert.True(readiness.IsReady, readiness.Reason);
        Assert.Equal(result.ContentHash, readiness.LatestValidation!.ContentHash);
        Assert.Equal(result.Issues, readiness.LatestValidation.Issues);
    }

    [Fact]
    public async Task Editing_waypoints_after_validation_withdraws_readiness()
    {
        var (mission, _) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        await _missions.SetWaypointsAsync(mission, [Wp(10), Wp(10.005)], Ct);

        var readiness = await _missions.GetReadinessAsync(mission, Ct);
        Assert.False(readiness.IsReady);
        Assert.Contains("changed", readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Changing_the_vehicles_limits_after_validation_withdraws_readiness()
    {
        var (mission, vehicle) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        await _vehicles.SetLimitsAsync(vehicle, new VehicleLimits(40, AltitudeReference.RelativeToHome, 15, 50, null, "Airframe manual rev D, 4.2"), Ct);

        Assert.False((await _missions.GetReadinessAsync(mission, Ct)).IsReady);

        var again = await _missions.ValidateAsync(mission, Ct);
        Assert.Contains(again.Errors, e => e.Code == "vehicle.altitude_above_limit");
        var readiness = await _missions.GetReadinessAsync(mission, Ct);
        Assert.False(readiness.IsReady);
        Assert.Contains("errors", readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Archived_missions_are_never_ready()
    {
        var (mission, _) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        await _missions.ArchiveAsync(mission, Ct);
        Assert.False((await _missions.GetReadinessAsync(mission, Ct)).IsReady);
    }

    [Fact]
    public async Task Rule_set_changes_withdraw_readiness()
    {
        var (mission, _) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        await _h.Db.ExecuteRawAsync("UPDATE mission_validations SET rule_set_version = 'trigun-mission-rules/0';");

        var readiness = await _missions.GetReadinessAsync(mission, Ct);
        Assert.False(readiness.IsReady);
        Assert.Contains("rules", readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_then_import_gives_the_same_waypoints_as_a_new_draft()
    {
        var (mission, _) = await ValidMissionAsync();
        var json = await _missions.ExportAsync(mission, Ct);

        var imported = await _missions.ImportAsync(json, Ct);
        Assert.True(imported.Succeeded, string.Join("; ", imported.Errors));

        var original = await _missions.GetAsync(mission, Ct);
        var copy = await _missions.GetAsync(imported.MissionId!.Value, Ct);
        Assert.Equal(original!.Waypoints, copy!.Waypoints);
        Assert.Equal(MissionStatus.Draft, copy.Status);
        Assert.Null(copy.VehicleId);
        Assert.False((await _missions.GetReadinessAsync(copy.Id, Ct)).IsReady);
    }

    public static TheoryData<string, string> BadFiles => new()
    {
        { "duplicate sequence", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[{"sequence":0,"latitude":1,"longitude":1},{"sequence":0,"latitude":2,"longitude":2}]}""" },
        { "gap in sequence", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[{"sequence":0,"latitude":1,"longitude":1},{"sequence":2,"latitude":2,"longitude":2}]}""" },
        { "unknown property", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[],"command":"takeoff"}""" },
        { "latitude out of range", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[{"sequence":0,"latitude":95,"longitude":1}]}""" },
        { "wrong format", """{"format":"something-else","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[]}""" },
        { "future version", """{"format":"trigun-mission","formatVersion":2,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[]}""" },
        { "unknown altitude reference", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[{"sequence":0,"latitude":1,"longitude":1,"altitudeMeters":10,"altitudeReference":"Banana"}]}""" },
        { "number as string", """{"format":"trigun-mission","formatVersion":1,"name":"X","exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[{"sequence":0,"latitude":"1","longitude":1}]}""" },
        { "not JSON", "this is not json" },
        { "missing name", """{"format":"trigun-mission","formatVersion":1,"exportedAtUtc":"2026-12-05T00:00:00Z","waypoints":[]}""" },
    };

    [Theory]
    [MemberData(nameof(BadFiles))]
    public async Task Import_rejects_invalid_files_and_stores_nothing(string why, string json)
    {
        var result = await _missions.ImportAsync(json, Ct);

        Assert.False(result.Succeeded, why);
        Assert.NotEmpty(result.Errors);
        Assert.Empty(await _missions.ListAsync(includeArchived: true, new Application.Abstractions.Persistence.PageRequest(0, 50), Ct));
    }

    [Fact]
    public async Task Exported_file_names_the_format_and_has_no_vehicle_commands()
    {
        var (mission, _) = await ValidMissionAsync();
        var node = JsonNode.Parse(await _missions.ExportAsync(mission, Ct))!.AsObject();

        Assert.Equal("trigun-mission", (string?)node["format"]);
        Assert.Equal(1, (int?)node["formatVersion"]);
        Assert.Equal("Quad 1", (string?)node["vehicleName"]);
        Assert.Equal(["exportedAtUtc", "format", "formatVersion", "name", "vehicleName", "waypoints"], node.Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Validation_and_edits_are_audited()
    {
        var (mission, _) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        var count = (long)(await _h.Db.ScalarAsync("SELECT COUNT(*) FROM audit_events WHERE event_type LIKE 'mission.%';"))!;
        Assert.True(count >= 3);
    }

    [Fact]
    public async Task Viewer_can_read_but_not_edit_or_validate()
    {
        var (mission, _) = await ValidMissionAsync();
        var (_, viewerDesk) = await _h.CreateReadyUserAsync("viewer1", UserRole.Viewer, "viewer passphrase 1");
        var (viewerMissions, viewerVehicles) = Services(viewerDesk);

        Assert.NotNull(await viewerMissions.GetAsync(mission, Ct));
        Assert.NotNull((await viewerMissions.GetReadinessAsync(mission, Ct)).Reason);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => viewerMissions.RenameAsync(mission, "Hacked", Ct));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => viewerMissions.ValidateAsync(mission, Ct));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => viewerMissions.ImportAsync("{}", Ct));
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => viewerVehicles.SetLimitsAsync(Guid.NewGuid(), VehicleLimits.None, Ct));
        Assert.Equal(Permission.ManageVehicles, denied.Permission);
    }

    [Fact]
    public async Task Database_refuses_a_validation_row_that_claims_valid_with_errors()
    {
        var (mission, _) = await ValidMissionAsync();
        await _missions.ValidateAsync(mission, Ct);
        await Assert.ThrowsAnyAsync<Exception>(() => _h.Db.ExecuteRawAsync("UPDATE mission_validations SET is_valid = 1, error_count = 2;"));
    }
}
