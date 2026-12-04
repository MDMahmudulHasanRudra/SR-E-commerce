using Commerce.Domain.Common;

namespace Commerce.Domain.Pricing;

public class Offer : WorkspaceEntity
{
    public string Name { get; set; } = string.Empty;
    public DiscountType Type { get; set; }
    public decimal Value { get; set; }
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public bool AppliesToAllProducts { get; set; }
    public Guid? ProductId { get; set; }
    public Guid? CategoryId { get; set; }
    public int MinQuantity { get; set; }

    public bool IsLiveAt(DateTime utc) => IsActive && StartsAtUtc <= utc && EndsAtUtc >= utc;
}

public class Coupon : WorkspaceEntity
{
    public string Code { get; set; } = string.Empty;
    public DiscountType Type { get; set; }
    public decimal Value { get; set; }
    public decimal MinOrderSubtotal { get; set; }
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public int? MaxRedemptions { get; set; }
    public int RedemptionCount { get; set; }

    public bool IsLiveAt(DateTime utc) =>
        IsActive && StartsAtUtc <= utc && EndsAtUtc >= utc &&
        (MaxRedemptions is null || RedemptionCount < MaxRedemptions);
}

public class PriceChange : WorkspaceEntity
{
    public Guid VariantId { get; set; }
    public decimal OldPrice { get; set; }
    public decimal NewPrice { get; set; }
    public string? Reason { get; set; }
    public Guid? ChangedByUserId { get; set; }
}

/// <summary>
/// A negotiated price for one variant. Exactly one of <see cref="CustomerId"/> or
/// <see cref="Tag"/> is set: a customer-specific price wins over a tag price.
/// <see cref="MinQuantity"/> makes the row a volume tier — the highest tier at or
/// below the ordered quantity supplies the base price.
/// </summary>
public class PriceListEntry : WorkspaceEntity
{
    public Guid? CustomerId { get; set; }
    public string? Tag { get; set; }
    public Guid VariantId { get; set; }
    public decimal Price { get; set; }
    /// <summary>Minimum quantity this price applies from. 1 means "any quantity".</summary>
    public int MinQuantity { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public string? Note { get; set; }
}
