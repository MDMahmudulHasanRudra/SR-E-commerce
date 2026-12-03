using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Customers;
using Commerce.Domain.Orders;
using Commerce.Domain.Purchasing;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

/// <summary>Customer receivable row for the Market Due dashboard.</summary>
public sealed record CustomerDueRow(Guid? CustomerId, string CustomerName, int OrderCount,
    decimal Invoiced, decimal Received, decimal Outstanding, DateTime? OldestDueUtc);

/// <summary>Ageing bucket (0-30 / 31-60 / 61-90 / 90+ days overdue).</summary>
public sealed record AgeingBucket(string Bucket, decimal Amount, int Count);

public sealed record MarketDueSummary(decimal TotalOutstanding, decimal TotalInvoiced,
    decimal TotalReceived, int CustomerCount, IReadOnlyList<CustomerDueRow> Rows,
    IReadOnlyList<AgeingBucket> Ageing);

/// <summary>One ledger line: a debit (invoice/sale) or credit (receipt/payment).</summary>
public sealed record LedgerEntry(Guid Id, string Type, string Reference, DateTime AtUtc,
    decimal Debit, decimal Credit, decimal BalanceAfter, string? Note);

public sealed record CustomerLedgerView(Guid? CustomerId, string CustomerName,
    decimal Invoiced, decimal Received, decimal Outstanding, IReadOnlyList<LedgerEntry> Entries);

/// <summary>China/supplier ledger row: RMB billed, paid, outstanding + BDT equivalent.</summary>
public sealed record SupplierDueRow(Guid SupplierId, string SupplierName, int BillCount,
    decimal RmbBilled, decimal RmbPaid, decimal RmbOutstanding, decimal BdtOutstanding,
    DateTime? LastActivityUtc);

public sealed record ChinaLedgerSummary(decimal TotalRmbBilled, decimal TotalRmbPaid,
    decimal TotalRmbOutstanding, decimal TotalBdtOutstanding, decimal DefaultRate,
    IReadOnlyList<SupplierDueRow> Rows);

public sealed record StatementLine(string Date, string Type, string Reference,
    string Party, decimal Debit, decimal Credit, decimal Balance, string? Note);

public sealed record SupplierLedgerView(Guid SupplierId, string SupplierName,
    decimal Billed, decimal Paid, decimal Outstanding, IReadOnlyList<LedgerEntry> Entries);

public sealed record AccountStatement(string AccountHead, DateTime FromUtc, DateTime ToUtc,
    decimal OpeningBalance, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance,
    IReadOnlyList<StatementLine> Lines);

/// <summary>
/// Customer receivables (Market Due), customer ledger, supplier/China RMB ledger,
/// due ageing and account statements. All figures derive from the same order,
/// invoice and payment records so reports stay linked (spec §11, §18, §22).
/// </summary>
public sealed class DueService
{
    private readonly CommerceDbContext _db;
    private readonly LedgerService _ledger;

    public DueService(CommerceDbContext db, LedgerService ledger)
    {
        _db = db;
        _ledger = ledger;
    }

    // ---- Customer market due ----

    public async Task<MarketDueSummary> GetMarketDueAsync(string? search, CancellationToken ct = default)
    {
        var orders = await _db.Orders.AsNoTracking()
            .Where(o => o.CustomerId != null && o.Status != OrderStatus.Cancelled
                && o.Status != OrderStatus.Refunded)
            .Select(o => new { o.CustomerId, o.CustomerName, o.GrandTotal, o.PaidTotal, o.PlacedAtUtc })
            .ToListAsync(ct);

        var grouped = orders.GroupBy(o => o.CustomerId!.Value);
        var rows = new List<CustomerDueRow>();
        foreach (var group in grouped)
        {
            var invoiced = group.Sum(o => o.GrandTotal);
            // Received = sum of order paid totals (payments are posted onto orders).
            var received = group.Sum(o => o.PaidTotal);
            var outstanding = invoiced - received;
            if (outstanding <= 0.005m) continue;

            var customer = await _db.Customers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == group.Key, ct);
            var name = customer?.DisplayName ?? group.First().CustomerName;
            if (!string.IsNullOrWhiteSpace(search)
                && !name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

            var oldest = group.Where(o => o.GrandTotal > o.PaidTotal)
                .OrderBy(o => o.PlacedAtUtc).Select(o => (DateTime?)o.PlacedAtUtc).FirstOrDefault();
            rows.Add(new CustomerDueRow(group.Key, name, group.Count(),
                Money.Round(invoiced), Money.Round(received), Money.Round(outstanding), oldest));
        }

        rows = rows.OrderByDescending(r => r.Outstanding).ToList();
        var ageing = BuildAgeing(rows);
        return new MarketDueSummary(
            Money.Round(rows.Sum(r => r.Outstanding)),
            Money.Round(rows.Sum(r => r.Invoiced)),
            Money.Round(rows.Sum(r => r.Received)),
            rows.Count, rows, ageing);
    }

    private static IReadOnlyList<AgeingBucket> BuildAgeing(IEnumerable<CustomerDueRow> rows)
    {
        var buckets = new Dictionary<string, (decimal Amount, int Count)>
        {
            ["0-30 days"] = (0m, 0),
            ["31-60 days"] = (0m, 0),
            ["61-90 days"] = (0m, 0),
            ["90+ days"] = (0m, 0),
        };
        foreach (var row in rows)
        {
            var age = row.OldestDueUtc is null
                ? 0
                : (int)Math.Floor((DateTime.UtcNow - row.OldestDueUtc.Value).TotalDays);
            var key = age <= 30 ? "0-30 days" : age <= 60 ? "31-60 days" : age <= 90 ? "61-90 days" : "90+ days";
            var current = buckets[key];
            buckets[key] = (current.Amount + row.Outstanding, current.Count + 1);
        }
        return buckets.Select(kv => new AgeingBucket(kv.Key, Money.Round(kv.Value.Amount), kv.Value.Count)).ToList();
    }

    // ---- Customer ledger ----

    public async Task<IReadOnlyList<CustomerLedgerView>> ListCustomerLedgersAsync(CancellationToken ct = default)
    {
        var summary = await GetMarketDueAsync(null, ct);
        var result = new List<CustomerLedgerView>();
        foreach (var row in summary.Rows)
            result.Add(await GetCustomerLedgerAsync(row.CustomerId, ct));
        return result;
    }

    public async Task<CustomerLedgerView> GetCustomerLedgerAsync(Guid? customerId, CancellationToken ct = default)
    {
        var entries = new List<(DateTime At, string Type, string Ref, decimal Debit, decimal Credit, string? Note)>();

        var ordersQuery = _db.Orders.AsNoTracking().Where(o => o.Status != OrderStatus.Cancelled);
        if (customerId is not null) ordersQuery = ordersQuery.Where(o => o.CustomerId == customerId);
        var orders = await ordersQuery.ToListAsync(ct);
        foreach (var order in orders)
        {
            if (order.GrandTotal > 0)
                entries.Add((order.PlacedAtUtc, "Invoice", order.OrderNumber, order.GrandTotal, 0m,
                    $"Sale order {order.OrderNumber}"));
            if (order.PaidTotal > 0)
                entries.Add((order.ConfirmedAtUtc ?? order.PlacedAtUtc, "Receipt", order.OrderNumber, 0m,
                    order.PaidTotal, "Payment against order"));
        }

        // Unallocated customer receipts (not tied to an order's PaidTotal).
        var paymentQuery = _db.Payments.AsNoTracking()
            .Where(p => p.Direction == PaymentDirection.Incoming);
        if (customerId is not null) paymentQuery = paymentQuery.Where(p => p.CustomerId == customerId);
        var payments = await paymentQuery.ToListAsync(ct);
        foreach (var payment in payments)
        {
            if (payment.OrderId is null)
                entries.Add((payment.PaidAtUtc, "Receipt", payment.Reference ?? "—", 0m, payment.Amount,
                    payment.Notes ?? "Unallocated receipt"));
        }

        entries = entries.OrderBy(e => e.At).ThenBy(e => e.Type).ToList();
        var running = 0m;
        var ledgerEntries = new List<LedgerEntry>();
        foreach (var entry in entries)
        {
            running = Money.Round(running + entry.Debit - entry.Credit);
            ledgerEntries.Add(new LedgerEntry(Guid.NewGuid(), entry.Type, entry.Ref, entry.At,
                entry.Debit, entry.Credit, running, entry.Note));
        }

        var name = customerId is null
            ? "All customers"
            : await _db.Customers.AsNoTracking().Where(c => c.Id == customerId)
                .Select(c => c.DisplayName).FirstOrDefaultAsync(ct) ?? "Unknown";

        return new CustomerLedgerView(customerId, name,
            Money.Round(entries.Sum(e => e.Debit)),
            Money.Round(entries.Sum(e => e.Credit)),
            Money.Round(running), ledgerEntries);
    }

    // ---- Supplier / China ledger (RMB) ----

    public async Task<ChinaLedgerSummary> GetChinaLedgerAsync(string? search, CancellationToken ct = default)
    {
        var secondary = await _db.Workspaces.AsNoTracking()
            .Where(w => w.Id == _db.CurrentWorkspaceId)
            .Select(w => w.SecondaryCurrencyCode).FirstOrDefaultAsync(ct) ?? "RMB";
        var rate = await _ledger.GetRateAsync(secondary, "BDT", ct);

        var suppliers = await _db.Suppliers.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var bills = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => p.Status != PurchaseOrderStatus.Cancelled)
            .ToListAsync(ct);
        var payments = await _db.SupplierPayments.AsNoTracking().ToListAsync(ct);

        var rows = new List<SupplierDueRow>();
        foreach (var supplier in suppliers)
        {
            var supplierBills = bills.Where(b => b.SupplierId == supplier.Id).ToList();
            var supplierPayments = payments.Where(p => p.SupplierId == supplier.Id).ToList();

            // Bills denominated in the secondary (RMB) currency.
            var rmbBills = supplierBills.Where(b => b.CurrencyCode == secondary).ToList();
            var rmbPayments = supplierPayments.Where(p => p.CurrencyCode == secondary).ToList();

            // If nothing is explicitly RMB, fall back to all bills treated as RMB-equivalent
            // only when the workspace runs a single-currency China workflow.
            var billed = rmbBills.Sum(b => b.Total);
            var paid = rmbPayments.Sum(p => p.Amount);
            if (billed == 0 && rmbBills.Count == 0 && supplierBills.Count > 0 && secondary == "RMB")
            {
                billed = supplierBills.Sum(b => b.Total);
                paid = supplierPayments.Sum(p => p.Amount);
            }

            var outstanding = billed - paid;
            if (outstanding <= 0.005m && billed == 0 && paid == 0) continue;
            if (!string.IsNullOrWhiteSpace(search)
                && !supplier.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

            // BDT equivalent uses each bill's frozen rate where available.
            var bdtOutstanding = 0m;
            foreach (var bill in rmbBills)
            {
                var billOutstanding = bill.Total - supplierPayments
                    .Where(p => p.PurchaseOrderId == bill.Id && p.CurrencyCode == secondary)
                    .Sum(p => p.Amount);
                if (billOutstanding <= 0) continue;
                var fx = bill.FxRate > 0 ? bill.FxRate : rate;
                bdtOutstanding += billOutstanding * fx;
            }
            if (rmbBills.Count == 0 && outstanding > 0)
                bdtOutstanding = outstanding * rate;

            var lastActivity = supplierBills.Select(b => (DateTime?)b.OrderDateUtc)
                .Concat(supplierPayments.Select(p => (DateTime?)p.PaidAtUtc))
                .Max();

            rows.Add(new SupplierDueRow(supplier.Id, supplier.Name, supplierBills.Count,
                Money.Round(billed), Money.Round(paid), Money.Round(outstanding),
                Money.Round(bdtOutstanding), lastActivity));
        }

        rows = rows.OrderByDescending(r => r.RmbOutstanding).ToList();
        return new ChinaLedgerSummary(
            Money.Round(rows.Sum(r => r.RmbBilled)),
            Money.Round(rows.Sum(r => r.RmbPaid)),
            Money.Round(rows.Sum(r => r.RmbOutstanding)),
            Money.Round(rows.Sum(r => r.BdtOutstanding)),
            rate, rows);
    }

    /// <summary>Supplier ledger: all bills and payments in chronological order.</summary>
    public async Task<SupplierLedgerView> GetSupplierLedgerAsync(Guid supplierId, CancellationToken ct = default)
    {
        var entries = new List<(DateTime At, string Type, string Ref, decimal Debit, decimal Credit, string? Note)>();

        var supplierName = await _db.Suppliers.AsNoTracking()
            .Where(s => s.Id == supplierId).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? "Unknown";

        var bills = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SupplierId == supplierId && p.Status != PurchaseOrderStatus.Cancelled)
            .ToListAsync(ct);
        foreach (var bill in bills)
            entries.Add((bill.OrderDateUtc, "Bill", bill.PoNumber, bill.Total, 0m,
                $"{bill.CurrencyCode} purchase order"));

        var payments = await _db.SupplierPayments.AsNoTracking()
            .Where(p => p.SupplierId == supplierId)
            .ToListAsync(ct);
        foreach (var payment in payments)
            entries.Add((payment.PaidAtUtc, "Payment", payment.Reference ?? "—", 0m, payment.Amount,
                $"{payment.CurrencyCode} {payment.Method}"));

        entries = entries.OrderBy(e => e.At).ToList();
        var running = 0m;
        var ledgerEntries = new List<LedgerEntry>();
        foreach (var entry in entries)
        {
            running = Money.Round(running + entry.Debit - entry.Credit);
            ledgerEntries.Add(new LedgerEntry(Guid.NewGuid(), entry.Type, entry.Ref, entry.At,
                entry.Debit, entry.Credit, running, entry.Note));
        }
        return new SupplierLedgerView(supplierId, supplierName,
            Money.Round(entries.Sum(e => e.Debit)), Money.Round(entries.Sum(e => e.Credit)),
            Money.Round(running), ledgerEntries);
    }

    // ---- Account statement ----

    public async Task<AccountStatement> GetAccountStatementAsync(Guid? accountHeadId,
        DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var fromDate = from ?? DateTime.UtcNow.AddDays(-30);
        var toDate = to ?? DateTime.UtcNow;
        var headName = accountHeadId is null
            ? "All accounts"
            : await _db.AccountHeads.AsNoTracking().Where(h => h.Id == accountHeadId)
                .Select(h => h.Name).FirstOrDefaultAsync(ct) ?? "Unknown";

        var lines = new List<StatementLine>();

        var payments = await _db.Payments.AsNoTracking()
            .Where(p => p.PaidAtUtc >= fromDate && p.PaidAtUtc <= toDate)
            .ToListAsync(ct);
        foreach (var payment in payments)
            lines.Add(new StatementLine(payment.PaidAtUtc.ToString("yyyy-MM-dd"), "Payment",
                payment.Reference ?? "—", payment.Method, payment.Direction == PaymentDirection.Incoming
                    ? payment.Amount : 0m,
                payment.Direction == PaymentDirection.Outgoing ? payment.Amount : 0m,
                0m, payment.Notes));

        var expenses = await _db.Expenses.AsNoTracking()
            .Where(e => e.PaidAtUtc >= fromDate && e.PaidAtUtc <= toDate)
            .ToListAsync(ct);
        foreach (var expense in expenses)
            lines.Add(new StatementLine(expense.PaidAtUtc.ToString("yyyy-MM-dd"), "Expense",
                expense.Reference ?? "—", expense.Category, 0m, expense.Amount, 0m, expense.Description));

        lines = lines.OrderBy(l => l.Date).ToList();
        var running = 0m;
        var balanced = new List<StatementLine>();
        foreach (var line in lines)
        {
            running = Money.Round(running + line.Debit - line.Credit);
            balanced.Add(line with { Balance = running });
        }

        return new AccountStatement(headName, fromDate, toDate, 0m,
            Money.Round(lines.Sum(l => l.Debit)), Money.Round(lines.Sum(l => l.Credit)),
            running, balanced);
    }
}
