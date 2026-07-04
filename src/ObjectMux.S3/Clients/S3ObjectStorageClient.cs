using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using ObjectMux.S3.Abstractions;
using ObjectMux.S3.Configuration;
using ObjectMux.S3.Models;
using ObjectMux.S3.Options;
using System.Net;
using System.Runtime.CompilerServices;

namespace ObjectMux.S3.Clients;

/// <summary>
/// Provider-neutral client backed by the AWS S3 SDK.
/// </summary>
public sealed class S3ObjectStorageClient :
    IObjectStorageClient,
    IDisposable
{
    private const string MetadataPrefix = "x-amz-meta-";

    private readonly IAmazonS3 _client;
    private readonly bool _ownsClient;

    /// <summary>
    /// Creates and owns an underlying S3 client.
    /// </summary>
    public S3ObjectStorageClient(S3StorageOptions options)
    {
        _client = S3ClientFactory.Create(options);
        _ownsClient = true;
    }

    /// <summary>
    /// Uses an externally-created S3 client.
    /// The caller remains responsible for disposing it.
    /// </summary>
    public S3ObjectStorageClient(IAmazonS3 client)
    {
        _client = client ??
            throw new ArgumentNullException(nameof(client));

        _ownsClient = false;
    }

    public async Task<PutObjectResult> PutObjectAsync(
    string bucket,
    string key,
    Stream content,
    PutObjectOptions? options = null,
    CancellationToken cancellationToken = default)
    {
        ValidateBucketAndKey(bucket, key);
        ArgumentNullException.ThrowIfNull(content);

        if (!content.CanRead)
        {
            throw new ArgumentException(
                "The content stream must be readable.",
                nameof(content));
        }

        options ??= new PutObjectOptions();

        ValidatePutObjectOptions(options);

        var transferConfig = new TransferUtilityConfig
        {
            MinSizeBeforePartUpload =
                options.MultipartThresholdBytes,

            ConcurrentServiceRequests =
                options.MaxConcurrency
        };

        using var transferUtility =
            new TransferUtility(_client, transferConfig);

        var request = new TransferUtilityUploadRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = content,
            ContentType = options.ContentType,

            PartSize = options.PartSizeBytes,

            AutoCloseStream = !options.LeaveOpen,

            // Upload from the stream's current position rather than
            // automatically resetting it to position zero.
            AutoResetStreamPosition = false
        };

        if (options.Metadata is not null)
        {
            foreach (var pair in options.Metadata)
            {
                request.Metadata.Add(
                    pair.Key,
                    pair.Value);
            }
        }

        TransferUtilityUploadResponse? uploadResponse = null;

        request.UploadCompletedEvent += (_, eventArgs) =>
        {
            uploadResponse = eventArgs.Response;
        };

        await transferUtility.UploadAsync(
            request,
            cancellationToken);

        return new PutObjectResult
        {
            Bucket = bucket,
            Key = key,
            ETag = uploadResponse?.ETag,
            VersionId = uploadResponse?.VersionId
        };
    }

    public async Task DownloadObjectAsync(
        string bucket,
        string key,
        Stream destination,
        CancellationToken cancellationToken = default)
    {
        ValidateBucketAndKey(bucket, key);
        ArgumentNullException.ThrowIfNull(destination);

        if (!destination.CanWrite)
        {
            throw new ArgumentException(
                "The destination stream must be writable.",
                nameof(destination));
        }

        var request = new GetObjectRequest
        {
            BucketName = bucket,
            Key = key
        };

        using GetObjectResponse response =
            await _client.GetObjectAsync(
                request,
                cancellationToken);

        await response.ResponseStream.CopyToAsync(
            destination,
            cancellationToken);
    }

    public async Task<ObjectInfo?> GetObjectInfoAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateBucketAndKey(bucket, key);

        try
        {
            var request = new GetObjectMetadataRequest
            {
                BucketName = bucket,
                Key = key
            };

            GetObjectMetadataResponse response =
                await _client.GetObjectMetadataAsync(
                    request,
                    cancellationToken);

            return new ObjectInfo
            {
                Bucket = bucket,
                Key = key,
                Size = response.Headers.ContentLength,
                ETag = response.ETag,
                LastModified = ToDateTimeOffset(
                    response.LastModified),
                ContentType = response.ContentType,
                Metadata = ConvertMetadata(response.Metadata)
            };
        }
        catch (AmazonS3Exception exception)
            when (IsNotFound(exception))
        {
            return null;
        }
    }

    public async Task<bool> ObjectExistsAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default)
    {
        ObjectInfo? objectInfo =
            await GetObjectInfoAsync(
                bucket,
                key,
                cancellationToken);

        return objectInfo is not null;
    }

    public async IAsyncEnumerable<ObjectInfo> ListObjectsAsync(
        string bucket,
        ListObjectsOptions? options = null,
        [EnumeratorCancellation]
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);

        options ??= new ListObjectsOptions();

        string? continuationToken = null;

        do
        {
            var request = new ListObjectsV2Request
            {
                BucketName = bucket,
                Prefix = options.Prefix,
                Delimiter = options.Delimiter,
                MaxKeys = options.PageSize,
                ContinuationToken = continuationToken
            };

            ListObjectsV2Response response =
                await _client.ListObjectsV2Async(
                    request,
                    cancellationToken);

            if (response.S3Objects is not null)
            {
                foreach (S3Object item in response.S3Objects)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    yield return new ObjectInfo
                    {
                        Bucket = bucket,
                        Key = item.Key,
                        Size = item.Size ?? 0,
                        ETag = item.ETag,
                        LastModified = ToDateTimeOffset(
                            item.LastModified)
                    };
                }
            }

            continuationToken =
                response.IsTruncated == true
                    ? response.NextContinuationToken
                    : null;
        }
        while (!string.IsNullOrWhiteSpace(continuationToken));
    }

    public async Task DeleteObjectAsync(
        string bucket,
        string key,
        CancellationToken cancellationToken = default)
    {
        ValidateBucketAndKey(bucket, key);

        var request = new DeleteObjectRequest
        {
            BucketName = bucket,
            Key = key
        };

        await _client.DeleteObjectAsync(
            request,
            cancellationToken);
    }

    private static void ValidatePutObjectOptions(
    PutObjectOptions options)
    {
        const long minimumPartSizeBytes =
            5L * 1024 * 1024;

        const long maximumPartSizeBytes =
            5L * 1024 * 1024 * 1024;

        if (options.MultipartThresholdBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.MultipartThresholdBytes),
                options.MultipartThresholdBytes,
                "The multipart threshold must be greater than zero.");
        }

        if (options.PartSizeBytes < minimumPartSizeBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.PartSizeBytes),
                options.PartSizeBytes,
                "The multipart part size must be at least 5 MiB.");
        }

        if (options.PartSizeBytes > maximumPartSizeBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.PartSizeBytes),
                options.PartSizeBytes,
                "The multipart part size cannot exceed 5 GiB.");
        }

        if (options.MaxConcurrency <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.MaxConcurrency),
                options.MaxConcurrency,
                "Maximum concurrency must be greater than zero.");
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }

    private static bool IsNotFound(
        AmazonS3Exception exception)
    {
        return exception.StatusCode == HttpStatusCode.NotFound ||
               string.Equals(
                   exception.ErrorCode,
                   "NoSuchKey",
                   StringComparison.OrdinalIgnoreCase) ||
               string.Equals(
                   exception.ErrorCode,
                   "NotFound",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, string>
        ConvertMetadata(MetadataCollection metadata)
    {
        var result =
            new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

        foreach (string storedName in metadata.Keys)
        {
            string name = storedName.StartsWith(
                MetadataPrefix,
                StringComparison.OrdinalIgnoreCase)
                    ? storedName[MetadataPrefix.Length..]
                    : storedName;

            string? value = metadata[storedName];

            if (value is not null)
            {
                result[name] = value;
            }
        }

        return result;
    }

    private static DateTimeOffset? ToDateTimeOffset(
        DateTime? value)
    {
        return value.HasValue
            ? new DateTimeOffset(value.Value)
            : null;
    }

    private static void ValidateBucketAndKey(
        string bucket,
        string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
    }
}