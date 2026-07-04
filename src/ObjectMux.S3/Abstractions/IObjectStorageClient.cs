using ObjectMux.S3.Models;
using ObjectMux.S3.Options;

namespace ObjectMux.S3.Abstractions;

/// <summary>
/// Provides provider-neutral access to S3-compatible object storage.
/// </summary>
public interface IObjectStorageClient
{
    Task<PutObjectResult> PutObjectAsync(
        string bucket,
        string key,
        Stream content,
        PutObjectOptions? options = null,
        CancellationToken cancellationToken = default);

    Task DownloadObjectAsync(
        string bucket,
        string key,
        Stream destination,
        CancellationToken cancellationToken = default);

    Task<ObjectInfo?> GetObjectInfoAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default);

    Task<bool> ObjectExistsAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ObjectInfo> ListObjectsAsync(
        string bucket,
        ListObjectsOptions? options = null,
        CancellationToken cancellationToken = default);

    Task DeleteObjectAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default);
}

