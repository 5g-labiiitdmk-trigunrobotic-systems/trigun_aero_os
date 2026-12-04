namespace TrigunAeroOS.Domain.FlightSessions;

/// <summary>
/// Where a session's data came from. Simulator and replay data must never be confused with a
/// live vehicle (blueprint 7.7), so the source is fixed when the session is created.
/// </summary>
public enum FlightSessionSource
{
    Live = 0,
    Simulator = 1,
    Replay = 2,
}
