using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Simulation;
using TrigunAeroOS.Infrastructure.Telemetry.Mavlink;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;

namespace TrigunAeroOS.Infrastructure.Telemetry;

/// <summary>
/// Builds telemetry channels. The simulators and replay use the project's own trigun-sim/1
/// protocol; replay files must be plain names inside the managed Flights folder (SEC-005).
/// Serial and UDP links carry MAVLink and are receive-only (ADR-0017); their port names, baud
/// rates and port numbers are checked here before anything is opened.
/// </summary>
internal sealed partial class TelemetryChannelFactory(AppDataPaths paths, IOptions<AppSettings> settings, TimeProvider time, SimulatedVehicle simulatedVehicle) : ITelemetryChannelFactory, ITelemetrySourceCatalog
{
    public const string ReplayExtension = ".tsim";
    public const long MaxReplayBytes = 512L * 1024 * 1024;

    private readonly SimulatorOpenCounter _opens = new();

    /// <summary>Lets tests replace simulator timing and faults.</summary>
    internal Func<string, SimulatorOptions>? SimulatorOptionsOverride { get; set; }

    /// <summary>Time between controllable-simulator bursts; tests may change it.</summary>
    internal TimeSpan ControllableTickInterval { get; set; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Lets tests replay without delays.</summary>
    internal TimeSpan ReplayChunkDelay { get; set; } = TimeSpan.FromMilliseconds(20);

    public TelemetryChannel Create(TransportProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Kind switch
        {
            TransportKind.Simulator => CreateSimulator(profile.SimulatorScenario ?? settings.Value.Simulator?.Profile),
            TransportKind.Replay => CreateReplay(profile.ReplayFileName),
            TransportKind.Serial => CreateSerial(profile.SerialPort, profile.BaudRate),
            TransportKind.Udp => CreateUdp(profile.UdpPort),
            _ => throw new ArgumentException("Unknown transport kind.", nameof(profile)),
        };
    }

    public IReadOnlyList<string> SerialPorts() => SerialPortTransport.AvailablePorts();

    private static TelemetryChannel CreateSerial(string? portName, int? baudRate)
    {
        var name = portName?.Trim() ?? string.Empty;
        var valid = OperatingSystem.IsWindows() ? WindowsSerialPortName().IsMatch(name) : UnixSerialPortName().IsMatch(name);
        if (!valid)
        {
            throw new ArgumentException(OperatingSystem.IsWindows()
                ? "Choose a serial port such as COM3."
                : "Choose a serial device such as /dev/ttyUSB0.", nameof(portName));
        }

        if (baudRate is not { } baud || !TelemetrySettings.SupportedBaudRates.Contains(baud))
        {
            throw new ArgumentException($"Choose a baud rate: {string.Join(", ", TelemetrySettings.SupportedBaudRates)}.", nameof(baudRate));
        }

        return new TelemetryChannel(new SerialPortTransport(OperatingSystem.IsWindows() ? name.ToUpperInvariant() : name, baud), new MavlinkDecoder());
    }

    private TelemetryChannel CreateUdp(int? port)
    {
        if (port is not (>= 1024 and <= 65535))
        {
            throw new ArgumentException("Choose a UDP port from 1024 to 65535 (MAVLink usually uses 14550).", nameof(port));
        }

        var bind = IPAddress.TryParse(settings.Value.Telemetry?.UdpBindAddress ?? "0.0.0.0", out var address) ? address : IPAddress.Any;
        return new TelemetryChannel(new UdpListenTransport(bind, port.Value), new MavlinkDecoder());
    }

    [GeneratedRegex("^COM[1-9][0-9]{0,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsSerialPortName();

    [GeneratedRegex("^/dev/tty[A-Za-z0-9]{1,16}$", RegexOptions.CultureInvariant)]
    private static partial Regex UnixSerialPortName();

    private TelemetryChannel CreateSimulator(string? scenario)
    {
        var name = string.IsNullOrWhiteSpace(scenario) ? SimulatorScenarios.SampleVehicle : scenario;
        var known = SimulatorScenarios.All.FirstOrDefault(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown simulator scenario. Use one of: {string.Join(", ", SimulatorScenarios.All)}.", nameof(scenario));
        if (known == SimulatorScenarios.Controllable)
        {
            return new TelemetryChannel(new ControllableSimulatorTransport(simulatedVehicle, time, ControllableTickInterval), new TrigunSimDecoder());
        }

        var options = SimulatorOptionsOverride?.Invoke(known)
            ?? new SimulatorOptions { InjectFaults = known == SimulatorScenarios.FaultInjection };
        return new TelemetryChannel(new SimulatorTransport(options, time, _opens), new TrigunSimDecoder());
    }

    private TelemetryChannel CreateReplay(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || fileName.IndexOfAny(['/', '\\', ':']) >= 0
            || fileName.Contains("..", StringComparison.Ordinal)
            || !fileName.EndsWith(ReplayExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Replay files are chosen by name from the Flights folder and must end in {ReplayExtension}.", nameof(fileName));
        }

        var fullPath = paths.ResolveInsideRoot(Path.Combine("Flights", fileName));
        var info = new FileInfo(fullPath);
        if (!info.Exists)
        {
            throw new FileNotFoundException("The replay file does not exist in the Flights folder.");
        }

        if (info.Length > MaxReplayBytes)
        {
            throw new ArgumentException("The replay file is larger than the 512 MB limit.", nameof(fileName));
        }

        var transport = new ReplayFileTransport(fullPath, fileName, chunkBytes: 4096, ReplayChunkDelay, time);
        return new TelemetryChannel(transport, new TrigunSimDecoder(), HistoricalTimestamps: true);
    }
}
