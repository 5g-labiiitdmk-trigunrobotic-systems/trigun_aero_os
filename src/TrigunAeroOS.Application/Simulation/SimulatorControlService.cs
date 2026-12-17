using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Simulation;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Simulation;

/// <summary>
/// Flight controls for the built-in simulator only (owner's decision of 2026-12-17, ADR-0017).
/// A command is accepted only while the live link is the controllable simulator, so the buttons
/// and the gamepad can never act on a real vehicle: there is no path from here to a port or a
/// network, and real links are receive-only. Each command is permission-checked and audited.
/// </summary>
public sealed partial class SimulatorControlService(
    ISimulatedVehicle vehicle,
    TelemetryConnectionManager telemetry,
    AuthorizationService authorization,
    ISessionContext session,
    IUnitOfWorkFactory unitOfWork,
    TimeProvider time,
    ILogger<SimulatorControlService> logger)
{
    /// <summary>Dead zone for the gamepad sticks, as a fraction of full travel.</summary>
    public const double StickDeadZone = 0.15;

    /// <summary>True while the live link is the controllable simulator.</summary>
    public bool IsAvailable =>
        telemetry.State is ConnectionState.Connected or ConnectionState.Degraded
        && telemetry.CurrentProfile is { Kind: TransportKind.Simulator } profile
        && string.Equals(profile.SimulatorScenario, SimulatorScenarios.Controllable, StringComparison.OrdinalIgnoreCase);

    public SimulatedVehicleStatus Status => vehicle.Status;

    public async Task<SimulatorCommandResult> ExecuteAsync(SimulatorCommand command, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ConnectTelemetrySources, cancellationToken).ConfigureAwait(false);
        if (!IsAvailable)
        {
            return SimulatorCommandResult.Refused("Flight controls work only with the controllable simulator. Connect \"Simulator: controllable vehicle\" on Flight Operations. Real vehicles are receive-only.");
        }

        var result = vehicle.Execute(command);
        LogCommand(logger, command, result.Accepted);
        await using var uow = await unitOfWork.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, "simulator.command", "simulator", null, time.GetUtcNow(),
                AuditDetails.Of(("command", command.ToString()), ("accepted", result.Accepted ? "yes" : "no"))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Gamepad sticks, many times a second. Ignored unless the simulator is the live link; not
    /// audited one by one (a stick movement is not a discrete command).
    /// </summary>
    public void SetSticks(StickInput sticks)
    {
        if (IsAvailable && session.Current is { } principal && RolePermissions.Grants(principal.Role, Permission.ConnectTelemetrySources))
        {
            vehicle.SetSticks(sticks);
        }
    }

    [LoggerMessage(EventId = 3101, Level = LogLevel.Information, Message = "Simulator command {Command}: accepted {Accepted}")]
    private static partial void LogCommand(ILogger logger, SimulatorCommand command, bool accepted);
}
