using Commerce.Domain.Common;

namespace Commerce.Domain.Ledger;

/// <summary>A recorded RMB→BDT (or other pair) conversion rate. Each transaction
/// keeps its own frozen rate; this table supplies defaults and history.</summary>
public class ExchangeRate : WorkspaceEntity
{
    public string FromCurrency { get; set; } = "RMB";
    public string ToCurrency { get; set; } = "BDT";
    public decimal Rate { get; set; }
    public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;
    public bool IsDefault { get; set; }
    public string? Note { get; set; }
}

/// <summary>Configurable income/expense/cash/bank/other account heads.</summary>
public class AccountHead : WorkspaceEntity
{
    public AccountHeadType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Generic, polymorphic approval queue shared by vouchers, reconciliation
/// discrepancies, returns and other pending actions.</summary>
public class ApprovalRequest : WorkspaceEntity
{
    public string Type { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public ApprovalStatus Status { get; set; } = ApprovalStatus.Pending;
    public Guid? RequestedByUserId { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string? DecisionNote { get; set; }
    public DateTime? DecidedAtUtc { get; set; }
}

/// <summary>Per-module permission row for a fixed role. The 5-role enum stays; this
/// matrix configures what each role may do per module (view/add/edit/approve/export/delete).</summary>
public class RolePermission : WorkspaceEntity
{
    public UserRole Role { get; set; }
    public string Module { get; set; } = string.Empty;
    public bool CanView { get; set; }
    public bool CanAdd { get; set; }
    public bool CanEdit { get; set; }
    public bool CanApprove { get; set; }
    public bool CanExport { get; set; }
    public bool CanDelete { get; set; }
}

/// <summary>A sea/air shipment tied to a purchase order, with its own stage tracking.</summary>
public class Shipment : WorkspaceEntity
{
    public Guid PurchaseOrderId { get; set; }
    public ShipmentMode Mode { get; set; } = ShipmentMode.Sea;
    public ShipmentStatus Status { get; set; } = ShipmentStatus.Planned;
    public string Reference { get; set; } = string.Empty;
    public string? VesselOrFlight { get; set; }
    public DateTime? ShippedDateUtc { get; set; }
    public DateTime? ExpectedArrivalUtc { get; set; }
    public DateTime? ReceivedDateUtc { get; set; }
    public string? Remarks { get; set; }
}

/// <summary>A freight/customs/clearance/other cost line allocated to a shipment.</summary>
public class ShipmentCost : WorkspaceEntity
{
    public Guid ShipmentId { get; set; }
    public ShipmentCostCategory Category { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "BDT";
    public decimal FxRate { get; set; } = 1m;
    public decimal BdtAmount { get; set; }
    public string? Note { get; set; }
}

/// <summary>A quantity of a purchase-order line carried by one shipment. This is what
/// makes shipped / in-transit / received distinct per line (spec §4, §22).</summary>
public class ShipmentItem : WorkspaceEntity
{
    public Guid ShipmentId { get; set; }
    public Guid PurchaseOrderItemId { get; set; }
    public Guid VariantId { get; set; }
    public int QuantityShipped { get; set; }
    public string? Note { get; set; }
}

/// <summary>A received lot. Keeps its own frozen landed cost; profit uses this, never
/// a current price. Late costs revalue the unsold remainder only.</summary>
public class Batch : WorkspaceEntity
{
    public Guid VariantId { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid? GoodsReceiptId { get; set; }
    public Guid? ShipmentId { get; set; }
    public string LotNumber { get; set; } = string.Empty;

    public int QuantityReceived { get; set; }
    public int QuantitySold { get; set; }
    public int QuantityAdjusted { get; set; }
    public int QuantityRemaining => QuantityReceived - QuantitySold - QuantityAdjusted;

    public decimal RmbCostPerUnit { get; set; }
    public decimal FxRate { get; set; } = 1m;
    public decimal LandedCostPerUnit { get; set; }
    public decimal AllocatedFreightPerUnit { get; set; }
    public decimal AllocatedCustomsPerUnit { get; set; }
}

/// <summary>Configurable office expense category (rent, salary, electricity…).</summary>
public class ExpenseCategory : WorkspaceEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Opening / additional capital introduced or withdrawn by owner or partners (spec §15).</summary>
public class CapitalEntry : WorkspaceEntity
{
    public CapitalEntryType Type { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Which bucket the money landed in: cash or bank.</summary>
    public string Method { get; set; } = "bank";
    /// <summary>Owner or partner name.</summary>
    public string? Party { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string? Note { get; set; }
}

/// <summary>Movement of money between account heads (spec §10).</summary>
public class FundTransfer : WorkspaceEntity
{
    public Guid FromAccountHeadId { get; set; }
    public Guid ToAccountHeadId { get; set; }
    public decimal Amount { get; set; }
    public string CurrencyCode { get; set; } = "BDT";
    public decimal FxRate { get; set; } = 1m;
    public decimal BdtAmount { get; set; }
    public DateTime TransferredAtUtc { get; set; } = DateTime.UtcNow;
    public string? Reference { get; set; }
    public string? Note { get; set; }
}

/// <summary>One day-end stock count per warehouse (spec §12). A discrepancy (>0 units
/// or value over threshold) raises an ApprovalRequest; a clean count approves itself.</summary>
public class StockReconciliation : WorkspaceEntity
{
    /// <summary>The counted day at midnight UTC.</summary>
    public DateTime DateUtc { get; set; }
    public Guid WarehouseId { get; set; }
    public ReconciliationStatus Status { get; set; } = ReconciliationStatus.Draft;
    public Guid? CreatedByUserId { get; set; }
    public Guid? ApprovalRequestId { get; set; }
    public string? Notes { get; set; }
    public int TotalExpected { get; set; }
    public int TotalPhysical { get; set; }
    public int TotalDifference { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    public Guid? ApprovedByUserId { get; set; }
}

/// <summary>Per-variant count line. Opening/movements/expected come from stock
/// movements; only the physical count and reason are entered by a human.</summary>
public class StockReconciliationLine : WorkspaceEntity
{
    public Guid ReconciliationId { get; set; }
    public Guid VariantId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int OpeningQty { get; set; }
    public int ReceivedQty { get; set; }
    public int SoldQty { get; set; }
    public int ReturnedQty { get; set; }
    /// <summary>Signed: negative = damage/loss, positive = gain.</summary>
    public int AdjustedQty { get; set; }
    /// <summary>Signed net of TransferIn/TransferOut for the day.</summary>
    public int TransferredQty { get; set; }
    public int ExpectedClosing { get; set; }
    public int PhysicalCount { get; set; }
    /// <summary>Physical − expected. Negative = shortage.</summary>
    public int Difference { get; set; }
    public string? Reason { get; set; }
    public Guid? ResponsibleUserId { get; set; }
}