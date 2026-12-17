using TrigunAeroOS.Application.Abstractions.Simulation;

namespace TrigunAeroOS.Infrastructure.Simulation;

/// <summary>Where the simulated vehicle is and how it is moving. Units: degrees, metres, m/s, volts, percent.</summary>
internal sealed record SimulatedVehicleState(
    double Latitude,
    double Longitude,
    double AltitudeRelativeMeters,
    double AltitudeMslMeters,
    double GroundSpeedMetersPerSecond,
    double HeadingDegrees,
    double RollDegrees,
    double PitchDegrees,
    double BatteryVolts,
    double BatteryPercent,
    SimulatedFlightMode Mode);

/// <summary>
/// A simple kinematic multicopter for training and testing the flight controls (ADR-0017). It is
/// not a flight-dynamics model: it moves at fixed rates and obeys the same rules a careful
/// autopilot would (arm only on the ground, take off only when armed, land before disarming).
/// It lives in memory only and has no connection to any port, network or real vehicle.
/// </summary>
internal sealed class SimulatedVehicle : ISimulatedVehicle
{
    /// <summary>Synthetic home point, the same as the circling simulator's. Not a real site.</summary>
    public const double HomeLatitude = 10.0;
    public const double HomeLongitude = 20.0;
    public const double HomeAltitudeMslMeters = 100.0;

    public const double TakeoffAltitudeMeters = 10.0;
    public const double ReturnAltitudeMeters = 15.0;
    public const double ClimbRate = 2.5;
    public const double DescentRate = 1.5;
    public const double CruiseSpeed = 8.0;
    public const double ManualMaxSpeed = 10.0;
    public const double ManualMaxClimb = 3.0;
    public const double ManualMaxYawRate = 60.0;
    public const double MaxAltitudeMeters = 120.0;
    public const double BrakeRate = 4.0;

    /// <summary>A full battery lasts this long in the air (the simulated pack drains only while armed).</summary>
    public static readonly TimeSpan Endurance = TimeSpan.FromMinutes(20);

    private const double MetresPerDegree = 111_320.0;

    private readonly Lock _gate = new();
    private SimulatedFlightMode _mode;
    private double _northMeters;
    private double _eastMeters;
    private double _altitude;
    private double _heading;
    private double _velocityNorth;
    private double _velocityEast;
    private double _battery;
    private StickInput _sticks = StickInput.Centred;
    private double _landedSeconds;

    public SimulatedVehicle()
    {
        Reset();
    }

    public SimulatedVehicleStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new SimulatedVehicleStatus(_mode, _altitude, _mode != SimulatedFlightMode.Disarmed);
            }
        }
    }

    /// <summary>Back on the ground at home, disarmed, full battery. Called when the simulator is connected.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _mode = SimulatedFlightMode.Disarmed;
            _northMeters = _eastMeters = _altitude = 0;
            _heading = 0;
            _velocityNorth = _velocityEast = 0;
            _battery = 100;
            _sticks = StickInput.Centred;
            _landedSeconds = 0;
        }
    }

    public SimulatorCommandResult Execute(SimulatorCommand command)
    {
        lock (_gate)
        {
            var onGround = _mode is SimulatedFlightMode.Disarmed or SimulatedFlightMode.ArmedOnGround;
            switch (command)
            {
                case SimulatorCommand.Arm:
                    if (_mode != SimulatedFlightMode.Disarmed)
                    {
                        return SimulatorCommandResult.Refused("Already armed.");
                    }

                    if (_battery < 20)
                    {
                        return SimulatorCommandResult.Refused("Battery below 20 %: arming refused.");
                    }

                    _mode = SimulatedFlightMode.ArmedOnGround;
                    _landedSeconds = 0;
                    return SimulatorCommandResult.Ok("Armed. Press Takeoff to climb to 10 m.");

                case SimulatorCommand.Disarm:
                    if (!onGround)
                    {
                        return SimulatorCommandResult.Refused("Disarm refused: the vehicle is in the air. Land first.");
                    }

                    _mode = SimulatedFlightMode.Disarmed;
                    return SimulatorCommandResult.Ok("Disarmed.");

                case SimulatorCommand.Takeoff:
                    if (_mode == SimulatedFlightMode.Disarmed)
                    {
                        return SimulatorCommandResult.Refused("Arm the vehicle first.");
                    }

                    if (!onGround)
                    {
                        return SimulatorCommandResult.Refused("Already flying.");
                    }

                    _mode = SimulatedFlightMode.TakingOff;
                    return SimulatorCommandResult.Ok("Taking off to 10 m.");

                case SimulatorCommand.Land:
                    if (onGround)
                    {
                        return SimulatorCommandResult.Refused("Already on the ground.");
                    }

                    _mode = SimulatedFlightMode.Landing;
                    return SimulatorCommandResult.Ok("Landing here.");

                case SimulatorCommand.ReturnToLaunch:
                    if (onGround)
                    {
                        return SimulatorCommandResult.Refused("On the ground: nothing to return from.");
                    }

                    _mode = SimulatedFlightMode.ReturningHome;
                    return SimulatorCommandResult.Ok("Returning to the take-off point, then landing.");

                case SimulatorCommand.Pause:
                    if (onGround)
                    {
                        return SimulatorCommandResult.Refused("On the ground: nothing to pause.");
                    }

                    _mode = SimulatedFlightMode.Hold;
                    return SimulatorCommandResult.Ok("Holding position.");

                case SimulatorCommand.Abort:
                    if (onGround)
                    {
                        return SimulatorCommandResult.Refused("On the ground: nothing to abort.");
                    }

                    // The safety specification's recommended Abort: stop at once and hold, never cut the motors.
                    _velocityNorth = _velocityEast = 0;
                    _mode = SimulatedFlightMode.Hold;
                    return SimulatorCommandResult.Ok("Aborted: stopped and holding position.");

                default:
                    return SimulatorCommandResult.Refused("Unknown command.");
            }
        }
    }

    public void SetSticks(StickInput sticks)
    {
        lock (_gate)
        {
            _sticks = new StickInput(Clamp(sticks.Forward), Clamp(sticks.Right), Clamp(sticks.Up), Clamp(sticks.YawRight));
            var airborne = _mode is SimulatedFlightMode.TakingOff or SimulatedFlightMode.Hold or SimulatedFlightMode.ReturningHome or SimulatedFlightMode.Landing;
            if (airborne && _sticks.IsDeflected(Application.Simulation.SimulatorControlService.StickDeadZone))
            {
                _mode = SimulatedFlightMode.Manual;
            }
        }
    }

    /// <summary>Moves the vehicle forward by <paramref name="elapsed"/> and returns where it is.</summary>
    public SimulatedVehicleState Advance(TimeSpan elapsed)
    {
        var dt = Math.Clamp(elapsed.TotalSeconds, 0, 1);
        lock (_gate)
        {
            var targetNorth = 0.0;
            var targetEast = 0.0;
            var climb = 0.0;
            switch (_mode)
            {
                case SimulatedFlightMode.TakingOff:
                    climb = ClimbRate;
                    if (_altitude + (climb * dt) >= TakeoffAltitudeMeters)
                    {
                        climb = (TakeoffAltitudeMeters - _altitude) / Math.Max(dt, 1e-6);
                        _mode = SimulatedFlightMode.Hold;
                    }

                    break;

                case SimulatedFlightMode.Manual:
                    {
                        var deadZone = Application.Simulation.SimulatorControlService.StickDeadZone;
                        _heading = Normalise(_heading + (Shape(_sticks.YawRight, deadZone) * ManualMaxYawRate * dt));
                        var forward = Shape(_sticks.Forward, deadZone) * ManualMaxSpeed;
                        var right = Shape(_sticks.Right, deadZone) * ManualMaxSpeed;
                        var h = _heading * Math.PI / 180;
                        targetNorth = (forward * Math.Cos(h)) - (right * Math.Sin(h));
                        targetEast = (forward * Math.Sin(h)) + (right * Math.Cos(h));
                        climb = Shape(_sticks.Up, deadZone) * ManualMaxClimb;
                        if (_altitude <= 0 && climb < 0)
                        {
                            climb = 0;
                        }

                        break;
                    }

                case SimulatedFlightMode.ReturningHome:
                    {
                        if (_altitude < ReturnAltitudeMeters - 0.1)
                        {
                            climb = ClimbRate;
                            break;
                        }

                        var distance = Math.Sqrt((_northMeters * _northMeters) + (_eastMeters * _eastMeters));
                        if (distance < 1)
                        {
                            _mode = SimulatedFlightMode.Landing;
                            break;
                        }

                        var speed = Math.Min(CruiseSpeed, distance / Math.Max(dt, 1e-6));
                        targetNorth = -_northMeters / distance * speed;
                        targetEast = -_eastMeters / distance * speed;
                        _heading = Normalise(Math.Atan2(targetEast, targetNorth) * 180 / Math.PI);
                        break;
                    }

                case SimulatedFlightMode.Landing:
                    climb = -DescentRate;
                    break;

                default:
                    break;
            }

            // Brake or accelerate towards the target velocity at a limited rate, so the vehicle tilts.
            var accelNorth = Approach(ref _velocityNorth, targetNorth, BrakeRate * dt);
            var accelEast = Approach(ref _velocityEast, targetEast, BrakeRate * dt);
            _northMeters += _velocityNorth * dt;
            _eastMeters += _velocityEast * dt;
            _altitude = Math.Clamp(_altitude + (climb * dt), 0, MaxAltitudeMeters);

            if (_mode is SimulatedFlightMode.Landing or SimulatedFlightMode.Manual && _altitude <= 0)
            {
                _velocityNorth = _velocityEast = 0;
                _mode = SimulatedFlightMode.ArmedOnGround;
                _landedSeconds = 0;
            }

            if (_mode == SimulatedFlightMode.ArmedOnGround)
            {
                // Like most autopilots, disarm automatically after a while on the ground.
                _landedSeconds += dt;
                if (_landedSeconds >= 15)
                {
                    _mode = SimulatedFlightMode.Disarmed;
                }
            }

            if (_mode != SimulatedFlightMode.Disarmed)
            {
                _battery = Math.Max(0, _battery - (100 * dt / Endurance.TotalSeconds));
            }

            var h2 = _heading * Math.PI / 180;
            var forwardAccel = (accelNorth * Math.Cos(h2)) + (accelEast * Math.Sin(h2));
            var rightAccel = (-accelNorth * Math.Sin(h2)) + (accelEast * Math.Cos(h2));
            var forwardSpeed = (_velocityNorth * Math.Cos(h2)) + (_velocityEast * Math.Sin(h2));
            var rightSpeed = (-_velocityNorth * Math.Sin(h2)) + (_velocityEast * Math.Cos(h2));
            var pitch = Math.Clamp(-(forwardSpeed * 2) - (forwardAccel * 2 / Math.Max(dt, 0.05)), -30, 30);
            var roll = Math.Clamp((rightSpeed * 2) + (rightAccel * 2 / Math.Max(dt, 0.05)), -30, 30);
            var groundSpeed = Math.Sqrt((_velocityNorth * _velocityNorth) + (_velocityEast * _velocityEast));

            var lat = HomeLatitude + (_northMeters / MetresPerDegree);
            var lon = HomeLongitude + (_eastMeters / (MetresPerDegree * Math.Cos(HomeLatitude * Math.PI / 180)));
            return new SimulatedVehicleState(
                lat,
                lon,
                _altitude,
                HomeAltitudeMslMeters + _altitude,
                groundSpeed,
                _heading,
                _altitude > 0 ? roll : 0,
                _altitude > 0 ? pitch : 0,
                13.2 + (3.6 * _battery / 100),
                _battery,
                _mode);
        }
    }

    private static double Approach(ref double value, double target, double maxStep)
    {
        var before = value;
        value = Math.Abs(target - value) <= maxStep ? target : value + (Math.Sign(target - value) * maxStep);
        return value - before;
    }

    private static double Clamp(double v) => double.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;

    /// <summary>Removes the dead zone and rescales the rest of the stick travel to 0..1.</summary>
    private static double Shape(double v, double deadZone) =>
        Math.Abs(v) <= deadZone ? 0 : Math.Sign(v) * (Math.Abs(v) - deadZone) / (1 - deadZone);

    private static double Normalise(double degrees) => ((degrees % 360) + 360) % 360;
}
