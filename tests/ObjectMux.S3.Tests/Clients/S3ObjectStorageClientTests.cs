using System.Net;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Moq;
using ObjectMux.S3.Clients;
using ObjectMux.S3.Options;
using Xunit;
using StorageObjectInfo = ObjectMux.S3.Models.ObjectInfo;

namespace ObjectMux.S3.Tests.Clients;

public sealed class S3ObjectStorageClientTests
{
    private const long MiB = 1024L * 1024;
    private const long GiB = 1024L * 1024 * 1024;

    [Fact]
    public void Constructor_WithNullClient_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new S3ObjectStorageClient((IAmazonS3)null!));
    }

    [Fact]
    public async Task PutObjectAsync_SmallObject_UsesSinglePutAndMapsResponse()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "documents/example.txt";

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        using var content = new MemoryStream(
            Encoding.UTF8.GetBytes("Hello, ObjectMux!"));

        PutObjectRequest? capturedRequest = null;

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client => client.PutObjectAsync(
                It.IsAny<PutObjectRequest>(),
                cancellationToken))
            .Callback<PutObjectRequest, CancellationToken>(
                (request, _) => capturedRequest = request)
            .ReturnsAsync(new PutObjectResponse
            {
                ETag = "\"single-upload-etag\"",
                VersionId = "single-version-1"
            });

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var options = new PutObjectOptions
        {
            ContentType = "text/plain",
            LeaveOpen = true,
            MultipartThresholdBytes = 64 * MiB,
            PartSizeBytes = 16 * MiB,
            MaxConcurrency = 4,
            Metadata = new Dictionary<string, string>
            {
                ["owner"] = "Application",
                ["source"] = "unit-test"
            }
        };

        // Act
        var result = await subject.PutObjectAsync(
            bucket,
            key,
            content,
            options,
            cancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        Assert.Equal(
            bucket,
            capturedRequest.BucketName);

        Assert.Equal(
            key,
            capturedRequest.Key);

        Assert.Equal(
            "text/plain",
            capturedRequest.ContentType);

        Assert.Same(
            content,
            capturedRequest.InputStream);

        Assert.False(
            capturedRequest.AutoCloseStream);

        Assert.False(
            capturedRequest.AutoResetStreamPosition);

        Assert.Equal(
            "Application",
            capturedRequest.Metadata["owner"]);

        Assert.Equal(
            "unit-test",
            capturedRequest.Metadata["source"]);

        Assert.Equal(bucket, result.Bucket);
        Assert.Equal(key, result.Key);

        Assert.Equal(
            "\"single-upload-etag\"",
            result.ETag);

        Assert.Equal(
            "single-version-1",
            result.VersionId);

        Assert.True(content.CanRead);

        s3Client.Verify(
            client => client.PutObjectAsync(
                It.IsAny<PutObjectRequest>(),
                cancellationToken),
            Times.Once);

        s3Client.Verify(
            client => client.InitiateMultipartUploadAsync(
                It.IsAny<InitiateMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        s3Client.Verify(
            client => client.UploadPartAsync(
                It.IsAny<UploadPartRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        s3Client.Verify(
            client => client.CompleteMultipartUploadAsync(
                It.IsAny<CompleteMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PutObjectAsync_LargeObject_UsesMultipartUploadAndMapsResponse()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "large/example.bin";
        const string uploadId = "multipart-upload-123";

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        // 11 MiB produces three parts when PartSizeBytes is 5 MiB:
        // 5 MiB, 5 MiB, and 1 MiB.
        using var content = new MemoryStream(
            new byte[checked((int)(11 * MiB))],
            writable: false);

        InitiateMultipartUploadRequest? initiateRequest = null;
        CompleteMultipartUploadRequest? completeRequest = null;

        var uploadPartRequests =
            new List<UploadPartRequest>();

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.InitiateMultipartUploadAsync(
                    It.IsAny<InitiateMultipartUploadRequest>(),
                    cancellationToken))
            .Callback<
                InitiateMultipartUploadRequest,
                CancellationToken>(
                (request, _) => initiateRequest = request)
            .ReturnsAsync(
                new InitiateMultipartUploadResponse
                {
                    UploadId = uploadId
                });

        s3Client
            .Setup(client => client.UploadPartAsync(
                It.IsAny<UploadPartRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback<UploadPartRequest, CancellationToken>(
                (request, _) =>
                {
                    lock (uploadPartRequests)
                    {
                        uploadPartRequests.Add(request);
                    }
                })
            .Returns(
                (
                    UploadPartRequest request,
                    CancellationToken _) =>
                    Task.FromResult(
                        new UploadPartResponse
                        {
                            PartNumber = request.PartNumber,
                            ETag =
                                $"\"part-{request.PartNumber}-etag\""
                        }));

        s3Client
            .Setup(client =>
                client.CompleteMultipartUploadAsync(
                    It.IsAny<CompleteMultipartUploadRequest>(),
                    cancellationToken))
            .Callback<
                CompleteMultipartUploadRequest,
                CancellationToken>(
                (request, _) => completeRequest = request)
            .ReturnsAsync(
                new CompleteMultipartUploadResponse
                {
                    ETag = "\"multipart-etag\"",
                    VersionId = "multipart-version-1"
                });

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var options = new PutObjectOptions
        {
            ContentType = "application/octet-stream",
            LeaveOpen = true,
            MultipartThresholdBytes = 5 * MiB,
            PartSizeBytes = 5 * MiB,
            MaxConcurrency = 4,
            Metadata = new Dictionary<string, string>
            {
                ["upload-type"] = "multipart",
                ["owner"] = "Application"
            }
        };

        // Act
        var result = await subject.PutObjectAsync(
            bucket,
            key,
            content,
            options,
            cancellationToken);

        // Assert
        Assert.NotNull(initiateRequest);

        Assert.Equal(
            bucket,
            initiateRequest.BucketName);

        Assert.Equal(
            key,
            initiateRequest.Key);

        Assert.Equal(
            "application/octet-stream",
            initiateRequest.ContentType);

        Assert.Equal(
            "multipart",
            initiateRequest.Metadata["upload-type"]);

        Assert.Equal(
            "Application",
            initiateRequest.Metadata["owner"]);

        UploadPartRequest[] orderedParts;

        lock (uploadPartRequests)
        {
            orderedParts = uploadPartRequests
                .OrderBy(request => request.PartNumber)
                .ToArray();
        }

        Assert.Equal(3, orderedParts.Length);

        Assert.Equal(
            1,
            orderedParts[0].PartNumber);

        Assert.Equal(
            5 * MiB,
            orderedParts[0].PartSize);

        Assert.False(
            orderedParts[0].IsLastPart);

        Assert.Equal(
            uploadId,
            orderedParts[0].UploadId);

        Assert.Equal(
            bucket,
            orderedParts[0].BucketName);

        Assert.Equal(
            key,
            orderedParts[0].Key);

        Assert.Same(
            content,
            orderedParts[0].InputStream);

        Assert.Equal(
            2,
            orderedParts[1].PartNumber);

        Assert.Equal(
            5 * MiB,
            orderedParts[1].PartSize);

        Assert.False(
            orderedParts[1].IsLastPart);

        Assert.Equal(
            3,
            orderedParts[2].PartNumber);

        Assert.Equal(
            1 * MiB,
            orderedParts[2].PartSize);

        Assert.True(
            orderedParts[2].IsLastPart);

        Assert.NotNull(completeRequest);

        Assert.Equal(
            bucket,
            completeRequest.BucketName);

        Assert.Equal(
            key,
            completeRequest.Key);

        Assert.Equal(
            uploadId,
            completeRequest.UploadId);

        Assert.Equal(
            3,
            completeRequest.PartETags.Count);

        Assert.Equal(bucket, result.Bucket);
        Assert.Equal(key, result.Key);

        Assert.Equal(
            "\"multipart-etag\"",
            result.ETag);

        Assert.Equal(
            "multipart-version-1",
            result.VersionId);

        Assert.True(content.CanRead);

        s3Client.Verify(
            client => client.PutObjectAsync(
                It.IsAny<PutObjectRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);

        s3Client.Verify(
            client => client.InitiateMultipartUploadAsync(
                It.IsAny<InitiateMultipartUploadRequest>(),
                cancellationToken),
            Times.Once);

        s3Client.Verify(
            client => client.UploadPartAsync(
                It.IsAny<UploadPartRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(3));

        s3Client.Verify(
            client => client.CompleteMultipartUploadAsync(
                It.IsAny<CompleteMultipartUploadRequest>(),
                cancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task PutObjectAsync_ObjectAtThreshold_UsesMultipartUpload()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "exact-threshold.bin";
        const string uploadId = "threshold-upload";

        using var content = new MemoryStream(
            new byte[checked((int)(5 * MiB))],
            writable: false);

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.InitiateMultipartUploadAsync(
                    It.IsAny<InitiateMultipartUploadRequest>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new InitiateMultipartUploadResponse
                {
                    UploadId = uploadId
                });

        s3Client
            .Setup(client => client.UploadPartAsync(
                It.IsAny<UploadPartRequest>(),
                It.IsAny<CancellationToken>()))
            .Returns(
                (
                    UploadPartRequest request,
                    CancellationToken _) =>
                    Task.FromResult(
                        new UploadPartResponse
                        {
                            PartNumber = request.PartNumber,
                            ETag = "\"threshold-part-etag\""
                        }));

        s3Client
            .Setup(client =>
                client.CompleteMultipartUploadAsync(
                    It.IsAny<CompleteMultipartUploadRequest>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new CompleteMultipartUploadResponse
                {
                    ETag = "\"threshold-etag\""
                });

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var options = new PutObjectOptions
        {
            MultipartThresholdBytes = 5 * MiB,
            PartSizeBytes = 5 * MiB
        };

        // Act
        await subject.PutObjectAsync(
            bucket,
            key,
            content,
            options);

        // Assert
        s3Client.Verify(
            client => client.InitiateMultipartUploadAsync(
                It.IsAny<InitiateMultipartUploadRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Once);

        s3Client.Verify(
            client => client.PutObjectAsync(
                It.IsAny<PutObjectRequest>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public async Task PutObjectAsync_WithInvalidMultipartThreshold_Throws(
        long threshold)
    {
        var options = new PutObjectOptions
        {
            MultipartThresholdBytes = threshold
        };

        ArgumentOutOfRangeException exception =
            await AssertInvalidPutOptionsAsync(options);

        Assert.Equal(
            nameof(PutObjectOptions.MultipartThresholdBytes),
            exception.ParamName);
    }

    [Fact]
    public async Task PutObjectAsync_WithPartSizeBelowFiveMiB_Throws()
    {
        var options = new PutObjectOptions
        {
            PartSizeBytes = (5 * MiB) - 1
        };

        ArgumentOutOfRangeException exception =
            await AssertInvalidPutOptionsAsync(options);

        Assert.Equal(
            nameof(PutObjectOptions.PartSizeBytes),
            exception.ParamName);
    }

    [Fact]
    public async Task PutObjectAsync_WithPartSizeAboveFiveGiB_Throws()
    {
        var options = new PutObjectOptions
        {
            PartSizeBytes = (5 * GiB) + 1
        };

        ArgumentOutOfRangeException exception =
            await AssertInvalidPutOptionsAsync(options);

        Assert.Equal(
            nameof(PutObjectOptions.PartSizeBytes),
            exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task PutObjectAsync_WithInvalidMaxConcurrency_Throws(
        int maxConcurrency)
    {
        var options = new PutObjectOptions
        {
            MaxConcurrency = maxConcurrency
        };

        ArgumentOutOfRangeException exception =
            await AssertInvalidPutOptionsAsync(options);

        Assert.Equal(
            nameof(PutObjectOptions.MaxConcurrency),
            exception.ParamName);
    }

    [Theory]
    [InlineData(null, "valid-key")]
    [InlineData("", "valid-key")]
    [InlineData("   ", "valid-key")]
    [InlineData("valid-bucket", null)]
    [InlineData("valid-bucket", "")]
    [InlineData("valid-bucket", "   ")]
    public async Task PutObjectAsync_WithInvalidBucketOrKey_Throws(
        string? bucket,
        string? key)
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        using var content = new MemoryStream(
            new byte[] { 1, 2, 3 });

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => subject.PutObjectAsync(
                bucket!,
                key!,
                content));
    }

    [Fact]
    public async Task PutObjectAsync_WithNullContent_ThrowsArgumentNullException()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => subject.PutObjectAsync(
                "test-bucket",
                "test-key",
                null!));
    }

    [Fact]
    public async Task PutObjectAsync_WithUnreadableStream_ThrowsArgumentException()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var content = new MemoryStream();
        content.Dispose();

        await Assert.ThrowsAsync<ArgumentException>(
            () => subject.PutObjectAsync(
                "test-bucket",
                "test-key",
                content));
    }

    [Fact]
    public async Task DownloadObjectAsync_CopiesResponseIntoDestination()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "documents/example.txt";
        const string expectedContent = "Downloaded from S3";

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        byte[] sourceBytes =
            Encoding.UTF8.GetBytes(expectedContent);

        GetObjectRequest? capturedRequest = null;

        var response = new GetObjectResponse
        {
            ResponseStream = new MemoryStream(
                sourceBytes,
                writable: false)
        };

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client => client.GetObjectAsync(
                It.IsAny<GetObjectRequest>(),
                cancellationToken))
            .Callback<GetObjectRequest, CancellationToken>(
                (request, _) => capturedRequest = request)
            .ReturnsAsync(response);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        using var destination =
            new MemoryStream();

        // Act
        await subject.DownloadObjectAsync(
            bucket,
            key,
            destination,
            cancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        Assert.Equal(
            bucket,
            capturedRequest.BucketName);

        Assert.Equal(
            key,
            capturedRequest.Key);

        string actualContent =
            Encoding.UTF8.GetString(
                destination.ToArray());

        Assert.Equal(
            expectedContent,
            actualContent);

        s3Client.Verify(
            client => client.GetObjectAsync(
                It.IsAny<GetObjectRequest>(),
                cancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task DownloadObjectAsync_WithNullDestination_ThrowsArgumentNullException()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => subject.DownloadObjectAsync(
                "test-bucket",
                "test-key",
                null!));
    }

    [Fact]
    public async Task DownloadObjectAsync_WithUnwritableDestination_ThrowsArgumentException()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        using var destination = new MemoryStream(
            Array.Empty<byte>(),
            writable: false);

        await Assert.ThrowsAsync<ArgumentException>(
            () => subject.DownloadObjectAsync(
                "test-bucket",
                "test-key",
                destination));
    }

    [Fact]
    public async Task GetObjectInfoAsync_MapsMetadataResponse()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "documents/example.json";

        DateTime lastModified =
            new(
                2026,
                7,
                3,
                12,
                30,
                0,
                DateTimeKind.Utc);

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        GetObjectMetadataRequest? capturedRequest = null;

        var response = new GetObjectMetadataResponse
        {
            ETag = "\"metadata-etag\"",
            LastModified = lastModified,
            ContentType = "application/json"
        };

        response.Headers.ContentLength = 321;

        response.Metadata.Add(
            "owner",
            "Application");

        response.Metadata.Add(
            "category",
            "documents");

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.GetObjectMetadataAsync(
                    It.IsAny<GetObjectMetadataRequest>(),
                    cancellationToken))
            .Callback<
                GetObjectMetadataRequest,
                CancellationToken>(
                (request, _) => capturedRequest = request)
            .ReturnsAsync(response);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        // Act
        var result = await subject.GetObjectInfoAsync(
            bucket,
            key,
            cancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        Assert.Equal(
            bucket,
            capturedRequest.BucketName);

        Assert.Equal(
            key,
            capturedRequest.Key);

        Assert.NotNull(result);

        Assert.Equal(bucket, result.Bucket);
        Assert.Equal(key, result.Key);
        Assert.Equal(321L, result.Size);

        Assert.Equal(
            "\"metadata-etag\"",
            result.ETag);

        Assert.Equal(
            "application/json",
            result.ContentType);

        Assert.Equal(
            new DateTimeOffset(lastModified),
            result.LastModified);

        Assert.Equal(
            "Application",
            result.Metadata["owner"]);

        Assert.Equal(
            "documents",
            result.Metadata["category"]);

        Assert.DoesNotContain(
            "x-amz-meta-owner",
            result.Metadata.Keys);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "Unknown")]
    [InlineData(HttpStatusCode.BadRequest, "NoSuchKey")]
    [InlineData(HttpStatusCode.BadRequest, "NotFound")]
    public async Task GetObjectInfoAsync_WhenObjectIsMissing_ReturnsNull(
        HttpStatusCode statusCode,
        string errorCode)
    {
        AmazonS3Exception exception =
            CreateS3Exception(
                statusCode,
                errorCode);

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.GetObjectMetadataAsync(
                    It.IsAny<GetObjectMetadataRequest>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var result =
            await subject.GetObjectInfoAsync(
                "test-bucket",
                "missing-object");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetObjectInfoAsync_WithNonNotFoundError_PropagatesException()
    {
        AmazonS3Exception expectedException =
            CreateS3Exception(
                HttpStatusCode.Forbidden,
                "AccessDenied");

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.GetObjectMetadataAsync(
                    It.IsAny<GetObjectMetadataRequest>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(expectedException);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        AmazonS3Exception actualException =
            await Assert.ThrowsAsync<AmazonS3Exception>(
                () => subject.GetObjectInfoAsync(
                    "test-bucket",
                    "protected-object"));

        Assert.Same(
            expectedException,
            actualException);
    }

    [Fact]
    public async Task ObjectExistsAsync_WhenMetadataIsFound_ReturnsTrue()
    {
        var response =
            new GetObjectMetadataResponse();

        response.Headers.ContentLength = 100;

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.GetObjectMetadataAsync(
                    It.IsAny<GetObjectMetadataRequest>(),
                    It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        bool exists =
            await subject.ObjectExistsAsync(
                "test-bucket",
                "existing-object");

        Assert.True(exists);
    }

    [Fact]
    public async Task ObjectExistsAsync_WhenMetadataIsNotFound_ReturnsFalse()
    {
        AmazonS3Exception exception =
            CreateS3Exception(
                HttpStatusCode.NotFound,
                "NoSuchKey");

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.GetObjectMetadataAsync(
                    It.IsAny<GetObjectMetadataRequest>(),
                    It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        bool exists =
            await subject.ObjectExistsAsync(
                "test-bucket",
                "missing-object");

        Assert.False(exists);
    }

    [Fact]
    public async Task ListObjectsAsync_MapsOptionsAndPaginates()
    {
        // Arrange
        const string bucket = "test-bucket";

        DateTime firstModified =
            new(
                2026,
                7,
                1,
                10,
                0,
                0,
                DateTimeKind.Utc);

        DateTime secondModified =
            new(
                2026,
                7,
                2,
                11,
                0,
                0,
                DateTimeKind.Utc);

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        var responses =
            new Queue<ListObjectsV2Response>(
                new[]
                {
                    new ListObjectsV2Response
                    {
                        IsTruncated = true,
                        NextContinuationToken =
                            "continuation-token-2",
                        S3Objects = new List<S3Object>
                        {
                            new()
                            {
                                Key =
                                    "documents/first.txt",
                                Size = 10,
                                ETag = "\"etag-1\"",
                                LastModified =
                                    firstModified
                            }
                        }
                    },
                    new ListObjectsV2Response
                    {
                        IsTruncated = false,
                        S3Objects = new List<S3Object>
                        {
                            new()
                            {
                                Key =
                                    "documents/second.txt",
                                Size = 20,
                                ETag = "\"etag-2\"",
                                LastModified =
                                    secondModified
                            }
                        }
                    }
                });

        var capturedRequests =
            new List<ListObjectsV2Request>();

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.ListObjectsV2Async(
                    It.IsAny<ListObjectsV2Request>(),
                    cancellationToken))
            .Callback<
                ListObjectsV2Request,
                CancellationToken>(
                (request, _) =>
                    capturedRequests.Add(request))
            .Returns(
                () => Task.FromResult(
                    responses.Dequeue()));

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        var options = new ListObjectsOptions
        {
            Prefix = "documents/",
            Delimiter = "/",
            PageSize = 25
        };

        // Act
        List<StorageObjectInfo> results =
            await ToListAsync(
                subject.ListObjectsAsync(
                    bucket,
                    options,
                    cancellationToken));

        // Assert
        Assert.Equal(
            2,
            capturedRequests.Count);

        Assert.Equal(
            bucket,
            capturedRequests[0].BucketName);

        Assert.Equal(
            "documents/",
            capturedRequests[0].Prefix);

        Assert.Equal(
            "/",
            capturedRequests[0].Delimiter);

        Assert.Equal(
            25,
            capturedRequests[0].MaxKeys);

        Assert.Null(
            capturedRequests[0].ContinuationToken);

        Assert.Equal(
            "continuation-token-2",
            capturedRequests[1].ContinuationToken);

        Assert.Collection(
            results,
            first =>
            {
                Assert.Equal(
                    bucket,
                    first.Bucket);

                Assert.Equal(
                    "documents/first.txt",
                    first.Key);

                Assert.Equal(
                    10L,
                    first.Size);

                Assert.Equal(
                    "\"etag-1\"",
                    first.ETag);

                Assert.Equal(
                    new DateTimeOffset(firstModified),
                    first.LastModified);
            },
            second =>
            {
                Assert.Equal(
                    bucket,
                    second.Bucket);

                Assert.Equal(
                    "documents/second.txt",
                    second.Key);

                Assert.Equal(
                    20L,
                    second.Size);

                Assert.Equal(
                    "\"etag-2\"",
                    second.ETag);

                Assert.Equal(
                    new DateTimeOffset(secondModified),
                    second.LastModified);
            });

        s3Client.Verify(
            client => client.ListObjectsV2Async(
                It.IsAny<ListObjectsV2Request>(),
                cancellationToken),
            Times.Exactly(2));
    }

    [Fact]
    public async Task ListObjectsAsync_WithInvalidBucket_ThrowsWhenEnumerated()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => ToListAsync(
                subject.ListObjectsAsync("   ")));
    }

    [Fact]
    public async Task ListObjectsAsync_WhenCancelled_ThrowsOperationCanceledException()
    {
        using var cancellationSource =
            new CancellationTokenSource();

        cancellationSource.Cancel();

        var response = new ListObjectsV2Response
        {
            IsTruncated = false,
            S3Objects = new List<S3Object>
            {
                new()
                {
                    Key = "cancelled-object",
                    Size = 1
                }
            }
        };

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.ListObjectsV2Async(
                    It.IsAny<ListObjectsV2Request>(),
                    cancellationSource.Token))
            .ReturnsAsync(response);

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        await Assert.ThrowsAnyAsync<
            OperationCanceledException>(
            () => ToListAsync(
                subject.ListObjectsAsync(
                    "test-bucket",
                    cancellationToken:
                        cancellationSource.Token)));
    }

    [Fact]
    public async Task DeleteObjectAsync_CreatesExpectedRequest()
    {
        // Arrange
        const string bucket = "test-bucket";
        const string key = "documents/delete-me.txt";

        using var cancellationSource =
            new CancellationTokenSource();

        CancellationToken cancellationToken =
            cancellationSource.Token;

        DeleteObjectRequest? capturedRequest = null;

        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        s3Client
            .Setup(client =>
                client.DeleteObjectAsync(
                    It.IsAny<DeleteObjectRequest>(),
                    cancellationToken))
            .Callback<
                DeleteObjectRequest,
                CancellationToken>(
                (request, _) => capturedRequest = request)
            .ReturnsAsync(
                new DeleteObjectResponse());

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        // Act
        await subject.DeleteObjectAsync(
            bucket,
            key,
            cancellationToken);

        // Assert
        Assert.NotNull(capturedRequest);

        Assert.Equal(
            bucket,
            capturedRequest.BucketName);

        Assert.Equal(
            key,
            capturedRequest.Key);

        s3Client.Verify(
            client => client.DeleteObjectAsync(
                It.IsAny<DeleteObjectRequest>(),
                cancellationToken),
            Times.Once);
    }

    [Fact]
    public void Dispose_WithInjectedClient_DoesNotDisposeInjectedClient()
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        var subject =
            new S3ObjectStorageClient(s3Client.Object);

        subject.Dispose();

        s3Client.Verify(
            client => client.Dispose(),
            Times.Never);
    }

    private static Mock<IAmazonS3> CreateS3ClientMock()
    {
        var mock =
            new Mock<IAmazonS3>(
                MockBehavior.Strict);

        // TransferUtility accesses the client configuration for
        // telemetry, checksums, buffering, and transfer settings.
        mock
            .SetupGet(client => client.Config)
            .Returns(new AmazonS3Config());

        return mock;
    }

    private static async Task<
        ArgumentOutOfRangeException>
        AssertInvalidPutOptionsAsync(
            PutObjectOptions options)
    {
        Mock<IAmazonS3> s3Client =
            CreateS3ClientMock();

        using var subject =
            new S3ObjectStorageClient(s3Client.Object);

        using var content =
            new MemoryStream(
                new byte[] { 1, 2, 3 });

        return await Assert.ThrowsAsync<
            ArgumentOutOfRangeException>(
            () => subject.PutObjectAsync(
                "test-bucket",
                "test-key",
                content,
                options));
    }

    private static AmazonS3Exception CreateS3Exception(
        HttpStatusCode statusCode,
        string errorCode)
    {
        return new AmazonS3Exception(
            message: $"S3 returned {errorCode}.",
            errorType: ErrorType.Sender,
            errorCode: errorCode,
            requestId: "unit-test-request-id",
            statusCode: statusCode);
    }

    private static async Task<List<T>> ToListAsync<T>(
        IAsyncEnumerable<T> source)
    {
        var results = new List<T>();

        await foreach (T item in source)
        {
            results.Add(item);
        }

        return results;
    }
}