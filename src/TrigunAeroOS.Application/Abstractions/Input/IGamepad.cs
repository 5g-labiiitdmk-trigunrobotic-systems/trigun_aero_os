namespace TrigunAeroOS.Application.Abstractions.Input;

/// <summary>Gamepad buttons the simulator controls use (Xbox layout).</summary>
[Flags]
public enum GamepadButtons
{
    None = 0,
    A = 1 << 0,
    B = 1 << 1,
    X = 1 << 2,
    Y = 1 << 3,
    LeftShoulder = 1 << 4,
    RightShoulder = 1 << 5,
    Start = 1 << 6,
    Back = 1 << 7,
}

/// <summary>
/// One reading of a gamepad. Sticks run from -1 to 1, positive to the right and up, already
/// scaled from the controller's raw values.
/// </summary>
public readonly record struct GamepadSnapshot(
    GamepadButtons Buttons,
    double LeftX,
    double LeftY,
    double RightX,
    double RightY);

/// <summary>
/// Reads a game controller connected to this PC (ADR-0017). Input only: nothing is sent to the
/// controller or anywhere else.
/// </summary>
public interface IGamepad
{
    /// <summary>The first connected controller's state, or null when none is connected or gamepads are not supported here.</summary>
    GamepadSnapshot? TryRead();
}
