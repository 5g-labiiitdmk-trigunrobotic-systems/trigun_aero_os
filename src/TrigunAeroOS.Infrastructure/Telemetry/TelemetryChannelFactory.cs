using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;

namespace TrigunAeroOS.Infrastructure.Telemetry;

/// <summary>
/// Builds telemetry channels. Only the transports in this build exist (simulator and replay),
/// replay files must be plain names inside the managed Flights folder (SEC-005), and both use the
/// project's own trigun-sim/1 protocol. Serial and network transports wait for an approved
/// protocol (ADR-0006 item 3).
/// </summary>
internal sealed class TelemetryChannelFactory(AppDataPaths paths, IOptions<AppSettings> settings, TimeProvider time) : ITelemetryChannelFactory
{
    public const string ReplayExtension = ".tsim";
    public const long MaxReplayBytes = 512L * 1024 * 1024;

    private readonly SimulatorOpenCounter _opens = new();

    /// <summary>Lets tests replace simulator timing and faults.</summary>
    internal Func<string, SimulatorOptions>? SimulatorOptionsOverride { get; set; }

    /// <summary>Lets tests replay without delays.</summary>
    internal TimeSpan ReplayChunkDelay { get; set; } = TimeSpan.FromMilliseconds(20);

    public TelemetryChannel Create(TransportProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Kind switch
        {
            TransportKind.Simulator => CreateSimulator(profile.SimulatorScenario ?? settings.Value.Simulator?.Profile),
            TransportKind.Replay => CreateReplay(profile.ReplayFileName),
            _ => throw new ArgumentException("Unknown transport kind.", nameof(profile)),
        };
    }

    private TelemetryChannel CreateSimulator(string? scenario)
    {
        var name = string.IsNullOrWhiteSpace(scenario) ? SimulatorScenarios.SampleVehicle : scenario;
        var known = SimulatorScenarios.All.FirstOrDefault(s => string.Equals(s, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown simulator scenario. Use one of: {string.Join(", ", SimulatorScenarios.All)}.", nameof(scenario));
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
