using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Hr;
using Commerce.Domain.Ledger;
using Commerce.Domain.Payments;
using Commerce.Domain.Purchasing;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record TopLedgerCustomer(Guid? Id, string Name, int Orders, decimal Invoiced,
    decimal Received, decimal Outstanding);
public sealed record TopLedgerSupplier(Guid Id, string Name, int Bills, decimal RmbBilled,
    decimal RmbPaid, decimal RmbOutstanding, decimal BdtOutstanding);
public sealed record TopLedgerEmployee(Guid Id, string Name, string? Designation, decimal Paid,
    decimal Advance, decimal Pending, DateTime? LastPaidAtUtc);
public sealed record AllLedgersView(IReadOnlyList<TopLedgerCustomer> Customers,
    IReadOnlyList<TopLedgerSupplier> Suppliers, IReadOnlyList<TopLedgerEmployee> Employees,
    decimal TotalReceivable, decimal TotalSupplierDueBdt, decimal TotalEmployeePending);

public sealed record MoneyFlowLine(Guid Id, DateTime AtUtc, string Kind, string Source,
    string Reference, string? Counterparty, string Method, decimal Amount);
public sealed record ReceiptsPaymentsReport(DateTime FromUtc, DateTime ToUtc, decimal TotalReceipts,
    decimal TotalPayments, decimal Net, int ReceiptCount, int PaymentCount,
    IReadOnlyList<MoneyFlowLine> Lines);

public sealed record BalanceLine(string Label, decimal Amount);
public sealed record BalanceStatement(decimal StockValue, decimal CashBalance, decimal BankBalance,
    decimal Receivables, decimal SupplierPayable, decimal SalaryPayable, decimal CapitalInvested,
    decimal NetPosition, DateTime AsOfUtc, IReadOnlyList<BalanceLine> Assets,
    IReadOnlyList<BalanceLine> Liabilities, IReadOnlyList<BalanceLine> Equity);

/// <summary>
/// Phase 7 management reports (spec §18): All Client / Supplier / Employee top
/// ledgers, the receipts &amp; payments report and a revenue / balance statement.
/// Every figure is aggregated from the same payment, expense, order and ledger
/// records other screens use (spec §22).
/// </summary>
public sealed class ManagementReportService
{
    private readonly CommerceDbContext _db;
    private readonly DueService _due;
    private readonly FundService _fund;
    private readonly HrService _hr;

    public ManagementReportService(CommerceDbContext db, DueService due, FundService fund, HrService hr)
    {
        _db = db;
        _due = due;
        _fund = fund;
        _hr = hr;
    }

    // ---- All client / supplier / employee top ledgers ----

    public async Task<AllLedgersView> GetAllLedgersAsync(string? search, CancellationToken ct = default)
    {
        var marketDue = await _due.GetMarketDueAsync(search, ct);
        var china = await _due.GetChinaLedgerAsync(search, ct);
        var employees = await _hr.ListEmployeesAsync(search, null, ct);

        var customers = marketDue.Rows.Select(row => new TopLedgerCustomer(row.CustomerId,
            row.CustomerName, row.OrderCount, row.Invoiced, row.Received, row.Outstanding)).ToList();
        var suppliers = china.Rows.Select(row => new TopLedgerSupplier(row.SupplierId,
            row.SupplierName, row.BillCount, row.RmbBilled, row.RmbPaid, row.RmbOutstanding,
            row.BdtOutstanding)).ToList();
        var people = employees.Select(row => new TopLedgerEmployee(row.Id, row.Name, row.Designation,
            row.TotalPaid, row.TotalAdvance, row.PendingAmount, row.LastPaidAtUtc)).ToList();

        return new AllLedgersView(customers, suppliers, people,
            Money.Round(marketDue.TotalOutstanding), Money.Round(china.TotalBdtOutstanding),
            Money.Round(people.Sum(p => p.Pending)));
    }

    // ---- Receipts & payments ----

    public async Task<ReceiptsPaymentsReport> GetReceiptsPaymentsAsync(DateTime? from, DateTime? to,
        CancellationToken ct = default)
    {
        var toDate = (to ?? DateTime.UtcNow).Date;
        var fromDate = (from ?? toDate.AddDays(-29)).Date;
        if (fromDate > toDate)
            throw new DomainException(DomainErrors.Validation, "The start date must be before the end date.");
        var lower = DateTime.SpecifyKind(fromDate, DateTimeKind.Utc);
        var upper = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Utc);

        var lines = new List<MoneyFlowLine>();

        // Customer receipts.
        var payments = await _db.Payments.AsNoTracking()
            .Where(p => p.Status == PaymentRecordStatus.Completed
                && p.PaidAtUtc >= lower && p.PaidAtUtc < upper)
            .ToListAsync(ct);
        var orderIds = payments.Where(p => p.OrderId is not null)
            .Select(p => p.OrderId!.Value).Distinct().ToList();
        var orderNames = orderIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
                .ToDictionaryAsync(o => o.Id, o => o.CustomerName, ct);
        var customerIds = payments.Where(p => p.CustomerId is not null)
            .Select(p => p.CustomerId!.Value).Distinct().ToList();
        var customerNames = customerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.CompanyName ?? (c.FirstName + " " + c.LastName).Trim(), ct);

        foreach (var payment in payments)
        {
            var kind = payment.Direction == PaymentDirection.Incoming ? "Receipt" : "Payment";
            var counterparty = payment.OrderId is not null
                ? orderNames.GetValueOrDefault(payment.OrderId.Value)
                : payment.CustomerId is not null
                    ? customerNames.GetValueOrDefault(payment.CustomerId.Value)
                    : null;
            lines.Add(new MoneyFlowLine(payment.Id, payment.PaidAtUtc, kind,
                payment.Direction == PaymentDirection.Incoming ? "Customer payment" : "Customer refund",
                payment.Reference ?? $"PAY-{payment.Id.ToString()[..8]}", counterparty, payment.Method,
                Money.Round(payment.Amount)));
        }

        // Customer refunds processed directly (return approvals).
        var orderNamesForRefunds = await _db.Orders.AsNoTracking()
            .Where(o => _db.Refunds.Any(r => r.OrderId == o.Id
                && r.ProcessedAtUtc >= lower && r.ProcessedAtUtc < upper))
            .ToDictionaryAsync(o => o.Id, o => o.CustomerName, ct);
        foreach (var refund in await _db.Refunds.AsNoTracking()
                     .Where(r => r.ProcessedAtUtc >= lower && r.ProcessedAtUtc < upper).ToListAsync(ct))
            lines.Add(new MoneyFlowLine(refund.Id, refund.ProcessedAtUtc, "Payment", "Customer refund",
                $"REF-{refund.Id.ToString()[..8]}", orderNamesForRefunds.GetValueOrDefault(refund.OrderId),
                "bank", Money.Round(refund.Amount)));

        // Operating expenses (salaries already book an Expense, so they appear once).
        foreach (var expense in await _db.Expenses.AsNoTracking()
                     .Where(e => e.PaidAtUtc >= lower && e.PaidAtUtc < upper).ToListAsync(ct))
            lines.Add(new MoneyFlowLine(expense.Id, expense.PaidAtUtc, "Payment", "Expense",
                expense.Reference ?? expense.Category, expense.Description, expense.Method,
                Money.Round(expense.Amount)));

        // Supplier settlements in their frozen BDT value.
        var supplierPayments = await _db.SupplierPayments.AsNoTracking()
            .Where(p => p.PaidAtUtc >= lower && p.PaidAtUtc < upper).ToListAsync(ct);
        var supplierIds = supplierPayments.Select(p => p.SupplierId).Distinct().ToList();
        var supplierNames = supplierIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        foreach (var payment in supplierPayments)
            lines.Add(new MoneyFlowLine(payment.Id, payment.PaidAtUtc, "Payment", "Supplier payment",
                payment.Reference ?? $"SUP-{payment.Id.ToString()[..8]}",
                supplierNames.GetValueOrDefault(payment.SupplierId), payment.Method,
                Money.Round(payment.BdtAmount)));

        // Capital introduced and withdrawn.
        foreach (var entry in await _db.CapitalEntries.AsNoTracking()
                     .Where(e => e.OccurredAtUtc >= lower && e.OccurredAtUtc < upper).ToListAsync(ct))
        {
            var withdrawal = entry.Type == CapitalEntryType.Withdrawal;
            lines.Add(new MoneyFlowLine(entry.Id, entry.OccurredAtUtc, withdrawal ? "Payment" : "Receipt",
                withdrawal ? "Capital withdrawal" : "Capital introduced",
                $"CAP-{entry.Id.ToString()[..8]}", entry.Party, entry.Method, Money.Round(entry.Amount)));
        }

        var ordered = lines.OrderByDescending(line => line.AtUtc).ToList();
        var totalReceipts = Money.Round(ordered.Where(l => l.Kind == "Receipt").Sum(l => l.Amount));
        var totalPayments = Money.Round(ordered.Where(l => l.Kind == "Payment").Sum(l => l.Amount));
        return new ReceiptsPaymentsReport(lower, upper.AddDays(-1), totalReceipts, totalPayments,
            Money.Round(totalReceipts - totalPayments),
            ordered.Count(l => l.Kind == "Receipt"), ordered.Count(l => l.Kind == "Payment"), ordered);
    }

    // ---- Revenue / balance statement ----

    public async Task<BalanceStatement> GetBalanceStatementAsync(CancellationToken ct = default)
    {
        var capital = await _fund.GetCapitalSummaryAsync(ct);
        var china = await _due.GetChinaLedgerAsync(null, ct);
        var pendingSalary = Money.Round((await _db.SalaryPayments.AsNoTracking()
            .Where(p => p.Status == SalaryStatus.Pending).ToListAsync(ct))
            .Sum(p => p.Amount));

        var stockValue = capital.StockValue;
        var receivables = capital.MarketDue;
        var cash = capital.CashBalance;
        var bank = capital.BankBalance;
        var supplierPayable = Money.Round(china.TotalBdtOutstanding);
        var assets = new List<BalanceLine>
        {
            new("Stock at batch landed cost", stockValue),
            new("Cash on hand", cash),
            new("Bank / card / mobile", bank),
            new("Customer receivables (market due)", receivables)
        };
        var liabilities = new List<BalanceLine>
        {
            new("Supplier payable (BDT equivalent)", supplierPayable),
            new("Pending salary", pendingSalary)
        };
        var equity = new List<BalanceLine>
        {
            new("Capital invested", capital.TotalInvested),
            new("Retained / net position", Money.Round(assets.Sum(a => a.Amount)
                - liabilities.Sum(l => l.Amount) - capital.TotalInvested))
        };
        var net = Money.Round(assets.Sum(a => a.Amount) - liabilities.Sum(l => l.Amount));

        return new BalanceStatement(stockValue, cash, bank, receivables, supplierPayable,
            pendingSalary, capital.TotalInvested, net, DateTime.UtcNow, assets, liabilities, equity);
    }
}
