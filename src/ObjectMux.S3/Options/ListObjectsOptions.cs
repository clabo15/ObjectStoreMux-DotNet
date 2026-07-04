namespace ObjectMux.S3.Options;

/// <summary>
/// Options applied when listing objects.
/// </summary>
public sealed class ListObjectsOptions
{
    /// <summary>
    /// Limits results to keys beginning with this prefix.
    /// </summary>
    public string? Prefix { get; init; }

    /// <summary>
    /// Groups keys using a delimiter, typically "/".
    /// Leave null to list recursively.
    /// </summary>
    public string? Delimiter { get; init; }

    /// <summary>
    /// Maximum number of objects requested per provider page.
    /// </summary>
    public int? PageSize { get; init; }
}

