namespace TrigunAeroOS.Application.FlightLogs;

/// <summary>Audit event codes for flight data (SEC-007).</summary>
public static class FlightEventTypes
{
    public const string RecordingStarted = "flight_session.recording_started";
    public const string RecordingStopped = "flight_session.recording_stopped";
    public const string RecordingFailed = "flight_session.recording_failed";
    public const string Recovered = "flight_session.recovered";
    public const string Corrupt = "flight_session.corrupt";
    public const string Exported = "flight_session.exported";
    public const string ExportVerified = "flight_session.export_verified";
    public const string ReplayOpened = "flight_session.replay_opened";
    public const string MediaAttached = "flight_session.media_attached";
    public const string MediaRejected = "flight_session.media_rejected";
    public const string GeofenceCreated = "geofence.created";
    public const string GeofenceUpdated = "geofence.updated";
    public const string GeofenceDeleted = "geofence.deleted";
    public const string GeofenceRejected = "geofence.rejected";
    public const string VideoOpened = "video.source_opened";
}
