using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Orders;
using Commerce.Domain.Payments;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

/// <summary>One bucket (day / month / year) of the P&amp;L statement.</summary>
public sealed record ProfitLossRow(string Period, decimal Sales, decimal Cogs, decimal GrossProfit,
    decimal Expenses, decimal NetProfit, int Orders, int Units);

/// <summary>Daily / monthly / yearly profit &amp; loss (spec §14): sales, COGS from
/// frozen batch costs, gross profit, expenses and net profit.</summary>
public sealed record ProfitLossReport(DateTime FromUtc, DateTime ToUtc, string Period,
    decimal Sales, decimal Cogs, decimal GrossProfit, decimal Expenses, decimal NetProfit,
    decimal GrossMarginPct, decimal NetMarginPct, int Orders, int Units,
    IReadOnlyList<ProfitLossRow> Rows);

/// <summary>Profit per product and per sold unit (spec §14).</summary>
public sealed record ProductProfitRow(Guid VariantId, string Sku, string ProductName,
    int UnitsSold, decimal Price, decimal Revenue, decimal Cogs, decimal Profit,
    decimal ProfitPerUnit, decimal MarginPct);

/// <summary>
/// Profit &amp; loss reporting. Sales come from confirmed orders placed in the
/// range (tax excluded, refunds netted out); COGS uses each order line's frozen
/// UnitCost — the FIFO landed cost stamped at confirmation, so sold units are
/// never recomputed when a late freight cost revalues the batch (spec §22).
/// Owner/Admin only unless the "Profit &amp; loss" module is granted to the
/// caller's role in the permission matrix (spec §14).
/// </summary>
public sealed class ProfitAndLossService
{
    private const string ProfitModule = "profit & loss";

    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;

    public ProfitAndLossService(CommerceDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<ProfitLossReport> GetReportAsync(string period, DateTime? from, DateTime? to,
        CancellationToken ct = default)
    {
        await EnsureProfitAccessAsync(ct);

        period = string.IsNullOrWhiteSpace(period) ? "day" : period.Trim().ToLowerInvariant();
        if (period is not ("day" or "month" or "year"))
            throw new DomainException(DomainErrors.Validation, "Period must be day, month or year.");

        var (start, end) = Range(from, to);
        var (orders, items, expenses) = await LoadAsync(start, end, ct);

        string Bucket(DateTime at) => period switch
        {
            "month" => at.ToString("yyyy-MM"),
            "year" => at.ToString("yyyy"),
            _ => at.ToString("yyyy-MM-dd")
        };

        var itemsByOrder = items.GroupBy(i => i.OrderId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var salesByBucket = new Dictionary<string, (decimal Sales, decimal Cogs, int Orders, int Units)>();
        foreach (var order in orders)
        {
            var bucket = Bucket(order.PlacedAtUtc);
            // Sales ex tax, shipping kept as income, refunds netted out of the sale.
            var sales = Math.Max(0m, order.Subtotal - order.DiscountTotal + order.ShippingTotal - order.RefundedTotal);
            var lines = itemsByOrder.GetValueOrDefault(order.Id, []);
            var cogs = lines.Sum(i => i.UnitCost * i.Quantity);
            var units = lines.Sum(i => i.Quantity);
            salesByBucket.TryGetValue(bucket, out var current);
            salesByBucket[bucket] = (current.Sales + sales, current.Cogs + cogs,
                current.Orders + 1, current.Units + units);
        }

        var expenseByBucket = expenses
            .GroupBy(e => Bucket(e.PaidAtUtc))
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Amount));

        // Empty buckets still show up so a daily chart reads continuously, but a
        // pathologically wide range degrades to only the buckets with activity.
        var bucketKeys = period == "day" && (end - start).Days <= 120
            ? Enumerable.Range(0, (end - start).Days).Select(i => start.AddDays(i).ToString("yyyy-MM-dd"))
                .Concat(salesByBucket.Keys).Concat(expenseByBucket.Keys).Distinct().OrderBy(k => k)
            : salesByBucket.Keys.Concat(expenseByBucket.Keys).Distinct().OrderBy(k => k);

        var rows = new List<ProfitLossRow>();
        foreach (var key in bucketKeys)
        {
            salesByBucket.TryGetValue(key, out var s);
            var expense = Money.Round(expenseByBucket.GetValueOrDefault(key));
            var gross = Money.Round(s.Sales - s.Cogs);
            rows.Add(new ProfitLossRow(key, Money.Round(s.Sales), Money.Round(s.Cogs), gross,
                expense, Money.Round(gross - expense), s.Orders, s.Units));
        }

        var totalSales = Money.Round(rows.Sum(r => r.Sales));
        var totalCogs = Money.Round(rows.Sum(r => r.Cogs));
        var totalExpenses = Money.Round(rows.Sum(r => r.Expenses));
        var grossProfit = Money.Round(totalSales - totalCogs);
        var netProfit = Money.Round(grossProfit - totalExpenses);

        return new ProfitLossReport(start, end.AddDays(-1), period, totalSales, totalCogs,
            grossProfit, totalExpenses, netProfit,
            totalSales <= 0 ? 0 : Math.Round(grossProfit / totalSales * 100, 1),
            totalSales <= 0 ? 0 : Math.Round(netProfit / totalSales * 100, 1),
            rows.Sum(r => r.Orders), rows.Sum(r => r.Units), rows);
    }

    public async Task<IReadOnlyList<ProductProfitRow>> GetProductProfitAsync(DateTime? from,
        DateTime? to, int take, CancellationToken ct = default)
    {
        await EnsureProfitAccessAsync(ct);

        var (start, end) = Range(from, to);
        var (orders, items, _) = await LoadAsync(start, end, ct);
        var orderIds = orders.Select(o => o.Id).ToHashSet();
        var variantIds = items.Where(i => i.VariantId != null)
            .Select(i => i.VariantId!.Value).Distinct().ToList();

        var variants = variantIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.ProductVariants.AsNoTracking()
                .Where(v => variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Price, ct);

        return items.Where(i => orderIds.Contains(i.OrderId) && i.VariantId != null)
            .GroupBy(i => i.VariantId!.Value)
            .Select(g =>
            {
                var units = g.Sum(i => i.Quantity);
                var revenue = g.Sum(i => i.LineTotal - i.TaxAmount);
                var cogs = g.Sum(i => i.UnitCost * i.Quantity);
                var profit = revenue - cogs;
                variants.TryGetValue(g.Key, out var price);
                return new ProductProfitRow(g.Key, g.First().Sku, g.First().ProductName, units,
                    price, Money.Round(revenue), Money.Round(cogs),
                    Money.Round(profit), units == 0 ? 0 : Money.Round(profit / units),
                    revenue <= 0 ? 0 : Math.Round(profit / revenue * 100, 1));
            })
            .OrderByDescending(r => r.Profit)
            .Take(Math.Clamp(take, 1, 100))
            .ToList();
    }

    private async Task<(List<Order> Orders, List<OrderItem> Items, List<Expense> Expenses)> LoadAsync(
        DateTime start, DateTime end, CancellationToken ct)
    {
        var orders = await _db.Orders.AsNoTracking()
            .Where(o => o.PlacedAtUtc >= start && o.PlacedAtUtc < end
                && o.Status != OrderStatus.Cancelled)
            .ToListAsync(ct);
        var orderIds = orders.Select(o => o.Id).ToList();
        var items = new List<OrderItem>();
        if (orderIds.Count > 0)
            items = await _db.OrderItems.AsNoTracking()
                .Where(i => orderIds.Contains(i.OrderId)).ToListAsync(ct);
        var expenses = await _db.Expenses.AsNoTracking()
            .Where(e => e.PaidAtUtc >= start && e.PaidAtUtc < end)
            .ToListAsync(ct);
        return (orders, items, expenses);
    }

    /// <summary>Owner/Admin always pass; every other role needs an explicit
    /// CanView grant on the "Profit &amp; loss" module row.</summary>
    private async Task EnsureProfitAccessAsync(CancellationToken ct)
    {
        var role = _tenant.Role ?? UserRole.Viewer;
        if (role is UserRole.Owner or UserRole.Admin) return;

        var granted = await _db.RolePermissions.AsNoTracking().AnyAsync(p =>
            p.Role == role && p.Module.ToLower() == ProfitModule && p.CanView, ct);
        if (!granted)
            throw new DomainException(DomainErrors.Forbidden,
                "Profit & loss and landed cost reports are owner-only unless granted " +
                "in Ledger → Role permissions.");
    }

    private static (DateTime Start, DateTime End) Range(DateTime? from, DateTime? to)
    {
        var end = DateTime.SpecifyKind((to ?? DateTime.UtcNow).Date.AddDays(1), DateTimeKind.Utc);
        var start = DateTime.SpecifyKind((from ?? end.AddDays(-30).Date).Date, DateTimeKind.Utc);
        if (start >= end) start = end.AddDays(-1);
        return (start, end);
    }
}
