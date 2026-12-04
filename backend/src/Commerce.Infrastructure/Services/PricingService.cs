using Commerce.Domain;
using Commerce.Domain.Catalog;
using Commerce.Domain.Common;
using Commerce.Domain.Pricing;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record PriceQuote(
    Guid VariantId,
    decimal ListPrice,
    decimal UnitPrice,
    decimal OfferDiscount,
    string? OfferName,
    string CurrencyCode,
    string? PriceListName = null,
    /// <summary>Quantity break the price list name refers to (1 when no tier applies).</summary>
    int PriceListMinQuantity = 1);

public sealed record PriceListEntryInput(Guid? CustomerId, string? Tag, Guid VariantId, decimal Price,
    bool IsActive, string? Note, int? MinQuantity = null);
public sealed record PriceListView(Guid Id, Guid? CustomerId, string? CustomerName, string? Tag, Guid VariantId,
    string ProductName, string VariantName, string Sku, decimal ListPrice, decimal Price, bool IsActive,
    string? Note, int MinQuantity, DateTime CreatedAtUtc);

public sealed record CouponQuote(Guid Id, string Code, decimal DiscountAmount, DiscountType Type, decimal Value);

public sealed record OfferInput(
    string Name,
    DiscountType Type,
    decimal Value,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive,
    bool AppliesToAllProducts,
    Guid? ProductId,
    Guid? CategoryId,
    int MinQuantity);

public sealed record CouponInput(
    string Code,
    DiscountType Type,
    decimal Value,
    decimal MinOrderSubtotal,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive,
    int? MaxRedemptions);

public sealed record OfferView(
    Guid Id,
    string Name,
    DiscountType Type,
    decimal Value,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive,
    bool IsLive,
    bool AppliesToAllProducts,
    Guid? ProductId,
    string? ProductName,
    Guid? CategoryId,
    string? CategoryName,
    int MinQuantity);

public sealed record CouponView(
    Guid Id,
    string Code,
    DiscountType Type,
    decimal Value,
    decimal MinOrderSubtotal,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    bool IsActive,
    bool IsLive,
    int? MaxRedemptions,
    int RedemptionCount);

public sealed class PricingService
{
    private readonly CommerceDbContext _db;

    public PricingService(CommerceDbContext db) => _db = db;

    public Task<PriceQuote> GetEffectivePriceAsync(Guid variantId, int quantity = 1, DateTime? at = null,
        CancellationToken ct = default)
        => GetEffectivePriceAsync(variantId, quantity, at, null, ct);

    public async Task<PriceQuote> GetEffectivePriceAsync(Guid variantId, int quantity, DateTime? at,
        Guid? customerId, CancellationToken ct = default)
    {
        var now = at ?? DateTime.UtcNow;
        var variant = await _db.ProductVariants.FirstOrDefaultAsync(v => v.Id == variantId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Product variant not found.");
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == variant.ProductId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Product not found.");

        var listPrice = variant.Price;
        decimal? priceListPrice = null;
        string? priceListName = null;
        var priceListTier = 1;

        if (customerId is not null)
        {
            var customer = await _db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, ct);
            // Only tiers the ordered quantity actually reaches are eligible; the
            // deepest qualifying tier wins, then the cheapest price at that depth.
            var entries = await _db.PriceListEntries.AsNoTracking()
                .Where(e => e.VariantId == variantId && e.IsActive && e.MinQuantity <= quantity)
                .ToListAsync(ct);

            var exact = entries.Where(e => e.CustomerId == customerId)
                .OrderByDescending(e => e.MinQuantity).ThenBy(e => e.Price)
                .FirstOrDefault();
            if (exact is not null)
            {
                priceListPrice = exact.Price;
                priceListName = TierLabel("Customer price", exact.MinQuantity);
                priceListTier = exact.MinQuantity;
            }
            else
            {
                var tags = SplitTags(customer?.Tags);
                var tagged = entries
                    .Where(e => e.Tag is not null && tags.Contains(e.Tag, StringComparer.OrdinalIgnoreCase))
                    .OrderByDescending(e => e.MinQuantity).ThenBy(e => e.Price)
                    .FirstOrDefault();
                if (tagged is not null)
                {
                    priceListPrice = tagged.Price;
                    priceListName = TierLabel($"Tag: {tagged.Tag}", tagged.MinQuantity);
                    priceListTier = tagged.MinQuantity;
                }
            }
        }

        var basePrice = priceListPrice ?? listPrice;
        var offers = await _db.Offers
            .Where(o => o.IsActive && o.StartsAtUtc <= now && o.EndsAtUtc >= now && o.MinQuantity <= quantity)
            .ToListAsync(ct);

        Offer? best = null;
        decimal bestPrice = basePrice;
        foreach (var offer in offers)
        {
            var applies = offer.AppliesToAllProducts
                || offer.ProductId == product.Id
                || (offer.CategoryId is not null && offer.CategoryId == product.CategoryId);
            if (!applies) continue;

            var candidate = offer.Type == DiscountType.Percentage
                ? Money.Round(basePrice - Money.Percent(basePrice, offer.Value))
                : Money.Round(basePrice - offer.Value);
            if (candidate < 0) candidate = 0;
            if (candidate < bestPrice || (best is null && candidate <= bestPrice))
            {
                best = offer;
                bestPrice = candidate;
            }
        }

        return new PriceQuote(variant.Id, Money.Round(basePrice), bestPrice, Money.Round(basePrice - bestPrice),
            best?.Name, product.CurrencyCode, priceListName, priceListTier);
    }

    /// <summary>Labels a tiered price list entry, for example "Customer price · 10+".</summary>
    private static string TierLabel(string name, int minQuantity) =>
        minQuantity > 1 ? $"{name} · {minQuantity}+" : name;

    public async Task<PriceQuote> GetQuoteAsync(Guid variantId, int quantity = 1, CancellationToken ct = default)
        => await GetEffectivePriceAsync(variantId, quantity, null, ct);

    public async Task<CouponQuote?> ValidateCouponAsync(string? code, decimal subtotal, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var normalized = code.Trim().ToUpperInvariant();
        var now = DateTime.UtcNow;
        var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Code.ToUpper() == normalized, ct);
        if (coupon is null || !coupon.IsLiveAt(now))
            throw new DomainException(DomainErrors.Validation, "Coupon is not valid or has expired.");
        if (subtotal < coupon.MinOrderSubtotal)
            throw new DomainException(DomainErrors.Validation,
                $"Coupon requires a minimum subtotal of {coupon.MinOrderSubtotal:0.00}.");

        var discount = coupon.Type == DiscountType.Percentage
            ? Money.Percent(subtotal, coupon.Value)
            : coupon.Value;
        discount = Math.Min(discount, subtotal);
        return new CouponQuote(coupon.Id, coupon.Code, Money.Round(discount), coupon.Type, coupon.Value);
    }

    public async Task RedeemCouponAsync(Guid couponId, CancellationToken ct = default)
    {
        var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Id == couponId, ct);
        if (coupon is null) return;
        coupon.RedemptionCount++;
        if (coupon.MaxRedemptions is not null && coupon.RedemptionCount >= coupon.MaxRedemptions)
            coupon.IsActive = false;
    }

    public async Task<(IReadOnlyList<OfferView> Active, IReadOnlyList<OfferView> All, IReadOnlyList<CouponView> Coupons)> ListAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var offers = await _db.Offers.OrderByDescending(o => o.CreatedAtUtc).ToListAsync(ct);
        var productIds = offers.Where(o => o.ProductId != null).Select(o => o.ProductId!.Value).Distinct().ToList();
        var categoryIds = offers.Where(o => o.CategoryId != null).Select(o => o.CategoryId!.Value).Distinct().ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var categories = await _db.Categories.Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var views = offers.Select(o => new OfferView(o.Id, o.Name, o.Type, o.Value, o.StartsAtUtc,
            o.EndsAtUtc, o.IsActive, o.IsLiveAt(now), o.AppliesToAllProducts, o.ProductId,
            o.ProductId is not null ? products.GetValueOrDefault(o.ProductId.Value) : o.AppliesToAllProducts ? "All products" : null,
            o.CategoryId, o.CategoryId is not null ? categories.GetValueOrDefault(o.CategoryId.Value) : null, o.MinQuantity)).ToList();

        var coupons = await _db.Coupons.OrderByDescending(c => c.CreatedAtUtc).ToListAsync(ct);
        return (views.Where(v => v.IsLive).ToList(), views, coupons.Select(ToCouponView).ToList());
    }

    public async Task<OfferView> CreateOfferAsync(OfferInput input, CancellationToken ct = default)
    {
        ValidateOffer(input);
        var offer = new Offer
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Name = input.Name.Trim(),
            Type = input.Type,
            Value = input.Value,
            StartsAtUtc = input.StartsAtUtc,
            EndsAtUtc = input.EndsAtUtc,
            IsActive = input.IsActive,
            AppliesToAllProducts = input.AppliesToAllProducts,
            ProductId = input.AppliesToAllProducts ? null : input.ProductId,
            CategoryId = input.AppliesToAllProducts ? null : input.CategoryId,
            MinQuantity = input.MinQuantity
        };
        _db.Offers.Add(offer);
        await _db.SaveChangesAsync(ct);
        return await BuildOfferViewAsync(offer, ct);
    }

    public async Task<OfferView> UpdateOfferAsync(Guid id, OfferInput input, CancellationToken ct = default)
    {
        ValidateOffer(input);
        var offer = await _db.Offers.FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Offer not found.");
        offer.Name = input.Name.Trim();
        offer.Type = input.Type;
        offer.Value = input.Value;
        offer.StartsAtUtc = input.StartsAtUtc;
        offer.EndsAtUtc = input.EndsAtUtc;
        offer.IsActive = input.IsActive;
        offer.AppliesToAllProducts = input.AppliesToAllProducts;
        offer.ProductId = input.AppliesToAllProducts ? null : input.ProductId;
        offer.CategoryId = input.AppliesToAllProducts ? null : input.CategoryId;
        offer.MinQuantity = input.MinQuantity;
        await _db.SaveChangesAsync(ct);
        return await BuildOfferViewAsync(offer, ct);
    }

    public async Task DeleteOfferAsync(Guid id, CancellationToken ct = default)
    {
        var offer = await _db.Offers.FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Offer not found.");
        _db.Offers.Remove(offer);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<CouponView> CreateCouponAsync(CouponInput input, CancellationToken ct = default)
    {
        var code = ValidateCouponInput(input);
        if (await _db.Coupons.AnyAsync(c => c.Code.ToUpper() == code, ct))
            throw new DomainException(DomainErrors.Conflict, "A coupon with this code already exists.");

        var coupon = new Coupon
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Code = code,
            Type = input.Type,
            Value = input.Value,
            MinOrderSubtotal = input.MinOrderSubtotal,
            StartsAtUtc = input.StartsAtUtc,
            EndsAtUtc = input.EndsAtUtc,
            IsActive = input.IsActive,
            MaxRedemptions = input.MaxRedemptions
        };
        _db.Coupons.Add(coupon);
        await _db.SaveChangesAsync(ct);
        return ToCouponView(coupon);
    }

    public async Task<CouponView> UpdateCouponAsync(Guid id, CouponInput input, CancellationToken ct = default)
    {
        var code = ValidateCouponInput(input);
        var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Coupon not found.");
        if (await _db.Coupons.AnyAsync(c => c.Id != id && c.Code.ToUpper() == code, ct))
            throw new DomainException(DomainErrors.Conflict, "A coupon with this code already exists.");

        coupon.Code = code;
        coupon.Type = input.Type;
        coupon.Value = input.Value;
        coupon.MinOrderSubtotal = input.MinOrderSubtotal;
        coupon.StartsAtUtc = input.StartsAtUtc;
        coupon.EndsAtUtc = input.EndsAtUtc;
        coupon.IsActive = input.IsActive;
        coupon.MaxRedemptions = input.MaxRedemptions;
        await _db.SaveChangesAsync(ct);
        return ToCouponView(coupon);
    }

    public async Task DeleteCouponAsync(Guid id, CancellationToken ct = default)
    {
        var coupon = await _db.Coupons.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Coupon not found.");
        _db.Coupons.Remove(coupon);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<PriceListView>> ListPriceListAsync(Guid? customerId,
        CancellationToken ct = default)
    {
        var query = _db.PriceListEntries.AsNoTracking().AsQueryable();
        if (customerId is not null)
        {
            var customer = await _db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, ct)
                ?? throw new DomainException(DomainErrors.NotFound, "Customer not found.");
            var tags = SplitTags(customer.Tags);
            query = query.Where(e => e.CustomerId == customerId || (e.Tag != null && tags.Contains(e.Tag)));
        }

        // Group tiers of the same variant together, deepest break first.
        var entries = await query.OrderBy(e => e.VariantId).ThenByDescending(e => e.MinQuantity).Take(500)
            .ToListAsync(ct);
        return await BuildPriceListViewsAsync(entries, ct);
    }

    public async Task<PriceListView> CreatePriceListEntryAsync(PriceListEntryInput input,
        CancellationToken ct = default)
    {
        var (customerId, tag) = ValidatePriceListInput(input);
        var variant = await _db.ProductVariants.AsNoTracking().FirstOrDefaultAsync(v => v.Id == input.VariantId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Product variant not found.");
        var minQuantity = NormalizeMinQuantity(input.MinQuantity);
        await EnsurePriceListAvailableAsync(input.VariantId, customerId, tag, minQuantity, null, ct);

        var entry = new PriceListEntry
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            CustomerId = customerId,
            Tag = tag,
            VariantId = variant.Id,
            Price = Money.Round(input.Price),
            MinQuantity = minQuantity,
            IsActive = input.IsActive,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim()
        };
        _db.PriceListEntries.Add(entry);
        await _db.SaveChangesAsync(ct);
        return (await BuildPriceListViewsAsync([entry], ct))[0];
    }

    public async Task<PriceListView> UpdatePriceListEntryAsync(Guid id, PriceListEntryInput input,
        CancellationToken ct = default)
    {
        var (customerId, tag) = ValidatePriceListInput(input);
        var entry = await _db.PriceListEntries.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Price list entry not found.");
        var minQuantity = NormalizeMinQuantity(input.MinQuantity);
        await EnsurePriceListAvailableAsync(input.VariantId, customerId, tag, minQuantity, id, ct);

        entry.CustomerId = customerId;
        entry.Tag = tag;
        entry.VariantId = input.VariantId;
        entry.Price = Money.Round(input.Price);
        entry.MinQuantity = minQuantity;
        entry.IsActive = input.IsActive;
        entry.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        await _db.SaveChangesAsync(ct);
        return (await BuildPriceListViewsAsync([entry], ct))[0];
    }

    public async Task DeletePriceListEntryAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await _db.PriceListEntries.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Price list entry not found.");
        _db.PriceListEntries.Remove(entry);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyList<PriceListView>> BuildPriceListViewsAsync(List<PriceListEntry> entries,
        CancellationToken ct)
    {
        var variantIds = entries.Select(e => e.VariantId).Distinct().ToList();
        var variants = await _db.ProductVariants.AsNoTracking().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, ct);
        var productIds = variants.Values.Select(v => v.ProductId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var customerIds = entries.Where(e => e.CustomerId != null).Select(e => e.CustomerId!.Value)
            .Distinct().ToList();
        var customers = await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToListAsync(ct);

        return entries.Select(e =>
        {
            var variant = variants.GetValueOrDefault(e.VariantId);
            var customer = e.CustomerId is null
                ? null
                : customers.FirstOrDefault(c => c.Id == e.CustomerId.Value);
            return new PriceListView(e.Id, e.CustomerId, customer?.DisplayName, e.Tag, e.VariantId,
                variant is null ? "" : products.GetValueOrDefault(variant.ProductId, ""),
                variant?.Name ?? "", variant?.Sku ?? "", variant?.Price ?? 0m, e.Price, e.IsActive, e.Note,
                e.MinQuantity, e.CreatedAtUtc);
        }).ToList();
    }

    private (Guid? CustomerId, string? Tag) ValidatePriceListInput(PriceListEntryInput input)
    {
        var tag = string.IsNullOrWhiteSpace(input.Tag) ? null : input.Tag.Trim();
        if (input.CustomerId is null && tag is null)
            throw new DomainException(DomainErrors.Validation, "Choose a customer or a tag for this price.");
        if (input.CustomerId is not null && tag is not null)
            throw new DomainException(DomainErrors.Validation,
                "A price list entry targets either one customer or one tag, not both.");
        if (input.Price < 0)
            throw new DomainException(DomainErrors.Validation, "Price cannot be negative.");
        return (input.CustomerId, tag);
    }

    private static int NormalizeMinQuantity(int? minQuantity)
    {
        var value = minQuantity ?? 1;
        if (value < 1)
            throw new DomainException(DomainErrors.Validation, "Minimum quantity must be at least 1.");
        return value;
    }

    private async Task EnsurePriceListAvailableAsync(Guid variantId, Guid? customerId, string? tag,
        int minQuantity, Guid? excludeId, CancellationToken ct)
    {
        var duplicate = await _db.PriceListEntries.AnyAsync(e =>
            e.Id != excludeId && e.VariantId == variantId && e.MinQuantity == minQuantity &&
            (customerId != null ? e.CustomerId == customerId : e.Tag != null && e.Tag.ToLower() == tag!.ToLower()),
            ct);
        if (duplicate)
            throw new DomainException(DomainErrors.Conflict,
                "This variant already has a price at that quantity break for this customer or tag.");
    }

    private static List<string> SplitTags(string? tags) =>
        string.IsNullOrWhiteSpace(tags)
            ? []
            : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private async Task<OfferView> BuildOfferViewAsync(Offer o, CancellationToken ct)
    {
        var productName = o.ProductId is null ? null : (await _db.Products.FirstOrDefaultAsync(p => p.Id == o.ProductId, ct))?.Name;
        var categoryName = o.CategoryId is null ? null : (await _db.Categories.FirstOrDefaultAsync(c => c.Id == o.CategoryId, ct))?.Name;
        return new OfferView(o.Id, o.Name, o.Type, o.Value, o.StartsAtUtc, o.EndsAtUtc, o.IsActive,
            o.IsLiveAt(DateTime.UtcNow), o.AppliesToAllProducts, o.ProductId,
            o.AppliesToAllProducts ? "All products" : productName, o.CategoryId, categoryName, o.MinQuantity);
    }

    private static CouponView ToCouponView(Coupon c) => new(c.Id, c.Code, c.Type, c.Value,
        c.MinOrderSubtotal, c.StartsAtUtc, c.EndsAtUtc, c.IsActive, c.IsLiveAt(DateTime.UtcNow),
        c.MaxRedemptions, c.RedemptionCount);

    private static void ValidateOffer(OfferInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new DomainException(DomainErrors.Validation, "Offer name is required.");
        if (input.EndsAtUtc <= input.StartsAtUtc)
            throw new DomainException(DomainErrors.Validation, "Offer end must be after its start.");
        if (input.Value <= 0)
            throw new DomainException(DomainErrors.Validation, "Offer value must be greater than zero.");
        if (input.Type == DiscountType.Percentage && input.Value > 100)
            throw new DomainException(DomainErrors.Validation, "Percentage discount cannot exceed 100%.");
    }

    private static string ValidateCouponInput(CouponInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Code))
            throw new DomainException(DomainErrors.Validation, "Coupon code is required.");
        if (input.EndsAtUtc <= input.StartsAtUtc)
            throw new DomainException(DomainErrors.Validation, "Coupon end must be after its start.");
        if (input.Value <= 0)
            throw new DomainException(DomainErrors.Validation, "Coupon value must be greater than zero.");
        if (input.Type == DiscountType.Percentage && input.Value > 100)
            throw new DomainException(DomainErrors.Validation, "Percentage discount cannot exceed 100%.");
        return input.Code.Trim().ToUpperInvariant();
    }
}
