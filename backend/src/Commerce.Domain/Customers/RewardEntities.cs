using Commerce.Domain.Common;

namespace Commerce.Domain.Customers;

/// <summary>Stored-value card redeemed against an order like any other tender.</summary>
public class GiftCard : WorkspaceEntity
{
    /// <summary>Human-readable code, unique per workspace (for example <c>GC-4F2A-9K1Z</c>).</summary>
    public string Code { get; set; } = string.Empty;
    public decimal InitialBalance { get; set; }
    public decimal Balance { get; set; }
    /// <summary>Optional lock: when set only this customer may redeem the card.</summary>
    public Guid? CustomerId { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public GiftCardStatus Status { get; set; } = GiftCardStatus.Active;
    public string? Note { get; set; }
    public Guid? IssuedByUserId { get; set; }

    public bool IsRedeemableAt(DateTime utc) =>
        Status == GiftCardStatus.Active && Balance > 0 &&
        (ExpiresAtUtc is null || ExpiresAtUtc > utc);
}

/// <summary>Append-only movement against a gift card balance.</summary>
public class GiftCardTransaction : WorkspaceEntity
{
    public Guid GiftCardId { get; set; }
    /// <summary><c>issue</c>, <c>redeem</c> or <c>adjust</c>.</summary>
    public string Type { get; set; } = "issue";
    /// <summary>Signed amount: positive loads the card, negative spends it.</summary>
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public Guid? OrderId { get; set; }
    public string? Note { get; set; }
}

/// <summary>Append-only loyalty point movement for one customer.</summary>
public class LoyaltyTransaction : WorkspaceEntity
{
    public Guid CustomerId { get; set; }
    /// <summary>Signed: positive earns, negative redeems.</summary>
    public int Points { get; set; }
    public int BalanceAfter { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Guid? OrderId { get; set; }
}
