namespace TrigunAeroOS.Application.Abstractions.Simulation;

/// <summary>What the built-in simulated vehicle is doing.</summary>
public enum SimulatedFlightMode
{
    /// <summary>On the ground, motors off.</summary>
    Disarmed,

    /// <summary>On the ground, motors armed, waiting for take-off.</summary>
    ArmedOnGround,

    /// <summary>Climbing to the take-off altitude.</summary>
    TakingOff,

    /// <summary>Holding position in the air.</summary>
    Hold,

    /// <summary>Flown with the gamepad sticks.</summary>
    Manual,

    /// <summary>Flying back to the take-off point, then landing.</summary>
    ReturningHome,

    /// <summary>Descending to land.</summary>
    Landing,
}

/// <summary>The flight-control actions the simulated vehicle understands.</summary>
public enum SimulatorCommand
{
    Arm,
    Disarm,
    Takeoff,
    Land,
    ReturnToLaunch,
    Pause,
    Abort,
}

/// <summary>Gamepad stick positions, each from -1 to 1. Positive is forward, right, up and clockwise.</summary>
public readonly record struct StickInput(double Forward, double Right, double Up, double YawRight)
{
    public static StickInput Centred { get; } = new(0, 0, 0, 0);

    /// <summary>True when any stick is pushed beyond the dead zone.</summary>
    public bool IsDeflected(double deadZone) =>
        Math.Abs(Forward) > deadZone || Math.Abs(Right) > deadZone || Math.Abs(Up) > deadZone || Math.Abs(YawRight) > deadZone;
}

/// <summary>Result of a command: accepted, or refused with a reason the operator can read.</summary>
public sealed record SimulatorCommandResult(bool Accepted, string Message)
{
    public static SimulatorCommandResult Ok(string message) => new(true, message);

    public static SimulatorCommandResult Refused(string message) => new(false, message);
}

/// <summary>A snapshot of the simulated vehicle for the screens.</summary>
public sealed record SimulatedVehicleStatus(SimulatedFlightMode Mode, double AltitudeMeters, bool IsArmed);

/// <summary>
/// The built-in simulated vehicle (ADR-0017). It exists only inside the application: it has no
/// connection to any port, network or real vehicle, and is the only thing the flight-control
/// buttons and the gamepad can act on. Real vehicles stay receive-only until the flight-command
/// safety specification is approved.
/// </summary>
public interface ISimulatedVehicle
{
    SimulatedVehicleStatus Status { get; }

    SimulatorCommandResult Execute(SimulatorCommand command);

    /// <summary>Gamepad sticks. Pushing a stick while flying switches to <see cref="SimulatedFlightMode.Manual"/>.</summary>
    void SetSticks(StickInput sticks);
}
