using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Inventory;
using Commerce.Domain.Ledger;
using Commerce.Domain.Purchasing;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record ShipmentInput(Guid PurchaseOrderId, ShipmentMode Mode, string Reference,
    string? VesselOrFlight, DateTime? ShippedDateUtc, DateTime? ExpectedArrivalUtc, string? Remarks);
public sealed record ShipmentView(Guid Id, Guid PurchaseOrderId, string PoNumber, ShipmentMode Mode,
    ShipmentStatus Status, string Reference, string? VesselOrFlight, DateTime? ShippedDateUtc,
    DateTime? ExpectedArrivalUtc, DateTime? ReceivedDateUtc, string? Remarks, decimal TotalCostBdt,
    IReadOnlyList<ShipmentCostView> Costs, IReadOnlyList<ShipmentItemView> Items);

public sealed record ShipmentItemView(Guid Id, Guid PurchaseOrderItemId, Guid VariantId, string Sku,
    string ProductName, int QuantityShipped);

public sealed record ShipmentLineInput(Guid PurchaseOrderItemId, int Quantity, string? Note);

/// <summary>One purchase-order line across the whole import pipeline. The four
/// quantities stay distinct per spec §4/§22: ordered, shipped, in-transit, received.</summary>
public sealed record ImportPipelineLine(Guid PurchaseOrderId, string PoNumber, string SupplierName,
    Guid PurchaseOrderItemId, Guid VariantId, string Sku, string ProductName,
    int QuantityOrdered, int QuantityShipped, int QuantityInTransit, int QuantityReceived,
    DateTime? ExpectedArrivalUtc, string ShipmentStatus);

public sealed record ShipmentCostInput(ShipmentCostCategory Category, decimal Amount, string Currency,
    decimal? FxRate, string? Note);
public sealed record ShipmentCostView(Guid Id, ShipmentCostCategory Category, decimal Amount, string Currency,
    decimal FxRate, decimal BdtAmount, string? Note);

public sealed record BatchView(Guid Id, Guid VariantId, string Sku, string ProductName, Guid WarehouseId,
    string LotNumber, Guid? ShipmentId, int QuantityReceived, int QuantitySold, int QuantityAdjusted,
    int QuantityRemaining, decimal RmbCostPerUnit, decimal FxRate, decimal LandedCostPerUnit,
    decimal AllocatedFreightPerUnit, decimal AllocatedCustomsPerUnit);

public sealed record LandedCostInput(Guid VariantId, Guid WarehouseId, int Quantity, decimal RmbCostPerUnit,
    decimal FxRate, string LotNumber, Guid? ShipmentId, Guid? GoodsReceiptId);

public sealed record LandedCostResult(Guid BatchId, string LotNumber, decimal RmbCostPerUnit, decimal FxRate,
    decimal LandedCostPerUnit, decimal AllocatedFreightPerUnit, decimal AllocatedCustomsPerUnit);

/// <summary>
/// Owns shipments, their costs, and the batch/lot ledger. Landed cost is computed at
/// goods-receipt and frozen onto the batch; a later shipment cost revalues only the
/// unsold remainder (sold units are never recomputed).
/// </summary>
public sealed class LandedCostService
{
    private readonly CommerceDbContext _db;
    private readonly AuditService _audit;

    public LandedCostService(CommerceDbContext db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    // ---- Shipments ----

    public async Task<IReadOnlyList<ShipmentView>> ListShipmentsAsync(Guid? purchaseOrderId, CancellationToken ct = default)
    {
        var query = _db.Shipments.AsNoTracking().AsQueryable();
        if (purchaseOrderId is not null) query = query.Where(s => s.PurchaseOrderId == purchaseOrderId);
        var rows = await query.OrderByDescending(s => s.CreatedAtUtc).ToListAsync(ct);
        var result = new List<ShipmentView>(rows.Count);
        foreach (var s in rows)
            result.Add(await ToViewAsync(s, ct));
        return result;
    }

    public async Task<ShipmentView> GetShipmentAsync(Guid id, CancellationToken ct = default)
    {
        var s = await _db.Shipments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Shipment not found.");
        return await ToViewAsync(s, ct);
    }

    public async Task<ShipmentView> CreateShipmentAsync(ShipmentInput input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Reference))
            throw new DomainException(DomainErrors.Validation, "Shipment reference is required.");
        if (!await _db.PurchaseOrders.AnyAsync(p => p.Id == input.PurchaseOrderId, ct))
            throw new DomainException(DomainErrors.NotFound, "Purchase order not found.");

        var shipment = new Shipment
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            PurchaseOrderId = input.PurchaseOrderId,
            Mode = input.Mode,
            Status = ShipmentStatus.Planned,
            Reference = input.Reference.Trim(),
            VesselOrFlight = input.VesselOrFlight?.Trim(),
            ShippedDateUtc = input.ShippedDateUtc,
            ExpectedArrivalUtc = input.ExpectedArrivalUtc,
            Remarks = input.Remarks?.Trim()
        };
        _db.Shipments.Add(shipment);
        _audit.Record("shipment.created", "Shipment", shipment.Id.ToString(), shipment.Reference);
        await _db.SaveChangesAsync(ct);
        return await ToViewAsync(shipment, ct);
    }

    public async Task<ShipmentView> UpdateShipmentStatusAsync(Guid id, ShipmentStatus status, CancellationToken ct = default)
    {
        var s = await _db.Shipments.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Shipment not found.");
        s.Status = status;
        if (status == ShipmentStatus.InTransit && s.ShippedDateUtc is null) s.ShippedDateUtc = DateTime.UtcNow;
        if (status == ShipmentStatus.Received) s.ReceivedDateUtc = DateTime.UtcNow;
        _audit.Record("shipment.status", "Shipment", s.Id.ToString(), status.ToString());
        await _db.SaveChangesAsync(ct);
        return await ToViewAsync(s, ct);
    }

    // ---- Shipment costs ----

    /// <summary>Records quantities shipped against a purchase order's lines (supports
    /// partial shipment). Shipped totals are capped at the ordered quantity.</summary>
    public async Task<IReadOnlyList<ShipmentItemView>> AddShipmentLinesAsync(Guid shipmentId,
        IReadOnlyList<ShipmentLineInput> lines, CancellationToken ct = default)
    {
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Shipment not found.");
        if (lines is null || lines.Count == 0)
            throw new DomainException(DomainErrors.Validation, "Add at least one line to ship.");

        var itemIds = lines.Select(l => l.PurchaseOrderItemId).Distinct().ToList();
        var poItems = await _db.PurchaseOrderItems
            .Where(i => itemIds.Contains(i.Id) && i.PurchaseOrderId == shipment.PurchaseOrderId)
            .ToDictionaryAsync(i => i.Id, ct);

        var result = new List<ShipmentItemView>();
        foreach (var line in lines)
        {
            if (line.Quantity <= 0) continue;
            var poItem = poItems.GetValueOrDefault(line.PurchaseOrderItemId)
                ?? throw new DomainException(DomainErrors.NotFound, "Purchase order item not found.");
            var alreadyShipped = await _db.ShipmentItems.AsNoTracking()
                .Where(si => si.PurchaseOrderItemId == poItem.Id)
                .SumAsync(si => (int?)si.QuantityShipped, ct) ?? 0;
            var remaining = poItem.QuantityOrdered - alreadyShipped;
            if (line.Quantity > remaining)
                throw new DomainException(DomainErrors.Validation,
                    $"Cannot ship more than the remaining {remaining} unit(s) of {poItem.Sku}.");

            poItem.QuantityShipped += line.Quantity;
            var item = new ShipmentItem
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId,
                ShipmentId = shipmentId,
                PurchaseOrderItemId = poItem.Id,
                VariantId = poItem.VariantId,
                QuantityShipped = line.Quantity,
                Note = line.Note?.Trim()
            };
            _db.ShipmentItems.Add(item);
            result.Add(new ShipmentItemView(item.Id, poItem.Id, poItem.VariantId, poItem.Sku,
                poItem.ProductName, line.Quantity));
        }

        if (result.Count == 0)
            throw new DomainException(DomainErrors.Validation, "Add at least one line to ship.");

        _audit.Record("shipment.lines_added", "Shipment", shipmentId.ToString(), $"{result.Count} line(s)");
        await _db.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>Single dashboard of every open import line with its ordered, shipped,
    /// in-transit and received quantities kept distinct.</summary>
    public async Task<IReadOnlyList<ImportPipelineLine>> GetImportPipelineAsync(CancellationToken ct = default)
    {
        var rows = await (
            from i in _db.PurchaseOrderItems.AsNoTracking()
            join p in _db.PurchaseOrders.AsNoTracking() on i.PurchaseOrderId equals p.Id
            join s in _db.Suppliers.AsNoTracking() on p.SupplierId equals s.Id
            where p.Status != PurchaseOrderStatus.Cancelled && p.Status != PurchaseOrderStatus.Draft
            orderby p.OrderDateUtc descending
            select new { i, p, s }).ToListAsync(ct);

        // Shipment status + ETA per purchase order (latest shipment wins).
        var poIds = rows.Select(r => r.p.Id).Distinct().ToList();
        var shipments = await _db.Shipments.AsNoTracking()
            .Where(sh => poIds.Contains(sh.PurchaseOrderId))
            .GroupBy(sh => sh.PurchaseOrderId)
            .Select(g => g.OrderByDescending(sh => sh.CreatedAtUtc).First())
            .ToDictionaryAsync(sh => sh.PurchaseOrderId, ct);

        return rows.Select(r =>
        {
            shipments.TryGetValue(r.p.Id, out var sh);
            var shipped = r.i.QuantityShipped;
            var received = r.i.QuantityReceived;
            return new ImportPipelineLine(r.p.Id, r.p.PoNumber, r.s.Name, r.i.Id, r.i.VariantId,
                r.i.Sku, r.i.ProductName, r.i.QuantityOrdered, shipped,
                Math.Max(0, shipped - received), received,
                sh?.ExpectedArrivalUtc ?? r.p.ExpectedDateUtc, sh?.Status.ToString() ?? r.p.Status.ToString());
        }).ToList();
    }

    /// <summary>Reads a shipment's carried lines with product labels.</summary>
    public async Task<IReadOnlyList<ShipmentItemView>> ListShipmentItemsAsync(Guid shipmentId, CancellationToken ct = default)
    {
        var rows = await (
            from si in _db.ShipmentItems.AsNoTracking()
            join i in _db.PurchaseOrderItems.AsNoTracking() on si.PurchaseOrderItemId equals i.Id
            where si.ShipmentId == shipmentId
            select new { si, i }).ToListAsync(ct);
        return rows.Select(r => new ShipmentItemView(r.si.Id, r.si.PurchaseOrderItemId, r.si.VariantId,
            r.i.Sku, r.i.ProductName, r.si.QuantityShipped)).ToList();
    }

    public async Task<ShipmentCostView> AddShipmentCostAsync(Guid shipmentId, ShipmentCostInput input, CancellationToken ct = default)
    {
        var shipment = await _db.Shipments.FirstOrDefaultAsync(s => s.Id == shipmentId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Shipment not found.");
        if (input.Amount <= 0)
            throw new DomainException(DomainErrors.Validation, "Cost amount must be greater than zero.");

        var currency = string.IsNullOrWhiteSpace(input.Currency) ? "BDT" : input.Currency.Trim().ToUpperInvariant();
        var fx = input.FxRate ?? await LedgerService.LookupRateAsync(_db, currency, "BDT", ct);
        if (fx <= 0) fx = 1m;
        var bdt = Money.Round(input.Amount * fx);

        var cost = new ShipmentCost
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            ShipmentId = shipmentId,
            Category = input.Category,
            Amount = Money.Round(input.Amount),
            Currency = currency,
            FxRate = fx,
            BdtAmount = bdt,
            Note = input.Note?.Trim()
        };
        _db.ShipmentCosts.Add(cost);
        _audit.Record("shipment.cost_added", "Shipment", shipmentId.ToString(), $"{input.Category}:{bdt}");

        // Persist the cost first so the revaluation query below sees it, then
        // revalue the unsold remainder of this shipment's batches (late-cost true-up).
        await _db.SaveChangesAsync(ct);
        await RevalueUnsoldRemainderAsync(shipmentId, ct);
        await _db.SaveChangesAsync(ct);
        return new ShipmentCostView(cost.Id, cost.Category, cost.Amount, cost.Currency, cost.FxRate, cost.BdtAmount, cost.Note);
    }

    public async Task DeleteShipmentCostAsync(Guid id, CancellationToken ct = default)
    {
        var cost = await _db.ShipmentCosts.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Shipment cost not found.");
        _db.ShipmentCosts.Remove(cost);
        await _db.SaveChangesAsync(ct);
        await RevalueUnsoldRemainderAsync(cost.ShipmentId, ct);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Spreads a shipment's total cost across its batches by remaining value,
    /// updating only unsold quantities. Sold units keep their frozen cost.</summary>
    private async Task RevalueUnsoldRemainderAsync(Guid shipmentId, CancellationToken ct)
    {
        var batches = await _db.Batches.Where(b => b.ShipmentId == shipmentId).ToListAsync(ct);
        if (batches.Count == 0) return;
        var totalBdt = await _db.ShipmentCosts.Where(c => c.ShipmentId == shipmentId)
            .SumAsync(c => (decimal?)c.BdtAmount, ct) ?? 0m;
        var freight = await _db.ShipmentCosts.Where(c => c.ShipmentId == shipmentId && c.Category == ShipmentCostCategory.Freight)
            .SumAsync(c => (decimal?)c.BdtAmount, ct) ?? 0m;
        var customs = totalBdt - freight;

        var remainingUnits = batches.Sum(b => b.QuantityRemaining);
        if (remainingUnits <= 0) return;

        var baseValue = batches.Sum(b => b.RmbCostPerUnit * b.FxRate * b.QuantityRemaining);
        foreach (var b in batches)
        {
            if (b.QuantityRemaining <= 0) continue;
            var share = baseValue > 0
                ? (b.RmbCostPerUnit * b.FxRate * b.QuantityRemaining) / baseValue
                : 1m / batches.Count;
            b.AllocatedFreightPerUnit = Money.Round(totalBdt * share / b.QuantityRemaining);
            b.AllocatedCustomsPerUnit = Money.Round(customs * share / b.QuantityRemaining);
            b.LandedCostPerUnit = Money.Round(b.RmbCostPerUnit * b.FxRate + b.AllocatedFreightPerUnit + b.AllocatedCustomsPerUnit);
        }
    }

    // ---- Batches / landed cost ----

    public async Task<IReadOnlyList<BatchView>> ListBatchesAsync(Guid? variantId, Guid? warehouseId, CancellationToken ct = default)
    {
        var query = _db.Batches.AsNoTracking().AsQueryable();
        if (variantId is not null) query = query.Where(b => b.VariantId == variantId);
        if (warehouseId is not null) query = query.Where(b => b.WarehouseId == warehouseId);
        var rows = await query.OrderByDescending(b => b.CreatedAtUtc).Take(500).ToListAsync(ct);

        var variantIds = rows.Select(b => b.VariantId).Distinct().ToList();
        var variants = await _db.ProductVariants.AsNoTracking().Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var productIds = variants.Values.Select(v => v.ProductId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        return rows.Select(b =>
        {
            var v = variants.GetValueOrDefault(b.VariantId);
            var name = v is not null ? products.GetValueOrDefault(v.ProductId, "") : "";
            return new BatchView(b.Id, b.VariantId, v?.Sku ?? "", name, b.WarehouseId, b.LotNumber,
                b.ShipmentId, b.QuantityReceived, b.QuantitySold, b.QuantityAdjusted, b.QuantityRemaining,
                b.RmbCostPerUnit, b.FxRate, b.LandedCostPerUnit, b.AllocatedFreightPerUnit, b.AllocatedCustomsPerUnit);
        }).ToList();
    }

    /// <summary>Records a received lot with a frozen landed cost, then allocates any
    /// existing shipment costs across unsold lots. Persists its own changes.</summary>
    public async Task<LandedCostResult> CreateBatchAsync(LandedCostInput input, CancellationToken ct = default)
    {
        if (input.Quantity <= 0)
            throw new DomainException(DomainErrors.Validation, "Batch quantity must be greater than zero.");
        if (input.RmbCostPerUnit < 0)
            throw new DomainException(DomainErrors.Validation, "RMB cost cannot be negative.");
        var fx = input.FxRate <= 0 ? await LedgerService.LookupRateAsync(_db, "RMB", "BDT", ct) : input.FxRate;
        if (fx <= 0) fx = 1m;

        var batch = new Batch
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            VariantId = input.VariantId,
            WarehouseId = input.WarehouseId,
            GoodsReceiptId = input.GoodsReceiptId,
            ShipmentId = input.ShipmentId,
            LotNumber = string.IsNullOrWhiteSpace(input.LotNumber) ? $"LOT-{Guid.NewGuid():N}".Substring(0, 12) : input.LotNumber.Trim(),
            QuantityReceived = input.Quantity,
            RmbCostPerUnit = input.RmbCostPerUnit,
            FxRate = fx,
            LandedCostPerUnit = Money.Round(input.RmbCostPerUnit * fx)
        };
        _db.Batches.Add(batch);
        await _db.SaveChangesAsync(ct);

        // If the shipment already carries costs, allocate them onto this new lot.
        if (input.ShipmentId is not null)
            await RevalueUnsoldRemainderAsync(input.ShipmentId.Value, ct);

        _audit.Record("batch.received", "Batch", batch.Id.ToString(), $"{batch.LotNumber}:{input.Quantity}");
        await _db.SaveChangesAsync(ct);
        return new LandedCostResult(batch.Id, batch.LotNumber, batch.RmbCostPerUnit, batch.FxRate,
            batch.LandedCostPerUnit, batch.AllocatedFreightPerUnit, batch.AllocatedCustomsPerUnit);
    }

    /// <summary>FIFO allocation preview across the oldest open lots. Read-only and
    /// non-throwing: covers up to what the recorded lots hold, so callers can top
    /// up the remainder at standard cost instead of failing the whole flow.</summary>
    public async Task<IReadOnlyList<(Guid BatchId, int Quantity, decimal LandedCostPerUnit)>> AllocateFifoAsync(
        Guid variantId, Guid warehouseId, int quantity, CancellationToken ct = default)
    {
        var allocations = new List<(Guid, int, decimal)>();
        var remaining = quantity;
        var lots = await OpenLotsAsync(variantId, warehouseId, ct);
        foreach (var lot in lots)
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, lot.QuantityRemaining);
            if (take <= 0) continue;
            allocations.Add((lot.Id, take, lot.LandedCostPerUnit));
            remaining -= take;
        }
        return allocations;
    }

    /// <summary>Consumes stock from the oldest open lots (FIFO). Returns the lot
    /// allocations so the caller can stamp cost onto order/invoice lines. Does not save.</summary>
    public async Task<IReadOnlyList<(Guid BatchId, int Quantity, decimal LandedCostPerUnit)>> ConsumeFifoAsync(
        Guid variantId, Guid warehouseId, int quantity, CancellationToken ct = default)
    {
        var lots = await OpenLotsAsync(variantId, warehouseId, ct);
        var allocations = new List<(Guid, int, decimal)>();
        var remaining = quantity;
        foreach (var lot in lots)
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, lot.QuantityRemaining);
            lot.QuantitySold += take;
            remaining -= take;
            allocations.Add((lot.Id, take, lot.LandedCostPerUnit));
        }
        if (remaining > 0)
            throw new DomainException(DomainErrors.InsufficientStock,
                $"Only {quantity - remaining} of {quantity} unit(s) are available in recorded lots.");
        return allocations;
    }

    private async Task<List<Batch>> OpenLotsAsync(Guid variantId, Guid warehouseId, CancellationToken ct) =>
        await _db.Batches
            .Where(b => b.VariantId == variantId && b.WarehouseId == warehouseId
                && b.QuantityReceived - b.QuantitySold - b.QuantityAdjusted > 0)
            .OrderBy(b => b.CreatedAtUtc).ThenBy(b => b.LotNumber)
            .ToListAsync(ct);

    /// <summary>Returns sold units to their original lots (used by sale returns).</summary>
    public async Task ReturnToLotsAsync(IReadOnlyList<(Guid BatchId, int Quantity)> returns, CancellationToken ct = default)
    {
        foreach (var (batchId, qty) in returns)
        {
            var lot = await _db.Batches.FirstOrDefaultAsync(b => b.Id == batchId, ct);
            if (lot is null) continue;
            lot.QuantitySold = Math.Max(0, lot.QuantitySold - qty);
        }
    }

    private async Task<ShipmentView> ToViewAsync(Shipment s, CancellationToken ct)
    {
        var po = await _db.PurchaseOrders.AsNoTracking().Where(p => p.Id == s.PurchaseOrderId)
            .Select(p => p.PoNumber).FirstOrDefaultAsync(ct);
        var costs = await _db.ShipmentCosts.AsNoTracking().Where(c => c.ShipmentId == s.Id).ToListAsync(ct);
        var items = await ListShipmentItemsAsync(s.Id, ct);
        return new ShipmentView(s.Id, s.PurchaseOrderId, po ?? "", s.Mode, s.Status, s.Reference,
            s.VesselOrFlight, s.ShippedDateUtc, s.ExpectedArrivalUtc, s.ReceivedDateUtc, s.Remarks,
            costs.Sum(c => c.BdtAmount),
            costs.Select(c => new ShipmentCostView(c.Id, c.Category, c.Amount, c.Currency, c.FxRate, c.BdtAmount, c.Note)).ToList(),
            items);
    }
}