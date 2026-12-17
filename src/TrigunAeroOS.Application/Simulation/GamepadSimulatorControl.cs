using TrigunAeroOS.Application.Abstractions.Input;
using TrigunAeroOS.Application.Abstractions.Simulation;

namespace TrigunAeroOS.Application.Simulation;

/// <summary>
/// Flies the built-in simulator with a gamepad (owner's choice "Buttons plus a gamepad",
/// 2026-12-17, ADR-0017). Called about twenty times a second by the window. Everything goes
/// through <see cref="SimulatorControlService"/>, so the gamepad has exactly the reach of the
/// on-screen buttons: the controllable simulator only, never a real vehicle.
/// </summary>
/// <remarks>
/// Mapping (Mode 2 style): left stick up/down climbs and descends, left stick left/right yaws;
/// right stick flies forward, back, left and right. Start arms, Back disarms, A takes off,
/// B lands, Y returns home, X pauses, and both shoulder buttons together abort (hold).
/// A button acts once when pressed, not again while held.
/// </remarks>
public sealed class GamepadSimulatorControl(IGamepad gamepad, SimulatorControlService control)
{
    /// <summary>Which button does what, in the order shown to the operator.</summary>
    public static IReadOnlyList<(GamepadButtons Buttons, SimulatorCommand Command)> ButtonMap { get; } =
    [
        (GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder, SimulatorCommand.Abort),
        (GamepadButtons.Start, SimulatorCommand.Arm),
        (GamepadButtons.Back, SimulatorCommand.Disarm),
        (GamepadButtons.A, SimulatorCommand.Takeoff),
        (GamepadButtons.B, SimulatorCommand.Land),
        (GamepadButtons.Y, SimulatorCommand.ReturnToLaunch),
        (GamepadButtons.X, SimulatorCommand.Pause),
    ];

    private GamepadButtons _previous = GamepadButtons.None;
    private bool _sticksActive;

    /// <summary>True when a controller answered the last poll.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>The last command's result, for the screen.</summary>
    public SimulatorCommandResult? LastResult { get; private set; }

    /// <summary>Reads the controller once and applies it. Returns the command result when a button press issued a command.</summary>
    public async Task<SimulatorCommandResult?> PollAsync(CancellationToken cancellationToken)
    {
        var snapshot = gamepad.TryRead();
        IsConnected = snapshot is not null;
        if (snapshot is not { } pad)
        {
            Release();
            return null;
        }

        if (!control.IsAvailable)
        {
            // Remember the buttons so a press held while connecting does not fire later.
            _previous = pad.Buttons;
            _sticksActive = false;
            return null;
        }

        var sticks = new StickInput(Forward: pad.RightY, Right: pad.RightX, Up: pad.LeftY, YawRight: pad.LeftX);
        if (sticks.IsDeflected(SimulatorControlService.StickDeadZone))
        {
            control.SetSticks(sticks);
            _sticksActive = true;
        }
        else if (_sticksActive)
        {
            control.SetSticks(StickInput.Centred);
            _sticksActive = false;
        }

        var pressed = pad.Buttons & ~_previous;
        var held = pad.Buttons;
        _previous = pad.Buttons;
        if (pressed == GamepadButtons.None)
        {
            return null;
        }

        foreach (var (buttons, command) in ButtonMap)
        {
            // Fires on the press that completes the combination.
            if ((held & buttons) == buttons && (pressed & buttons) != GamepadButtons.None)
            {
                LastResult = await control.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
                return LastResult;
            }
        }

        return null;
    }

    private void Release()
    {
        if (_sticksActive)
        {
            control.SetSticks(StickInput.Centred);
            _sticksActive = false;
        }

        _previous = GamepadButtons.None;
    }
}
