using Commerce.Domain.Common;

namespace Commerce.Domain.Media;

/// <summary>Metadata for a file stored by the API and served from <c>/media</c>.</summary>
public class MediaAsset : WorkspaceEntity
{
    public string FileName { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string? AltText { get; set; }
}
