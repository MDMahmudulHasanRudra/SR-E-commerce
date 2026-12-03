using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Ledger;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record ReconciliationLineInput(Guid VariantId, int PhysicalCount,
    string? Reason, Guid? ResponsibleUserId);

public sealed record ReconciliationInput(DateTime DateUtc, Guid WarehouseId,
    string? Notes, IReadOnlyList<ReconciliationLineInput> Lines);

public sealed record ReconciliationLineView(Guid Id, Guid VariantId, string Sku, string ProductName,
    int OpeningQty, int ReceivedQty, int SoldQty, int ReturnedQty, int AdjustedQty, int TransferredQty,
    int ExpectedClosing, int PhysicalCount, int Difference, string? Reason, Guid? ResponsibleUserId);

public sealed record ReconciliationView(Guid Id, DateTime DateUtc, Guid WarehouseId, string WarehouseName,
    ReconciliationStatus Status, string? Notes, int TotalExpected, int TotalPhysical, int TotalDifference,
    Guid? ApprovalRequestId, DateTime? SubmittedAtUtc, DateTime? ApprovedAtUtc,
    IReadOnlyList<ReconciliationLineView> Lines);

/// <summary>Computed count sheet for one warehouse-day before anything is saved.</summary>
public sealed record ComputedReconciliationLine(Guid VariantId, string Sku, string ProductName,
    int OpeningQty, int ReceivedQty, int SoldQty, int ReturnedQty, int AdjustedQty,
    int TransferredQty, int ExpectedClosing);

/// <summary>
/// Daily stock reconciliation (spec §12): opening stock, today's receipts, sales,
/// returns, damage/adjustments and transfers produce the expected closing count;
/// a human enters the physical count and any discrepancy reason. Clean counts
/// approve themselves; discrepancies raise an ApprovalRequest for a Manager.
/// </summary>
public sealed class ReconciliationService
{
    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly AuditService _audit;

    public ReconciliationService(CommerceDbContext db, ITenantContext tenant, AuditService audit)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
    }

    // ---- Movement math ----
    // Reservation/Release move the *reserved* bucket only — never on-hand — so they
    // are excluded from every figure below.

    private static bool AffectsOnHand(StockMovementType type) =>
        type is StockMovementType.Adjustment or StockMovementType.TransferIn
            or StockMovementType.TransferOut or StockMovementType.PurchaseReceipt
            or StockMovementType.Sale or StockMovementType.Return;

    public async Task<IReadOnlyList<ComputedReconciliationLine>> ComputeAsync(DateTime date,
        Guid warehouseId, CancellationToken ct = default)
    {
        var dayStart = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
        var dayEnd = dayStart.AddDays(1);

        var movements = await _db.StockMovements.AsNoTracking()
            .Where(m => m.WarehouseId == warehouseId && m.CreatedAtUtc < dayEnd)
            .Select(m => new { m.VariantId, m.Type, m.Quantity, m.CreatedAtUtc })
            .ToListAsync(ct);

        var stocks = await _db.StockItems.AsNoTracking()
            .Where(s => s.WarehouseId == warehouseId)
            .ToDictionaryAsync(s => s.VariantId, ct);

        var variantIds = movements.Select(m => m.VariantId)
            .Concat(stocks.Values.Where(s => s.QuantityOnHand != 0).Select(s => s.VariantId))
            .Distinct().ToList();
        if (variantIds.Count == 0) return [];

        var variants = await (
            from v in _db.ProductVariants.AsNoTracking()
            join p in _db.Products.AsNoTracking() on v.ProductId equals p.Id
            where variantIds.Contains(v.Id)
            select new { v.Id, v.Sku, ProductName = p.Name }).ToDictionaryAsync(v => v.Id, ct);

        var result = new List<ComputedReconciliationLine>();
        foreach (var variantId in variantIds)
        {
            var before = movements.Where(m => m.VariantId == variantId && m.CreatedAtUtc < dayStart
                && AffectsOnHand(m.Type)).Sum(m => m.Quantity);
            var today = movements.Where(m => m.VariantId == variantId && m.CreatedAtUtc >= dayStart
                && AffectsOnHand(m.Type)).ToList();

            // A variant with no movement history at all carries pre-existing/manual stock.
            var opening = !movements.Any(m => m.VariantId == variantId)
                ? stocks.GetValueOrDefault(variantId)?.QuantityOnHand ?? 0
                : before;

            var received = today.Where(m => m.Type == StockMovementType.PurchaseReceipt).Sum(m => m.Quantity);
            var sold = -today.Where(m => m.Type == StockMovementType.Sale).Sum(m => m.Quantity);
            var returned = today.Where(m => m.Type == StockMovementType.Return).Sum(m => m.Quantity);
            var adjusted = today.Where(m => m.Type == StockMovementType.Adjustment).Sum(m => m.Quantity);
            var transferred = today.Where(m => m.Type is StockMovementType.TransferIn
                or StockMovementType.TransferOut).Sum(m => m.Quantity);

            var expected = opening + received - sold + returned + adjusted + transferred;
            variants.TryGetValue(variantId, out var variant);
            result.Add(new ComputedReconciliationLine(variantId, variant?.Sku ?? "",
                variant?.ProductName ?? "Unknown product", opening, received, sold, returned,
                adjusted, transferred, expected));
        }

        return result.OrderByDescending(l => l.ExpectedClosing != 0 || l.OpeningQty != 0)
            .ThenBy(l => l.Sku).ToList();
    }

    // ---- CRUD ----

    public async Task<ReconciliationView> CreateAsync(ReconciliationInput input, CancellationToken ct = default)
    {
        if (input.Lines is null || input.Lines.Count == 0)
            throw new DomainException(DomainErrors.Validation, "Add at least one count line.");
        var dayStart = DateTime.SpecifyKind(input.DateUtc.Date, DateTimeKind.Utc);
        if (dayStart > DateTime.UtcNow.Date.AddDays(1))
            throw new DomainException(DomainErrors.Validation, "Cannot reconcile a future day.");

        var warehouse = await _db.Warehouses.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == input.WarehouseId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Warehouse not found.");

        if (await _db.StockReconciliations.AnyAsync(r =>
                r.WarehouseId == input.WarehouseId && r.DateUtc == dayStart, ct))
            throw new DomainException(DomainErrors.Conflict,
                "A reconciliation for this warehouse and day already exists.");

        var computed = (await ComputeAsync(dayStart, input.WarehouseId, ct))
            .ToDictionary(c => c.VariantId);

        var recon = new StockReconciliation
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            DateUtc = dayStart,
            WarehouseId = input.WarehouseId,
            Notes = input.Notes?.Trim(),
            CreatedByUserId = _tenant.UserId,
            Status = ReconciliationStatus.Draft
        };

        foreach (var line in input.Lines)
        {
            if (!computed.TryGetValue(line.VariantId, out var c))
                throw new DomainException(DomainErrors.NotFound,
                    "Variant has no stock history in this warehouse.");
            var difference = line.PhysicalCount - c.ExpectedClosing;
            _db.StockReconciliationLines.Add(new StockReconciliationLine
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId,
                ReconciliationId = recon.Id,
                VariantId = c.VariantId,
                Sku = c.Sku,
                ProductName = c.ProductName,
                OpeningQty = c.OpeningQty,
                ReceivedQty = c.ReceivedQty,
                SoldQty = c.SoldQty,
                ReturnedQty = c.ReturnedQty,
                AdjustedQty = c.AdjustedQty,
                TransferredQty = c.TransferredQty,
                ExpectedClosing = c.ExpectedClosing,
                PhysicalCount = line.PhysicalCount,
                Difference = difference,
                Reason = line.Reason?.Trim(),
                ResponsibleUserId = line.ResponsibleUserId ?? _tenant.UserId
            });
            recon.TotalExpected += c.ExpectedClosing;
            recon.TotalPhysical += line.PhysicalCount;
            recon.TotalDifference += difference;
        }

        if (recon.TotalDifference == 0)
        {
            recon.Status = ReconciliationStatus.Approved;
            recon.ApprovedAtUtc = DateTime.UtcNow;
            recon.ApprovedByUserId = _tenant.UserId;
        }
        else
        {
            recon.Status = ReconciliationStatus.Submitted;
            recon.SubmittedAtUtc = DateTime.UtcNow;
            var approval = new ApprovalRequest
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId,
                Type = "stock.reconciliation",
                TargetId = recon.Id.ToString(),
                Summary = $"Stock count {dayStart:yyyy-MM-dd} · {warehouse.Name}: " +
                    $"{recon.TotalDifference:+0;-0;0} unit difference",
                Status = ApprovalStatus.Pending,
                RequestedByUserId = _tenant.UserId
            };
            _db.ApprovalRequests.Add(approval);
            recon.ApprovalRequestId = approval.Id;
        }

        _db.StockReconciliations.Add(recon);
        _audit.Record(recon.Status == ReconciliationStatus.Approved
                ? "reconciliation.auto_approved" : "reconciliation.submitted",
            "StockReconciliation", recon.Id.ToString(), $"{dayStart:yyyy-MM-dd} {warehouse.Name}");
        await _db.SaveChangesAsync(ct);
        return await GetAsync(recon.Id, ct);
    }

    public async Task<ReconciliationView> GetAsync(Guid id, CancellationToken ct = default)
    {
        var recon = await _db.StockReconciliations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Reconciliation not found.");
        return await ToViewAsync(recon, ct);
    }

    public async Task<IReadOnlyList<ReconciliationView>> ListAsync(Guid? warehouseId,
        DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var query = _db.StockReconciliations.AsNoTracking().AsQueryable();
        if (warehouseId is not null) query = query.Where(r => r.WarehouseId == warehouseId);
        if (from is not null) query = query.Where(r => r.DateUtc >= from.Value.Date);
        if (to is not null) query = query.Where(r => r.DateUtc <= to.Value.Date);

        var recons = await query.OrderByDescending(r => r.DateUtc).Take(100).ToListAsync(ct);
        var result = new List<ReconciliationView>();
        foreach (var recon in recons) result.Add(await ToViewAsync(recon, ct));
        return result;
    }

    /// <summary>Manager decision on a disputed count. A clean count never reaches here.</summary>
    public async Task<ReconciliationView> DecideAsync(Guid id, ApprovalStatus status,
        string? note, CancellationToken ct = default)
    {
        if (status == ApprovalStatus.Pending)
            throw new DomainException(DomainErrors.Validation, "Choose approve or reject.");
        var recon = await _db.StockReconciliations.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Reconciliation not found.");
        if (recon.Status != ReconciliationStatus.Submitted)
            throw new DomainException(DomainErrors.InvalidState,
                "Only a submitted reconciliation with a discrepancy can be decided.");

        recon.Status = status == ApprovalStatus.Approved
            ? ReconciliationStatus.Approved : ReconciliationStatus.Rejected;
        recon.ApprovedAtUtc = DateTime.UtcNow;
        recon.ApprovedByUserId = _tenant.UserId;

        if (recon.ApprovalRequestId is not null)
        {
            var approval = await _db.ApprovalRequests.FirstOrDefaultAsync(
                a => a.Id == recon.ApprovalRequestId, ct);
            if (approval is not null)
            {
                approval.Status = status;
                approval.DecidedByUserId = _tenant.UserId;
                approval.DecidedAtUtc = DateTime.UtcNow;
                approval.DecisionNote = note?.Trim();
            }
        }

        _audit.Record("reconciliation.decided", "StockReconciliation", recon.Id.ToString(),
            $"{recon.Status} {note}");
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task<ReconciliationView> ToViewAsync(StockReconciliation recon, CancellationToken ct)
    {
        var warehouseName = await _db.Warehouses.AsNoTracking()
            .Where(w => w.Id == recon.WarehouseId).Select(w => w.Name)
            .FirstOrDefaultAsync(ct) ?? "Unknown";
        var lines = await _db.StockReconciliationLines.AsNoTracking()
            .Where(l => l.ReconciliationId == recon.Id)
            .OrderBy(l => l.Sku).ToListAsync(ct);
        return new ReconciliationView(recon.Id, recon.DateUtc, recon.WarehouseId, warehouseName,
            recon.Status, recon.Notes, recon.TotalExpected, recon.TotalPhysical, recon.TotalDifference,
            recon.ApprovalRequestId, recon.SubmittedAtUtc, recon.ApprovedAtUtc,
            lines.Select(l => new ReconciliationLineView(l.Id, l.VariantId, l.Sku, l.ProductName,
                l.OpeningQty, l.ReceivedQty, l.SoldQty, l.ReturnedQty, l.AdjustedQty, l.TransferredQty,
                l.ExpectedClosing, l.PhysicalCount, l.Difference, l.Reason, l.ResponsibleUserId)).ToList());
    }
}
