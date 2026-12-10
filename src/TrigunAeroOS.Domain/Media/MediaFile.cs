using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Media;

public enum MediaType
{
    Video = 1,
    Image = 2,
}

/// <summary>
/// Metadata for a media file linked to a flight session (VID-004). The file itself lives in the
/// managed Media folder; <see cref="RelativePath"/> is relative to it and may not climb out
/// (SEC-005). The SHA-256 lets the file be checked later.
/// </summary>
public sealed class MediaFile
{
    public const int MaxRelativePathLength = 260;

    private MediaFile(Guid id, Guid sessionId, MediaType mediaType, string relativePath, long sizeBytes, string sha256, Guid registeredByUserId, DateTimeOffset createdAtUtc)
    {
        Id = id;
        SessionId = sessionId;
        MediaType = mediaType;
        RelativePath = relativePath;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        RegisteredByUserId = registeredByUserId;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; }

    public Guid SessionId { get; }

    public MediaType MediaType { get; }

    public string RelativePath { get; }

    public long SizeBytes { get; }

    public string Sha256 { get; }

    public Guid RegisteredByUserId { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public static MediaFile Create(Guid id, Guid sessionId, MediaType mediaType, string relativePath, long sizeBytes, string sha256, Guid registeredByUserId, DateTimeOffset createdAtUtc)
    {
        Guard.Defined(mediaType, nameof(MediaType));
        if (sizeBytes < 0)
        {
            throw new DomainValidationException("File size cannot be negative.");
        }

        if (sha256 is null || sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigitLower))
        {
            throw new DomainValidationException("SHA-256 must be 64 lowercase hex characters.");
        }

        return new MediaFile(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(sessionId, nameof(SessionId)),
            mediaType,
            CheckRelativePath(relativePath),
            sizeBytes,
            sha256,
            Guard.NotEmpty(registeredByUserId, nameof(RegisteredByUserId)),
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)));
    }

    /// <summary>Accepts "flight-12/cam1.mp4" style paths only: no root, drive, "..", or empty segment.</summary>
    public static string CheckRelativePath(string relativePath)
    {
        var path = Guard.RequiredText(relativePath, MaxRelativePathLength, "RelativePath").Replace('\\', '/');
        var segments = path.Split('/');
        if (path.StartsWith('/') || path.Contains(':', StringComparison.Ordinal) || segments.Any(s => s.Length == 0 || s == "." || s == "..")
            || path.Any(c => char.IsControl(c)))
        {
            throw new DomainValidationException("Media paths must be relative to the Media folder and may not leave it.");
        }

        return path;
    }
}
