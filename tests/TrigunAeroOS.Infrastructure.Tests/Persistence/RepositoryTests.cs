using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Domain.Vehicles;
using static TrigunAeroOS.Infrastructure.Tests.Persistence.TestDatabase;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

public sealed class RepositoryTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task User_round_trip_and_update()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db, "Pilot.One");

        var byName = await Seed.ReadAsync(db, u => u.Users.GetByUsernameAsync("pilot.one", Ct));
        Assert.NotNull(byName);
        Assert.Equal(user.Id, byName.Id);
        Assert.Equal(user.CreatedAtUtc, byName.CreatedAtUtc);

        byName.ChangeRole(UserRole.Planner, T0.AddHours(1));
        byName.Deactivate(T0.AddHours(1));
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Users.UpdateAsync(byName, Ct);
            await uow.CommitAsync(Ct);
        }

        var reloaded = await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct));
        Assert.Equal(UserRole.Planner, reloaded!.Role);
        Assert.False(reloaded.IsActive);
        Assert.Equal(T0.AddHours(1), reloaded.UpdatedAtUtc);
    }

    [Fact]
    public async Task Usernames_are_unique_ignoring_case()
    {
        await using var db = await TestDatabase.CreateAsync();
        await Seed.UserAsync(db, "operator");

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => Seed.UserAsync(db, "OPERATOR"));
        Assert.Equal(PersistenceErrorKind.Duplicate, ex.Kind);
    }

    [Fact]
    public async Task Updating_a_missing_row_reports_not_found()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var uow = await db.UnitOfWork.BeginAsync(Ct);

        var ex = await Assert.ThrowsAsync<PersistenceException>(() =>
            uow.Vehicles.UpdateAsync(VehicleProfile.Create(Guid.NewGuid(), "X", "Y", null, T0), Ct));
        Assert.Equal(PersistenceErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public async Task Mission_round_trips_with_ordered_waypoints_and_optional_fields()
    {
        await using var db = await TestDatabase.CreateAsync();
        var owner = await Seed.UserAsync(db);
        var vehicle = await Seed.VehicleAsync(db);

        var mission = Mission.Create(Guid.NewGuid(), owner.Id, "Survey", vehicle.Id, T0);
        mission.AddWaypoint(new Waypoint(new GeoCoordinate(12.9716, 77.5946)), T0);
        mission.AddWaypoint(new Waypoint(new GeoCoordinate(-33.8688, 151.2093), 120.5, AltitudeReference.RelativeToHome, 8.25), T0);
        mission.AddWaypoint(new Waypoint(new GeoCoordinate(90, -180), -10, AltitudeReference.AboveMeanSeaLevel), T0);

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Missions.AddAsync(mission, Ct);
            await uow.CommitAsync(Ct);
        }

        var loaded = await Seed.ReadAsync(db, u => u.Missions.GetByIdAsync(mission.Id, Ct));
        Assert.NotNull(loaded);
        Assert.Equal(mission.Waypoints, loaded.Waypoints);
        Assert.Equal(vehicle.Id, loaded.VehicleId);
        Assert.Equal(MissionStatus.Draft, loaded.Status);
    }

    [Fact]
    public async Task Mission_update_replaces_waypoints_and_list_hides_archived()
    {
        await using var db = await TestDatabase.CreateAsync();
        var owner = await Seed.UserAsync(db);
        var mission = Mission.Create(Guid.NewGuid(), owner.Id, "A", null, T0);
        mission.AddWaypoint(new Waypoint(new GeoCoordinate(1, 1)), T0);
        mission.AddWaypoint(new Waypoint(new GeoCoordinate(2, 2)), T0);

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Missions.AddAsync(mission, Ct);
            await uow.CommitAsync(Ct);
        }

        mission.RemoveWaypointAt(0, T0.AddMinutes(1));
        mission.Archive(T0.AddMinutes(2));
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Missions.UpdateAsync(mission, Ct);
            await uow.CommitAsync(Ct);
        }

        var loaded = await Seed.ReadAsync(db, u => u.Missions.GetByIdAsync(mission.Id, Ct));
        Assert.Single(loaded!.Waypoints);
        Assert.Equal(2, loaded.Waypoints[0].Coordinate.Latitude);
        Assert.Equal(MissionStatus.Archived, loaded.Status);

        Assert.Empty(await Seed.ReadAsync(db, u => u.Missions.ListAsync(includeArchived: false, PageRequest.First(), Ct)));
        var all = await Seed.ReadAsync(db, u => u.Missions.ListAsync(includeArchived: true, PageRequest.First(), Ct));
        Assert.Equal(1, Assert.Single(all).WaypointCount);
    }

    [Fact]
    public async Task Mission_with_unknown_owner_is_rejected_by_foreign_key()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var uow = await db.UnitOfWork.BeginAsync(Ct);

        var ex = await Assert.ThrowsAsync<PersistenceException>(() =>
            uow.Missions.AddAsync(Mission.Create(Guid.NewGuid(), Guid.NewGuid(), "Orphan", null, T0), Ct));
        Assert.Equal(PersistenceErrorKind.MissingReference, ex.Kind);
    }

    [Fact]
    public async Task Uncommitted_work_is_rolled_back()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = User.Create(Guid.NewGuid(), "temp", "Temp", UserRole.Viewer, T0);

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Users.AddAsync(user, Ct);
        }

        Assert.Null(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct)));
    }

    [Fact]
    public async Task Mission_and_audit_commit_together_or_not_at_all()
    {
        await using var db = await TestDatabase.CreateAsync();
        var owner = await Seed.UserAsync(db);
        var mission = Mission.Create(Guid.NewGuid(), owner.Id, "Atomic", null, T0);

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Missions.AddAsync(mission, Ct);

            // Fails: unknown user id violates the audit foreign key.
            await Assert.ThrowsAsync<PersistenceException>(() =>
                uow.AuditEvents.AppendAsync(AuditEvent.Create(Guid.NewGuid(), Guid.NewGuid(), "mission.created", "mission", mission.Id.ToString(), T0), Ct));
        }

        Assert.Null(await Seed.ReadAsync(db, u => u.Missions.GetByIdAsync(mission.Id, Ct)));
    }

    [Fact]
    public async Task Data_survives_restart()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);

        db.Reopen();
        await db.Maintenance.InitializeAsync(Ct);

        Assert.NotNull(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct)));
    }

    [Fact]
    public async Task Audit_events_are_append_only_even_with_raw_sql()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.AuditEvents.AppendAsync(AuditEvent.Create(Guid.NewGuid(), null, "system.started", null, null, T0, """{"ok":true}"""), Ct);
            await uow.CommitAsync(Ct);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => db.ExecuteRawAsync("UPDATE audit_events SET event_type = 'x.y';"));
        await Assert.ThrowsAnyAsync<Exception>(() => db.ExecuteRawAsync("DELETE FROM audit_events;"));

        var events = await Seed.ReadAsync(db, u => u.AuditEvents.ListAsync(T0, T0.AddSeconds(1), PageRequest.First(), Ct));
        Assert.Equal("system.started", Assert.Single(events).EventType);
    }

    [Theory]
    [InlineData("INSERT INTO waypoints VALUES ('{0}', 0, 91, 0, NULL, 'None', NULL);")]
    [InlineData("INSERT INTO waypoints VALUES ('{0}', 0, 0, 0, 10, 'None', NULL);")]
    [InlineData("INSERT INTO waypoints VALUES ('{0}', -1, 0, 0, NULL, 'None', NULL);")]
    [InlineData("UPDATE missions SET status = 'Ready' WHERE id = '{0}';")]
    public async Task Database_constraints_back_up_domain_rules(string sqlTemplate)
    {
        await using var db = await TestDatabase.CreateAsync();
        var owner = await Seed.UserAsync(db);
        var mission = Mission.Create(Guid.NewGuid(), owner.Id, "C", null, T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Missions.AddAsync(mission, Ct);
            await uow.CommitAsync(Ct);
        }

        var sql = string.Format(System.Globalization.CultureInfo.InvariantCulture, sqlTemplate, mission.Id);
        await Assert.ThrowsAnyAsync<Exception>(() => db.ExecuteRawAsync(sql));
    }

    [Fact]
    public async Task Corrupt_row_is_reported_not_trusted()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);

        // Bypass the CHECK constraints to simulate on-disk damage.
        await db.ExecuteRawAsync($"PRAGMA ignore_check_constraints = 1; UPDATE users SET username = 'bad name' WHERE id = '{user.Id}';");

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct)));
        Assert.Equal(PersistenceErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public async Task Flight_sessions_round_trip_and_page()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);
        var vehicle = await Seed.VehicleAsync(db);

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            for (var i = 0; i < 5; i++)
            {
                var s = FlightSession.Start(Guid.NewGuid(), vehicle.Id, user.Id, FlightSessionSource.Simulator, T0.AddMinutes(i));
                if (i % 2 == 0)
                {
                    s.Complete(T0.AddMinutes(i).AddSeconds(30));
                }

                await uow.FlightSessions.AddAsync(s, Ct);
            }

            await uow.CommitAsync(Ct);
        }

        var page1 = await Seed.ReadAsync(db, u => u.FlightSessions.ListAsync(new PageRequest(0, 2), Ct));
        var page2 = await Seed.ReadAsync(db, u => u.FlightSessions.ListAsync(new PageRequest(2, 2), Ct));
        Assert.Equal([T0.AddMinutes(4), T0.AddMinutes(3)], page1.Select(s => s.StartedAtUtc));
        Assert.Equal([T0.AddMinutes(2), T0.AddMinutes(1)], page2.Select(s => s.StartedAtUtc));

        var recording = await Seed.ReadAsync(db, u => u.FlightSessions.ListByStatusAsync(FlightSessionStatus.Recording, PageRequest.First(), Ct));
        Assert.Equal(2, recording.Count);
        Assert.All(recording, s => Assert.Null(s.EndedAtUtc));
    }
}
