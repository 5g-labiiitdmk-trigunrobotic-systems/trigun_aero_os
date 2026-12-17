using System.Runtime.InteropServices;
using TrigunAeroOS.Application.Abstractions.Input;

namespace TrigunAeroOS.Infrastructure.Input;

/// <summary>
/// Reads an Xbox-compatible controller through Windows XInput (xinput1_4.dll, part of Windows
/// 8 and later), so no extra package is needed (ADR-0017). Read-only: XInputGetState only; the
/// vibration call is not used. Returns null on other operating systems and when no controller
/// is connected. Controllers that are not XInput (some generic USB pads) are not seen.
/// </summary>
internal sealed class XInputGamepad : IGamepad
{
    private const uint ErrorSuccess = 0;
    private const int MaxControllers = 4;
    private const double StickRange = 32767.0;

    // XINPUT_GAMEPAD button bits.
    private const ushort XStart = 0x0010;
    private const ushort XBack = 0x0020;
    private const ushort XLeftShoulder = 0x0100;
    private const ushort XRightShoulder = 0x0200;
    private const ushort XA = 0x1000;
    private const ushort XB = 0x2000;
    private const ushort XX = 0x4000;
    private const ushort XY = 0x8000;

    private bool _unavailable = !OperatingSystem.IsWindows();
    private int _lastIndex;

    public GamepadSnapshot? TryRead()
    {
        if (_unavailable)
        {
            return null;
        }

        try
        {
            // Try the controller that answered last time first, then the others.
            for (var i = 0; i < MaxControllers; i++)
            {
                var index = (_lastIndex + i) % MaxControllers;
                if (NativeMethods.XInputGetState((uint)index, out var state) == ErrorSuccess)
                {
                    _lastIndex = index;
                    return Map(state.Gamepad);
                }
            }

            return null;
        }
        catch (DllNotFoundException)
        {
            _unavailable = true;
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            _unavailable = true;
            return null;
        }
    }

    internal static GamepadSnapshot Map(XInputGamepadState pad)
    {
        var buttons = GamepadButtons.None;
        if ((pad.Buttons & XA) != 0)
        {
            buttons |= GamepadButtons.A;
        }

        if ((pad.Buttons & XB) != 0)
        {
            buttons |= GamepadButtons.B;
        }

        if ((pad.Buttons & XX) != 0)
        {
            buttons |= GamepadButtons.X;
        }

        if ((pad.Buttons & XY) != 0)
        {
            buttons |= GamepadButtons.Y;
        }

        if ((pad.Buttons & XLeftShoulder) != 0)
        {
            buttons |= GamepadButtons.LeftShoulder;
        }

        if ((pad.Buttons & XRightShoulder) != 0)
        {
            buttons |= GamepadButtons.RightShoulder;
        }

        if ((pad.Buttons & XStart) != 0)
        {
            buttons |= GamepadButtons.Start;
        }

        if ((pad.Buttons & XBack) != 0)
        {
            buttons |= GamepadButtons.Back;
        }

        return new GamepadSnapshot(buttons, Axis(pad.ThumbLX), Axis(pad.ThumbLY), Axis(pad.ThumbRX), Axis(pad.ThumbRY));
    }

    /// <summary>-32768..32767 to -1..1.</summary>
    private static double Axis(short raw) => Math.Clamp(raw / StickRange, -1.0, 1.0);

    [StructLayout(LayoutKind.Sequential)]
    internal struct XInputGamepadState
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepadState Gamepad;
    }

    private static class NativeMethods
    {
        // A plain DllImport: the structures are blittable, so no marshalling code (or unsafe
        // compilation, which LibraryImport needs) is involved.
        [DllImport("xinput1_4.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint XInputGetState(uint userIndex, out XInputState state);
    }
}
