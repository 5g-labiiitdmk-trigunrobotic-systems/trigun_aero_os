namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>One sampled moment of the live picture, for the track and the altitude chart.</summary>
public readonly record struct HistoryPoint(DateTimeOffset AtUtc, double? Latitude, double? Longitude, double? AltitudeMeters);

/// <summary>
/// A bounded rolling history of what the screen showed, kept only in memory for drawing. The
/// flight recorder, not this class, is the record of the flight. Oldest points fall off first.
/// </summary>
public sealed class TelemetryHistory(int capacity = 2_400)
{
    private readonly Queue<HistoryPoint> _points = new();

    public int Capacity { get; } = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));

    public int Count => _points.Count;

    public void Add(HistoryPoint point)
    {
        _points.Enqueue(point);
        while (_points.Count > Capacity)
        {
            _points.Dequeue();
        }
    }

    public void Clear() => _points.Clear();

    /// <summary>
    /// Forgets the positions drawn so far (the map trail) but keeps the altitudes, so the
    /// altitude chart is not emptied with it. New positions start a new trail.
    /// </summary>
    public void ClearPositions()
    {
        var kept = _points.Select(p => p with { Latitude = null, Longitude = null }).ToList();
        _points.Clear();
        foreach (var point in kept)
        {
            _points.Enqueue(point);
        }
    }

    public IReadOnlyList<HistoryPoint> Points => [.. _points];

    /// <summary>Positions with both coordinates, oldest first.</summary>
    public IReadOnlyList<(double Latitude, double Longitude)> Track =>
        [.. _points.Where(p => p.Latitude is not null && p.Longitude is not null).Select(p => (p.Latitude!.Value, p.Longitude!.Value))];

    /// <summary>Altitudes, oldest first; gaps are left out rather than drawn as zero.</summary>
    public IReadOnlyList<double> Altitudes => [.. _points.Where(p => p.AltitudeMeters is not null).Select(p => p.AltitudeMeters!.Value)];
}
