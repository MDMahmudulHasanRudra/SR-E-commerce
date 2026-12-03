using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Media;
using Commerce.Infrastructure.Options;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record MediaAssetView(Guid Id, string FileName, string Url, string ContentType, long SizeBytes,
    string? AltText, DateTime CreatedAtUtc);

public sealed class MediaService
{
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".gif"] = "image/gif",
        [".avif"] = "image/avif"
    };

    private readonly CommerceDbContext _db;
    private readonly MediaOptions _options;

    public MediaService(CommerceDbContext db, MediaOptions options)
    {
        _db = db;
        _options = options;
    }

    public async Task<IReadOnlyList<MediaAssetView>> ListAsync(CancellationToken ct = default) =>
        (await _db.MediaAssets.AsNoTracking()
            .OrderByDescending(m => m.CreatedAtUtc).Take(200).ToListAsync(ct))
        .Select(ToView).ToList();

    public async Task<MediaAssetView> SaveAsync(Stream content, string originalName, string? contentType,
        long length, string? altText, CancellationToken ct = default)
    {
        if (length <= 0)
            throw new DomainException(DomainErrors.Validation, "The selected file is empty.");
        if (length > _options.MaxBytes)
            throw new DomainException(DomainErrors.Validation,
                $"Images must be smaller than {_options.MaxBytes / (1024 * 1024)} MB.");

        var extension = Path.GetExtension(originalName);
        if (string.IsNullOrWhiteSpace(extension) || !Allowed.TryGetValue(extension, out var expectedType))
            throw new DomainException(DomainErrors.Validation,
                "Use a PNG, JPEG, WebP, GIF or AVIF image.");

        if (!string.IsNullOrWhiteSpace(contentType) &&
            !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            throw new DomainException(DomainErrors.Validation, "Only image uploads are accepted.");

        Directory.CreateDirectory(_options.RootPath);
        var storedName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var path = Path.Combine(_options.RootPath, storedName);
        await using (var target = File.Create(path))
            await content.CopyToAsync(target, ct);

        var asset = new MediaAsset
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            FileName = Path.GetFileName(originalName),
            Url = $"{_options.RequestPath.TrimEnd('/')}/{storedName}",
            ContentType = expectedType,
            SizeBytes = length,
            AltText = string.IsNullOrWhiteSpace(altText) ? null : altText.Trim()
        };
        _db.MediaAssets.Add(asset);
        await _db.SaveChangesAsync(ct);
        return ToView(asset);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var asset = await _db.MediaAssets.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Media asset not found.");
        var name = Path.GetFileName(asset.Url);
        var path = Path.Combine(_options.RootPath, name);
        _db.MediaAssets.Remove(asset);
        await _db.SaveChangesAsync(ct);
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A locked file is harmless; the database row is already gone.
        }
    }

    private static MediaAssetView ToView(MediaAsset m) =>
        new(m.Id, m.FileName, m.Url, m.ContentType, m.SizeBytes, m.AltText, m.CreatedAtUtc);
}
