namespace ObjectMux.S3.Configuration;

/// <summary>
/// Connection settings for AWS S3 or an S3-compatible object store.
/// </summary>
public sealed class S3StorageOptions
{
    /// <summary>
    /// Custom S3-compatible endpoint.
    /// Leave null when connecting directly to AWS S3.
    /// </summary>
    public string? ServiceUrl { get; init; }

    /// <summary>
    /// AWS region or signing region.
    /// </summary>
    public string Region { get; init; } = "us-east-1";

    /// <summary>
    /// Optional access key.
    /// When omitted, the AWS default credential chain is used.
    /// </summary>
    public string? AccessKey { get; init; }

    /// <summary>
    /// Optional secret key.
    /// </summary>
    public string? SecretKey { get; init; }

    /// <summary>
    /// Optional session token for temporary credentials.
    /// </summary>
    public string? SessionToken { get; init; }

    /// <summary>
    /// Controls path-style addressing.
    /// Defaults to true for custom endpoints and false for AWS.
    /// </summary>
    public bool? ForcePathStyle { get; init; }
}