namespace ObjectMux.S3.Options;

/// <summary>
/// Options applied when uploading an object.
/// </summary>
public sealed class PutObjectOptions
{
    /// <summary>
    /// The object's MIME content type.
    /// </summary>
    public string? ContentType { get; init; }

    /// <summary>
    /// User-defined metadata stored with the object.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Metadata { get; init; }

    /// <summary>
    /// Whether the source stream should remain open after the upload.
    /// </summary>
    public bool LeaveOpen { get; init; } = true;

    /// <summary>
    /// The minimum object size at which multipart upload is used.
    /// Defaults to 64 MiB.
    /// </summary>
    public long MultipartThresholdBytes { get; init; } =
        64L * 1024 * 1024;

    /// <summary>
    /// The size of each multipart upload part.
    /// Defaults to 16 MiB.
    /// </summary>
    public long PartSizeBytes { get; init; } =
        16L * 1024 * 1024;

    /// <summary>
    /// The maximum number of concurrent S3 requests used during
    /// multipart upload.
    /// </summary>
    public int MaxConcurrency { get; init; } = 4;
}