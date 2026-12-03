using Commerce.Domain.Common;

namespace Commerce.Domain.Sales;

public enum MemoStatus
{
    Draft,
    Confirmed,
    Cancelled
}

/// <summary>A sales memo (spec §16): a priced quote for a customer with its own
/// unique number. Confirming lets it generate a real order + sales invoice;
/// a draft or cancelled memo never moves stock or money.</summary>
public class SalesMemo : WorkspaceEntity
{
    public string MemoNumber { get; set; } = string.Empty;
    public Guid? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? CustomerEmail { get; set; }
    public DateTime DateUtc { get; set; } = DateTime.UtcNow;
    public MemoStatus Status { get; set; } = MemoStatus.Draft;
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal Total { get; set; }
    public string? Notes { get; set; }
    public DateTime? ConfirmedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public Guid? GeneratedOrderId { get; set; }
    public Guid? InvoiceId { get; set; }
}

public class SalesMemoItem : WorkspaceEntity
{
    public Guid MemoId { get; set; }
    public Guid? VariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Sku { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal LineTotal { get; set; }
}
