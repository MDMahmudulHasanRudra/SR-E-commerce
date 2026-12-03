namespace Commerce.Infrastructure.Options;

public sealed class MediaOptions
{
    /// <summary>Absolute directory where uploaded files are written.</summary>
    public string RootPath { get; set; } = string.Empty;
    /// <summary>Public request path the API serves files from.</summary>
    public string RequestPath { get; set; } = "/media";
    public long MaxBytes { get; set; } = 8 * 1024 * 1024;
}
