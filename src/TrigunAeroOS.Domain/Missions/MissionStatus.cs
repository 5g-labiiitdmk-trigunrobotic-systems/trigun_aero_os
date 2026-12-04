namespace TrigunAeroOS.Domain.Missions;

/// <summary>
/// Mission lifecycle. A "validated/ready" state is deliberately absent: it arrives with the
/// mission validation framework in Phase 4, so nothing can be marked ready without validation (MIS-008).
/// </summary>
public enum MissionStatus
{
    Draft = 0,
    Archived = 1,
}
