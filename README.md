# ObjectMux.S3

ObjectMux.S3 is a provider-neutral .NET class library for working with AWS S3 and S3-compatible object storage services.

Supported services include:

* AWS S3
* MinIO
* RustFS
* SeaweedFS
* Other S3-compatible object stores

The library provides one interface for uploading, downloading, listing, inspecting, and deleting objects without tying application code to a specific storage provider.

## Framework compatibility

ObjectMux.S3 targets .NET 8:

```xml
<TargetFramework>net8.0</TargetFramework>
```

It can be used by applications targeting:

* .NET 8
* .NET 9
* .NET 10

Because the library targets .NET 8, it only uses APIs available in .NET 8 while remaining compatible with newer .NET applications.

## Current features

| Feature                        | Supported |
| ------------------------------ | --------: |
| AWS S3                         |       Yes |
| Custom S3-compatible endpoints |       Yes |
| Stream uploads                 |       Yes |
| Automatic multipart uploads    |       Yes |
| Stream downloads               |       Yes |
| Object existence checks        |       Yes |
| Object metadata                |       Yes |
| Paginated object listing       |       Yes |
| Object deletion                |       Yes |
| Cancellation tokens            |       Yes |
| Custom metadata                |       Yes |
| AWS credential chain           |       Yes |
| Direct credentials             |       Yes |

## Add ObjectMux.S3 to your project

Until ObjectMux.S3 is published as a NuGet package, add it as a project reference.

```powershell
dotnet add .\YourProject\YourProject.csproj reference `
  .\src\ObjectMux.S3\ObjectMux.S3.csproj
```

You can also add the reference directly to your project file:

```xml
<ItemGroup>
  <ProjectReference Include="..\ObjectMux.S3\ObjectMux.S3.csproj" />
</ItemGroup>
```

## Configure AWS S3

When connecting directly to AWS S3, leave `ServiceUrl` unset.

```csharp
using ObjectMux.S3.Clients;
using ObjectMux.S3.Configuration;

var options = new S3StorageOptions
{
    Region = "us-east-1"
};

using var storage = new S3ObjectStorageClient(options);
```

The AWS SDK default credential chain will be used.

Credentials may be loaded from sources such as:

* Environment variables
* AWS credential profiles
* EC2 instance roles
* ECS task roles
* Other supported AWS identity providers

Credentials can also be supplied directly:

```csharp
var options = new S3StorageOptions
{
    Region = "us-east-1",
    AccessKey = "your-access-key",
    SecretKey = "your-secret-key"
};

using var storage = new S3ObjectStorageClient(options);
```

Do not store access keys or secret keys directly in source code in production applications.

## Configure an S3-compatible provider

Set `ServiceUrl` when connecting to MinIO, RustFS, SeaweedFS, or another S3-compatible provider.

```csharp
using ObjectMux.S3.Clients;
using ObjectMux.S3.Configuration;

var options = new S3StorageOptions
{
    ServiceUrl = "http://localhost:9000",
    AccessKey = "admin",
    SecretKey = "password",
    Region = "us-east-1",
    ForcePathStyle = true
};

using var storage = new S3ObjectStorageClient(options);
```

`ServiceUrl` should contain the base address of the storage service.

Correct:

```text
http://localhost:9000
```

Incorrect:

```text
http://localhost:9000/my-bucket/my-object.txt
```

The bucket and object key are supplied separately when calling the library methods.

### Example service URLs

| Provider                     | Example service URL           |
| ---------------------------- | ----------------------------- |
| MinIO                        | `http://localhost:9000`       |
| RustFS                       | `http://localhost:9000`       |
| SeaweedFS S3 gateway         | `http://localhost:8333`       |
| Remote S3-compatible service | `https://storage.example.com` |

Custom endpoints use path-style requests by default unless `ForcePathStyle` is explicitly changed.

## Upload an object

ObjectMux automatically chooses between a normal upload and a multipart upload.

```csharp
using System.Text;
using ObjectMux.S3.Options;

await using var content = new MemoryStream(
    Encoding.UTF8.GetBytes("Hello from ObjectMux!"));

var result = await storage.PutObjectAsync(
    bucket: "documents",
    key: "examples/hello.txt",
    content: content,
    options: new PutObjectOptions
    {
        ContentType = "text/plain",
        LeaveOpen = true,
        Metadata = new Dictionary<string, string>
        {
            ["uploaded-by"] = "ObjectMux",
            ["category"] = "example"
        }
    });

Console.WriteLine($"Uploaded: {result.Bucket}/{result.Key}");
Console.WriteLine($"ETag: {result.ETag}");
Console.WriteLine($"Version: {result.VersionId}");
```

## Automatic multipart uploads

The default upload settings are:

| Setting                             | Default |
| ----------------------------------- | ------: |
| Multipart threshold                 |  64 MiB |
| Multipart part size                 |  16 MiB |
| Maximum concurrent service requests |       4 |
| Leave source stream open            |     Yes |

Objects smaller than the multipart threshold use a normal S3 `PutObject` upload.

Objects at or above the multipart threshold use a multipart upload.

```csharp
var options = new PutObjectOptions
{
    ContentType = "application/octet-stream",

    MultipartThresholdBytes =
        64L * 1024 * 1024,

    PartSizeBytes =
        16L * 1024 * 1024,

    MaxConcurrency = 4,

    LeaveOpen = true
};

await storage.PutObjectAsync(
    "documents",
    "large-files/archive.bin",
    content,
    options);
```

The same `PutObjectAsync` method is used for both normal and multipart uploads.

Application code does not need to manually start, upload, complete, or abort a multipart upload.

### Multipart validation

ObjectMux validates the multipart settings before starting an upload.

* The multipart threshold must be greater than zero.
* The part size must be at least 5 MiB.
* The part size cannot exceed 5 GiB.
* Maximum concurrency must be greater than zero.

Invalid values cause an `ArgumentOutOfRangeException`.

### Uploading from the current stream position

ObjectMux uploads from the stream's current position.

```csharp
content.Position = 100;

await storage.PutObjectAsync(
    "documents",
    "partial-content.bin",
    content);
```

The first 100 bytes are skipped in this example.

Set the stream position yourself before calling `PutObjectAsync` when a different starting position is required.

## Upload metadata

Custom metadata can be supplied through `PutObjectOptions`.

```csharp
var options = new PutObjectOptions
{
    ContentType = "application/pdf",
    Metadata = new Dictionary<string, string>
    {
        ["organization"] = "example",
        ["document-type"] = "report",
        ["uploaded-by"] = "ObjectMux"
    }
};

await storage.PutObjectAsync(
    "documents",
    "reports/report.pdf",
    fileStream,
    options);
```

## Source stream ownership

By default, ObjectMux leaves the source stream open after an upload:

```csharp
var options = new PutObjectOptions
{
    LeaveOpen = true
};
```

To allow the upload operation to close the source stream:

```csharp
var options = new PutObjectOptions
{
    LeaveOpen = false
};
```

## Download an object to a file

```csharp
await using var destination =
    File.Create("downloaded-file.txt");

await storage.DownloadObjectAsync(
    bucket: "documents",
    key: "examples/hello.txt",
    destination: destination);
```

## Download an object into memory

```csharp
using System.Text;

await using var destination = new MemoryStream();

await storage.DownloadObjectAsync(
    "documents",
    "examples/hello.txt",
    destination);

string text =
    Encoding.UTF8.GetString(destination.ToArray());

Console.WriteLine(text);
```

The destination stream must be writable.

ObjectMux does not close the destination stream.

## Check whether an object exists

```csharp
bool exists = await storage.ObjectExistsAsync(
    "documents",
    "examples/hello.txt");

Console.WriteLine($"Object exists: {exists}");
```

The method returns:

* `true` when the object exists
* `false` when the provider returns a not-found response

Other errors, such as access-denied errors, are allowed to propagate to the caller.

## Get object information

```csharp
var objectInfo = await storage.GetObjectInfoAsync(
    "documents",
    "examples/hello.txt");

if (objectInfo is null)
{
    Console.WriteLine("Object was not found.");
}
else
{
    Console.WriteLine($"Bucket: {objectInfo.Bucket}");
    Console.WriteLine($"Key: {objectInfo.Key}");
    Console.WriteLine($"Size: {objectInfo.Size}");
    Console.WriteLine(
        $"Content type: {objectInfo.ContentType}");

    Console.WriteLine($"ETag: {objectInfo.ETag}");
    Console.WriteLine(
        $"Last modified: {objectInfo.LastModified}");

    foreach (var metadata in objectInfo.Metadata)
    {
        Console.WriteLine(
            $"{metadata.Key}: {metadata.Value}");
    }
}
```

`GetObjectInfoAsync` returns `null` when the object does not exist.

Returned metadata names do not include the internal `x-amz-meta-` prefix.

## List objects

```csharp
using ObjectMux.S3.Options;

var options = new ListObjectsOptions
{
    Prefix = "examples/",
    PageSize = 100
};

await foreach (var item in storage.ListObjectsAsync(
    "documents",
    options))
{
    Console.WriteLine(
        $"{item.Key} - {item.Size} bytes");
}
```

ObjectMux automatically follows continuation tokens and returns objects from all provider pages.

## Folder-like object listing

S3-compatible storage does not contain real folders.

Folder-like behavior is created through object-key prefixes and delimiters.

```csharp
var options = new ListObjectsOptions
{
    Prefix = "examples/",
    Delimiter = "/",
    PageSize = 100
};

await foreach (var item in storage.ListObjectsAsync(
    "documents",
    options))
{
    Console.WriteLine(item.Key);
}
```

## Delete an object

```csharp
await storage.DeleteObjectAsync(
    "documents",
    "examples/hello.txt");
```

## Use an existing AWS S3 client

An existing `IAmazonS3` client can be injected into ObjectMux.

```csharp
using Amazon.S3;
using ObjectMux.S3.Clients;

IAmazonS3 amazonS3Client =
    new AmazonS3Client();

using var storage =
    new S3ObjectStorageClient(amazonS3Client);
```

When an existing `IAmazonS3` instance is injected, ObjectMux does not dispose it.

The application remains responsible for the lifetime of the injected client.

When ObjectMux creates the client from `S3StorageOptions`, disposing `S3ObjectStorageClient` also disposes the internally created client.

## Cancellation

All storage operations accept a `CancellationToken`.

```csharp
using var cancellationSource =
    new CancellationTokenSource(
        TimeSpan.FromSeconds(30));

await storage.DeleteObjectAsync(
    "documents",
    "examples/hello.txt",
    cancellationSource.Token);
```

Cancellation is also supported during:

* Normal uploads
* Multipart uploads
* Downloads
* Object metadata requests
* Object existence checks
* Object listing
* Object deletion

## Supported operations

| Operation                  | Method                |
| -------------------------- | --------------------- |
| Upload an object           | `PutObjectAsync`      |
| Automatic multipart upload | `PutObjectAsync`      |
| Download an object         | `DownloadObjectAsync` |
| Get object information     | `GetObjectInfoAsync`  |
| Check object existence     | `ObjectExistsAsync`   |
| List objects               | `ListObjectsAsync`    |
| Delete an object           | `DeleteObjectAsync`   |

## Error behavior

ObjectMux performs local argument validation before sending requests.

Examples of rejected input include:

* Empty bucket names
* Empty object keys
* Null upload streams
* Unreadable upload streams
* Null download destinations
* Unwritable download streams
* Invalid multipart thresholds
* Invalid multipart part sizes
* Invalid multipart concurrency values

Provider errors are generally allowed to propagate.

The following not-found responses are converted into a missing-object result:

* HTTP 404
* `NoSuchKey`
* `NotFound`

`GetObjectInfoAsync` returns `null` for these responses.

`ObjectExistsAsync` returns `false` for these responses.

## Run the unit tests

From the repository root:

```powershell
dotnet test `
  .\tests\ObjectMux.S3.Tests\ObjectMux.S3.Tests.csproj
```

The tests use a mocked `IAmazonS3` client.

They do not require a running AWS S3, MinIO, RustFS, or SeaweedFS instance.

## Unit test coverage

| Test area                        | What is verified                                                                       |
| -------------------------------- | -------------------------------------------------------------------------------------- |
| Constructor validation           | A null `IAmazonS3` client is rejected                                                  |
| Small uploads                    | Objects below the threshold use a normal `PutObject` request                           |
| Multipart uploads                | Objects at or above the threshold use multipart upload                                 |
| Multipart initiation             | Bucket, key, content type, and metadata are mapped correctly                           |
| Multipart parts                  | Correct part numbers, part sizes, upload ID, and final-part state are used             |
| Multipart completion             | Uploaded part ETags are passed to the completion request                               |
| Multipart result                 | Multipart ETag and version ID are returned correctly                                   |
| Threshold boundary               | An object exactly equal to the threshold uses multipart upload                         |
| Multipart threshold validation   | Zero and negative thresholds are rejected                                              |
| Multipart part-size validation   | Part sizes below 5 MiB and above 5 GiB are rejected                                    |
| Multipart concurrency validation | Zero and negative concurrency values are rejected                                      |
| Upload request                   | Bucket, key, stream, content type, metadata, and stream ownership are mapped correctly |
| Upload result                    | Bucket, key, ETag, and version ID are returned correctly                               |
| Upload validation                | Invalid buckets, keys, null streams, and unreadable streams are rejected               |
| Download request                 | The correct bucket and key are sent to the provider                                    |
| Download content                 | The provider response stream is copied to the destination stream                       |
| Download validation              | Null and unwritable destination streams are rejected                                   |
| Object information               | Size, ETag, content type, modified time, and metadata are mapped correctly             |
| Metadata normalization           | The `x-amz-meta-` prefix is removed from returned metadata names                       |
| Missing objects                  | HTTP 404, `NoSuchKey`, and `NotFound` responses return `null`                          |
| Error propagation                | Errors such as `AccessDenied` are not hidden                                           |
| Object existence                 | Existing objects return `true`; missing objects return `false`                         |
| Object listing                   | Prefix, delimiter, page size, and continuation tokens are mapped correctly             |
| Listing pagination               | Results from multiple provider pages are returned                                      |
| Listing cancellation             | Cancellation stops asynchronous enumeration                                            |
| Delete request                   | The correct bucket and key are sent to the provider                                    |
| Client ownership                 | An injected `IAmazonS3` client is not disposed by ObjectMux                            |

## Project structure

```text
ObjectMux/
├── src/
│   └── ObjectMux.S3/
│       ├── Abstractions/
│       │   └── IObjectStorageClient.cs
│       ├── Clients/
│       │   ├── S3ClientFactory.cs
│       │   └── S3ObjectStorageClient.cs
│       ├── Configuration/
│       │   └── S3StorageOptions.cs
│       ├── Models/
│       │   ├── ObjectInfo.cs
│       │   └── PutObjectResult.cs
│       ├── Options/
│       │   ├── ListObjectsOptions.cs
│       │   └── PutObjectOptions.cs
│       └── ObjectMux.S3.csproj
├── tests/
│   └── ObjectMux.S3.Tests/
│       ├── Clients/
│       │   └── S3ObjectStorageClientTests.cs
│       └── ObjectMux.S3.Tests.csproj
└── ObjectMux.slnx
```

## License

See the repository's `LICENSE` file.
