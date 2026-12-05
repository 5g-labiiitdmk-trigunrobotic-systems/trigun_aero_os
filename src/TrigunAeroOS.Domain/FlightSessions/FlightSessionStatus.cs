namespace TrigunAeroOS.Domain.FlightSessions;

/// <summary>Recording session states from blueprint 7.6.</summary>
public enum FlightSessionStatus
{
    /// <summary>Recording is in progress (or the application stopped before closing it).</summary>
    Recording = 0,

    /// <summary>Recording stopped normally.</summary>
    Completed = 1,

    /// <summary>The application stopped while recording; found by the startup recovery scan.</summary>
    Interrupted = 2,

    /// <summary>Stored data failed an integrity check.</summary>
    Corrupt = 3,

    /// <summary>An interrupted session whose data has been checked and closed.</summary>
    Recovered = 4,
}
