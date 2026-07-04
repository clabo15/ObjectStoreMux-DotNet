using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using ObjectMux.S3.Configuration;

namespace ObjectMux.S3.Clients;

/// <summary>
/// Creates configured AWS SDK S3 clients.
/// </summary>
internal static class S3ClientFactory
{
    public static IAmazonS3 Create(S3StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Region);

        ValidateCredentials(options);

        bool hasCustomEndpoint =
            !string.IsNullOrWhiteSpace(options.ServiceUrl);

        var config = new AmazonS3Config
        {
            ForcePathStyle =
                options.ForcePathStyle ?? hasCustomEndpoint
        };

        if (hasCustomEndpoint)
        {
            config.ServiceURL = options.ServiceUrl!.TrimEnd('/');

            // Used when signing requests sent to a custom endpoint.
            config.AuthenticationRegion = options.Region;
        }
        else
        {
            config.RegionEndpoint =
                RegionEndpoint.GetBySystemName(options.Region);
        }

        if (string.IsNullOrWhiteSpace(options.AccessKey))
        {
            // Uses environment variables, AWS profiles,
            // instance roles, workload identity, and so on.
            return new AmazonS3Client(config);
        }

        AWSCredentials credentials =
            string.IsNullOrWhiteSpace(options.SessionToken)
                ? new BasicAWSCredentials(
                    options.AccessKey,
                    options.SecretKey)
                : new SessionAWSCredentials(
                    options.AccessKey,
                    options.SecretKey,
                    options.SessionToken);

        return new AmazonS3Client(credentials, config);
    }

    private static void ValidateCredentials(
        S3StorageOptions options)
    {
        bool hasAccessKey =
            !string.IsNullOrWhiteSpace(options.AccessKey);

        bool hasSecretKey =
            !string.IsNullOrWhiteSpace(options.SecretKey);

        if (hasAccessKey != hasSecretKey)
        {
            throw new ArgumentException(
                "AccessKey and SecretKey must either both be provided " +
                "or both be omitted.",
                nameof(options));
        }

        if (!string.IsNullOrWhiteSpace(options.SessionToken) &&
            !hasAccessKey)
        {
            throw new ArgumentException(
                "A session token requires an access key and secret key.",
                nameof(options));
        }
    }
}