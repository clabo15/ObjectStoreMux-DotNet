namespace ObjectMux.S3.Models;

/// <summary>
/// Information returned after successfully uploading an object.
/// </summary>
public sealed record PutObjectResult
{
    public required string Bucket { get; init; }
    public required string Key { get; init; }
    public string? ETag { get; init; }
    public string? VersionId { get; init; }
}

