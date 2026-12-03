using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Orders;
using Commerce.Domain.Sales;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record MemoLineInput(Guid? VariantId, string ProductName, string? Sku, int Quantity,
    decimal UnitPrice, decimal DiscountAmount);
public sealed record MemoInput(Guid? CustomerId, string CustomerName, string? CustomerPhone,
    string? CustomerEmail, DateTime? DateUtc, string? Notes, IReadOnlyList<MemoLineInput> Lines);
public sealed record MemoLineView(Guid Id, Guid? VariantId, string ProductName, string Sku, int Quantity,
    decimal UnitPrice, decimal DiscountAmount, decimal LineTotal);
public sealed record MemoView(Guid Id, string MemoNumber, Guid? CustomerId, string CustomerName,
    string? CustomerPhone, string? CustomerEmail, DateTime DateUtc, MemoStatus Status, decimal Subtotal,
    decimal DiscountTotal, decimal Total, string? Notes, DateTime? ConfirmedAtUtc, DateTime? CancelledAtUtc,
    Guid? GeneratedOrderId, Guid? InvoiceId, string? GeneratedOrderNumber, IReadOnlyList<MemoLineView> Items);

/// <summary>
/// Sales memos (spec §16): a numbered, priced offer for a customer. Draft and
/// cancelled memos never touch stock or money — they are documents only.
/// Generating a sales invoice from a confirmed memo creates a real order with
/// the memo's prices and confirms it through the normal order flow, so stock
/// moves, FIFO cost is stamped and the invoice comes from the same records.
/// </summary>
public sealed class MemoService
{
    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly OrderService _orders;
    private readonly AuditService _audit;

    public MemoService(CommerceDbContext db, ITenantContext tenant, OrderService orders, AuditService audit)
    {
        _db = db;
        _tenant = tenant;
        _orders = orders;
        _audit = audit;
    }

    public async Task<IReadOnlyList<MemoView>> ListAsync(string? search, MemoStatus? status,
        DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var query = _db.SalesMemos.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(m => m.MemoNumber.ToLower().Contains(term)
                || m.CustomerName.ToLower().Contains(term)
                || (m.CustomerPhone != null && m.CustomerPhone.Contains(term)));
        }
        if (status is not null) query = query.Where(m => m.Status == status);
        if (from is not null) query = query.Where(m => m.DateUtc >= from.Value.Date);
        if (to is not null) query = query.Where(m => m.DateUtc < to.Value.Date.AddDays(1));

        var memos = await query.OrderByDescending(m => m.DateUtc).Take(200).ToListAsync(ct);
        var result = new List<MemoView>();
        foreach (var memo in memos) result.Add(await ToViewAsync(memo, ct));
        return result;
    }

    public async Task<MemoView> GetAsync(Guid id, CancellationToken ct = default)
    {
        var memo = await _db.SalesMemos.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Memo not found.");
        return await ToViewAsync(memo, ct);
    }

    public async Task<MemoView> CreateAsync(MemoInput input, CancellationToken ct = default)
    {
        var lines = BuildLines(input.Lines);
        if (string.IsNullOrWhiteSpace(input.CustomerName))
            throw new DomainException(DomainErrors.Validation, "Customer name is required.");

        var memo = new SalesMemo
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            MemoNumber = await NextMemoNumberAsync(ct),
            CustomerId = input.CustomerId,
            CustomerName = input.CustomerName.Trim(),
            CustomerPhone = input.CustomerPhone?.Trim(),
            CustomerEmail = input.CustomerEmail?.Trim(),
            DateUtc = input.DateUtc ?? DateTime.UtcNow,
            Status = MemoStatus.Draft,
            Notes = input.Notes?.Trim()
        };
        ApplyLines(memo, lines);
        _db.SalesMemos.Add(memo);
        _db.SalesMemoItems.AddRange(lines.Select(l => new SalesMemoItem
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            MemoId = memo.Id,
            VariantId = l.VariantId,
            ProductName = l.ProductName,
            Sku = l.Sku,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            DiscountAmount = l.DiscountAmount,
            LineTotal = l.LineTotal
        }));
        _audit.Record("memo.created", "SalesMemo", memo.Id.ToString(), memo.MemoNumber);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(memo.Id, ct);
    }

    /// <summary>Drafts may be edited; a confirmed or cancelled memo is frozen.</summary>
    public async Task<MemoView> UpdateAsync(Guid id, MemoInput input, CancellationToken ct = default)
    {
        var memo = await _db.SalesMemos.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Memo not found.");
        if (memo.Status != MemoStatus.Draft)
            throw new DomainException(DomainErrors.InvalidState, "Only draft memos can be edited.");
        if (string.IsNullOrWhiteSpace(input.CustomerName))
            throw new DomainException(DomainErrors.Validation, "Customer name is required.");

        var lines = BuildLines(input.Lines);
        memo.CustomerId = input.CustomerId;
        memo.CustomerName = input.CustomerName.Trim();
        memo.CustomerPhone = input.CustomerPhone?.Trim();
        memo.CustomerEmail = input.CustomerEmail?.Trim();
        memo.DateUtc = input.DateUtc ?? memo.DateUtc;
        memo.Notes = input.Notes?.Trim();
        memo.UpdatedAtUtc = DateTime.UtcNow;
        ApplyLines(memo, lines);

        var existing = await _db.SalesMemoItems.Where(i => i.MemoId == id).ToListAsync(ct);
        _db.SalesMemoItems.RemoveRange(existing);
        _db.SalesMemoItems.AddRange(lines.Select(l => new SalesMemoItem
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            MemoId = id,
            VariantId = l.VariantId,
            ProductName = l.ProductName,
            Sku = l.Sku,
            Quantity = l.Quantity,
            UnitPrice = l.UnitPrice,
            DiscountAmount = l.DiscountAmount,
            LineTotal = l.LineTotal
        }));
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<MemoView> SetStatusAsync(Guid id, MemoStatus status, CancellationToken ct = default)
    {
        if (status == MemoStatus.Draft)
            throw new DomainException(DomainErrors.Validation, "A memo cannot go back to draft.");
        var memo = await _db.SalesMemos.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Memo not found.");
        if (memo.GeneratedOrderId is not null)
            throw new DomainException(DomainErrors.InvalidState,
                "This memo already generated an order and can no longer change status.");

        if (status == MemoStatus.Confirmed)
        {
            if (memo.Status != MemoStatus.Draft)
                throw new DomainException(DomainErrors.InvalidState, "Only a draft memo can be confirmed.");
            memo.Status = MemoStatus.Confirmed;
            memo.ConfirmedAtUtc = DateTime.UtcNow;
        }
        else
        {
            if (memo.Status == MemoStatus.Cancelled)
                throw new DomainException(DomainErrors.InvalidState, "Memo is already cancelled.");
            memo.Status = MemoStatus.Cancelled;
            memo.CancelledAtUtc = DateTime.UtcNow;
        }
        _audit.Record(status == MemoStatus.Confirmed ? "memo.confirmed" : "memo.cancelled",
            "SalesMemo", memo.Id.ToString(), memo.MemoNumber);
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Generates the sales invoice for a confirmed memo by creating a
    /// real order at the memo's prices and confirming it (stock + FIFO cost +
    /// invoice all come from the normal order flow).</summary>
    public async Task<MemoView> GenerateInvoiceAsync(Guid id, CancellationToken ct = default)
    {
        var memo = await _db.SalesMemos.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Memo not found.");
        if (memo.Status != MemoStatus.Confirmed)
            throw new DomainException(DomainErrors.InvalidState, "Confirm the memo before generating an invoice.");
        if (memo.GeneratedOrderId is not null)
            throw new DomainException(DomainErrors.Conflict, "An invoice has already been generated from this memo.");

        var items = await _db.SalesMemoItems.AsNoTracking().Where(i => i.MemoId == id).ToListAsync(ct);
        if (items.Count == 0)
            throw new DomainException(DomainErrors.Validation, "The memo has no lines.");

        var workspace = await _db.Workspaces.AsNoTracking()
            .FirstAsync(w => w.Id == _db.CurrentWorkspaceId, ct);
        var variantIds = items.Where(i => i.VariantId != null)
            .Select(i => i.VariantId!.Value).Distinct().ToList();
        var variantCosts = variantIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.ProductVariants.AsNoTracking()
                .Where(v => variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.CostPrice, ct);

        var now = DateTime.UtcNow;
        var order = new Order
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            OrderNumber = await NextOrderNumberAsync(ct),
            CustomerId = memo.CustomerId,
            CustomerName = memo.CustomerName,
            CustomerEmail = memo.CustomerEmail,
            CustomerPhone = memo.CustomerPhone,
            Status = OrderStatus.Pending,
            PaymentStatus = OrderPaymentStatus.Unpaid,
            FulfillmentStatus = FulfillmentStatus.Unfulfilled,
            Subtotal = memo.Subtotal,
            DiscountTotal = memo.DiscountTotal,
            ShippingTotal = 0m,
            TaxTotal = 0m,
            GrandTotal = memo.Total,
            CurrencyCode = workspace.CurrencyCode,
            Notes = $"Generated from memo {memo.MemoNumber}",
            Source = "memo",
            PlacedAtUtc = now
        };
        _db.Orders.Add(order);
        _db.OrderItems.AddRange(items.Select(i => new OrderItem
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            OrderId = order.Id,
            VariantId = i.VariantId,
            ProductName = i.ProductName,
            Sku = i.Sku,
            Quantity = i.Quantity,
            UnitPrice = i.UnitPrice,
            UnitCost = i.VariantId is not null ? variantCosts.GetValueOrDefault(i.VariantId.Value) : 0m,
            DiscountAmount = i.DiscountAmount,
            TaxAmount = 0m,
            LineTotal = i.LineTotal
        }));
        await _db.SaveChangesAsync(ct);

        var confirmed = await _orders.ChangeStatusAsync(order.Id, OrderStatus.Confirmed,
            $"Generated from memo {memo.MemoNumber}", ct);

        memo.GeneratedOrderId = order.Id;
        memo.InvoiceId = confirmed.Invoice?.Id;
        memo.UpdatedAtUtc = DateTime.UtcNow;
        _audit.Record("memo.invoiced", "SalesMemo", memo.Id.ToString(),
            $"{memo.MemoNumber} -> {order.OrderNumber}");
        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var memo = await _db.SalesMemos.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Memo not found.");
        if (memo.Status != MemoStatus.Draft)
            throw new DomainException(DomainErrors.InvalidState, "Only draft memos can be deleted.");
        _db.SalesMemos.Remove(memo);
        _audit.Record("memo.deleted", "SalesMemo", id.ToString(), memo.MemoNumber);
        await _db.SaveChangesAsync(ct);
    }

    // ---- helpers ----

    private sealed record BuiltLine(Guid? VariantId, string ProductName, string Sku, int Quantity,
        decimal UnitPrice, decimal DiscountAmount, decimal LineTotal);

    private static List<BuiltLine> BuildLines(IReadOnlyList<MemoLineInput>? lines)
    {
        if (lines is null || lines.Count == 0)
            throw new DomainException(DomainErrors.Validation, "Add at least one product line.");
        var built = new List<BuiltLine>();
        foreach (var line in lines)
        {
            if (line.Quantity <= 0)
                throw new DomainException(DomainErrors.Validation, "Line quantity must be greater than zero.");
            if (line.UnitPrice < 0)
                throw new DomainException(DomainErrors.Validation, "Unit price cannot be negative.");
            var gross = line.Quantity * line.UnitPrice;
            var discount = Math.Max(0m, Math.Min(line.DiscountAmount, gross));
            built.Add(new BuiltLine(line.VariantId,
                string.IsNullOrWhiteSpace(line.ProductName) ? "Item" : line.ProductName.Trim(),
                line.Sku?.Trim() ?? string.Empty, line.Quantity,
                Money.Round(line.UnitPrice), Money.Round(discount), Money.Round(gross - discount)));
        }
        return built;
    }

    private static void ApplyLines(SalesMemo memo, List<BuiltLine> lines)
    {
        memo.Subtotal = Money.Round(lines.Sum(l => l.Quantity * l.UnitPrice));
        memo.DiscountTotal = Money.Round(lines.Sum(l => l.DiscountAmount));
        memo.Total = Money.Round(lines.Sum(l => l.LineTotal));
    }

    private async Task<string> NextMemoNumberAsync(CancellationToken ct)
    {
        var count = await _db.SalesMemos.CountAsync(ct);
        var next = 1001 + count;
        var candidate = $"MEMO-{next}";
        while (await _db.SalesMemos.AnyAsync(m => m.MemoNumber == candidate, ct))
            candidate = $"MEMO-{++next}";
        return candidate;
    }

    private async Task<string> NextOrderNumberAsync(CancellationToken ct)
    {
        var count = await _db.Orders.CountAsync(ct);
        var next = 1001 + count;
        var candidate = $"ORD-{next}";
        while (await _db.Orders.AnyAsync(o => o.OrderNumber == candidate, ct))
            candidate = $"ORD-{++next}";
        return candidate;
    }

    private async Task<MemoView> ToViewAsync(SalesMemo memo, CancellationToken ct)
    {
        var items = await _db.SalesMemoItems.AsNoTracking()
            .Where(i => i.MemoId == memo.Id)
            .OrderBy(i => i.CreatedAtUtc).ToListAsync(ct);
        string? orderNumber = null;
        if (memo.GeneratedOrderId is not null)
            orderNumber = await _db.Orders.AsNoTracking()
                .Where(o => o.Id == memo.GeneratedOrderId).Select(o => o.OrderNumber)
                .FirstOrDefaultAsync(ct);
        return new MemoView(memo.Id, memo.MemoNumber, memo.CustomerId, memo.CustomerName,
            memo.CustomerPhone, memo.CustomerEmail, memo.DateUtc, memo.Status, memo.Subtotal,
            memo.DiscountTotal, memo.Total, memo.Notes, memo.ConfirmedAtUtc, memo.CancelledAtUtc,
            memo.GeneratedOrderId, memo.InvoiceId, orderNumber,
            items.Select(i => new MemoLineView(i.Id, i.VariantId, i.ProductName, i.Sku, i.Quantity,
                i.UnitPrice, i.DiscountAmount, i.LineTotal)).ToList());
    }
}
