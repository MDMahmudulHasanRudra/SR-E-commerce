using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Ledger;
using Commerce.Domain.Payments;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record CapitalEntryView(Guid Id, CapitalEntryType Type, decimal Amount, string Method,
    string? Party, DateTime OccurredAtUtc, string? Note);

public sealed record CapitalEntryInput(CapitalEntryType Type, decimal Amount, string Method,
    string? Party, DateTime? OccurredAtUtc, string? Note);

public sealed record FundTransferView(Guid Id, string FromAccount, string ToAccount, decimal Amount,
    string CurrencyCode, decimal FxRate, decimal BdtAmount, DateTime TransferredAtUtc,
    string? Reference, string? Note);

public sealed record FundTransferInput(Guid FromAccountHeadId, Guid ToAccountHeadId, decimal Amount,
    string? CurrencyCode, decimal? FxRate, DateTime? TransferredAtUtc, string? Reference, string? Note);

/// <summary>Spec §15 dashboard: invested capital vs where it sits right now.</summary>
public sealed record CapitalSummary(decimal OpeningCapital, decimal AdditionalCapital,
    decimal TotalWithdrawn, decimal TotalInvested, decimal StockValue, decimal MarketDue,
    decimal CashBalance, decimal BankBalance, int EntryCount);

/// <summary>
/// Capital entries, fund transfers between account heads and the capital & fund
/// dashboard (spec §10, §15). Cash/bank balances are derived from every money
/// movement in the workspace: capital, receipts, payments, expenses, supplier
/// payments and transfers — so the numbers stay tied to the same records.
/// </summary>
public sealed class FundService
{
    private readonly CommerceDbContext _db;
    private readonly LedgerService _ledger;
    private readonly DueService _due;
    private readonly AuditService _audit;

    public FundService(CommerceDbContext db, LedgerService ledger, DueService due, AuditService audit)
    {
        _db = db;
        _ledger = ledger;
        _due = due;
        _audit = audit;
    }

    // ---- Capital entries ----

    public async Task<IReadOnlyList<CapitalEntryView>> ListCapitalEntriesAsync(CancellationToken ct = default)
    {
        var entries = await _db.CapitalEntries.AsNoTracking()
            .OrderByDescending(e => e.OccurredAtUtc).Take(200).ToListAsync(ct);
        return entries.Select(ToView).ToList();
    }

    public async Task<CapitalEntryView> CreateCapitalEntryAsync(CapitalEntryInput input,
        CancellationToken ct = default)
    {
        if (input.Amount <= 0)
            throw new DomainException(DomainErrors.Validation, "Amount must be greater than zero.");
        var method = string.IsNullOrWhiteSpace(input.Method)
            ? "bank" : input.Method.Trim().ToLowerInvariant();
        if (method is not ("cash" or "bank"))
            throw new DomainException(DomainErrors.Validation, "Method must be cash or bank.");

        var entry = new CapitalEntry
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Type = input.Type,
            Amount = Money.Round(input.Amount),
            Method = method,
            Party = input.Party?.Trim(),
            OccurredAtUtc = input.OccurredAtUtc ?? DateTime.UtcNow,
            Note = input.Note?.Trim()
        };
        _db.CapitalEntries.Add(entry);
        _audit.Record("capital.entry_created", "CapitalEntry", entry.Id.ToString(),
            $"{entry.Type} {entry.Amount:0.00} {method}");
        await _db.SaveChangesAsync(ct);
        return ToView(entry);
    }

    public async Task DeleteCapitalEntryAsync(Guid id, CancellationToken ct = default)
    {
        var entry = await _db.CapitalEntries.FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Capital entry not found.");
        _db.CapitalEntries.Remove(entry);
        _audit.Record("capital.entry_deleted", "CapitalEntry", id.ToString(), entry.Type.ToString());
        await _db.SaveChangesAsync(ct);
    }

    // ---- Fund transfers ----

    public async Task<IReadOnlyList<FundTransferView>> ListFundTransfersAsync(CancellationToken ct = default)
    {
        var transfers = await _db.FundTransfers.AsNoTracking()
            .OrderByDescending(t => t.TransferredAtUtc).Take(200).ToListAsync(ct);
        var headIds = transfers.Select(t => t.FromAccountHeadId)
            .Concat(transfers.Select(t => t.ToAccountHeadId)).Distinct().ToList();
        var heads = await _db.AccountHeads.AsNoTracking()
            .Where(h => headIds.Contains(h.Id))
            .ToDictionaryAsync(h => h.Id, h => h.Name, ct);
        return transfers.Select(t => new FundTransferView(t.Id,
            heads.GetValueOrDefault(t.FromAccountHeadId, "Unknown"),
            heads.GetValueOrDefault(t.ToAccountHeadId, "Unknown"),
            t.Amount, t.CurrencyCode, t.FxRate, t.BdtAmount, t.TransferredAtUtc,
            t.Reference, t.Note)).ToList();
    }

    public async Task<FundTransferView> CreateFundTransferAsync(FundTransferInput input,
        CancellationToken ct = default)
    {
        if (input.Amount <= 0)
            throw new DomainException(DomainErrors.Validation, "Transfer amount must be greater than zero.");
        if (input.FromAccountHeadId == input.ToAccountHeadId)
            throw new DomainException(DomainErrors.Validation,
                "Choose two different account heads to transfer between.");

        var from = await _db.AccountHeads.AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == input.FromAccountHeadId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Source account head not found.");
        var to = await _db.AccountHeads.AsNoTracking()
            .FirstOrDefaultAsync(h => h.Id == input.ToAccountHeadId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Destination account head not found.");
        if (from.Type is not (AccountHeadType.Cash or AccountHeadType.Bank)
            || to.Type is not (AccountHeadType.Cash or AccountHeadType.Bank))
            throw new DomainException(DomainErrors.Validation,
                "Transfers are only allowed between cash and bank account heads.");

        var workspace = await _db.Workspaces.AsNoTracking()
            .FirstAsync(w => w.Id == _db.CurrentWorkspaceId, ct);
        var currency = string.IsNullOrWhiteSpace(input.CurrencyCode)
            ? workspace.CurrencyCode : input.CurrencyCode!.Trim().ToUpperInvariant();
        var fx = input.FxRate is > 0 ? input.FxRate.Value
            : currency == workspace.CurrencyCode ? 1m
            : await _ledger.GetRateAsync(currency, workspace.CurrencyCode, ct);

        var transfer = new FundTransfer
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            FromAccountHeadId = from.Id,
            ToAccountHeadId = to.Id,
            Amount = Money.Round(input.Amount),
            CurrencyCode = currency,
            FxRate = fx,
            BdtAmount = Money.Round(input.Amount * fx),
            TransferredAtUtc = input.TransferredAtUtc ?? DateTime.UtcNow,
            Reference = input.Reference?.Trim(),
            Note = input.Note?.Trim()
        };
        _db.FundTransfers.Add(transfer);
        _audit.Record("fund.transferred", "FundTransfer", transfer.Id.ToString(),
            $"{from.Name} → {to.Name} {transfer.Amount:0.00} {currency}");
        await _db.SaveChangesAsync(ct);
        return new FundTransferView(transfer.Id, from.Name, to.Name, transfer.Amount,
            transfer.CurrencyCode, transfer.FxRate, transfer.BdtAmount, transfer.TransferredAtUtc,
            transfer.Reference, transfer.Note);
    }

    // ---- Capital & fund dashboard ----

    public async Task<CapitalSummary> GetCapitalSummaryAsync(CancellationToken ct = default)
    {
        var entries = await _db.CapitalEntries.AsNoTracking().ToListAsync(ct);
        var opening = entries.Where(e => e.Type == CapitalEntryType.OpeningCapital).Sum(e => e.Amount);
        var additional = entries.Where(e => e.Type == CapitalEntryType.AdditionalCapital).Sum(e => e.Amount);
        var withdrawn = entries.Where(e => e.Type == CapitalEntryType.Withdrawal).Sum(e => e.Amount);

        // Stock value at frozen landed cost (never a current market price).
        var batches = await _db.Batches.AsNoTracking().ToListAsync(ct);
        var stockValue = batches.Sum(b => (decimal)(b.QuantityReceived - b.QuantitySold - b.QuantityAdjusted)
            * b.LandedCostPerUnit);

        var marketDue = (await _due.GetMarketDueAsync(null, ct)).TotalOutstanding;
        var (cash, bank) = await ComputeCashBankAsync(ct);

        return new CapitalSummary(Money.Round(opening), Money.Round(additional),
            Money.Round(withdrawn), Money.Round(opening + additional - withdrawn),
            Money.Round(stockValue), marketDue, cash, bank, entries.Count);
    }

    /// <summary>Live cash & bank balances across every money movement. Card/MFS
    /// settlements land in the bank, so they count toward the bank balance.</summary>
    private async Task<(decimal Cash, decimal Bank)> ComputeCashBankAsync(CancellationToken ct)
    {
        var buckets = new Dictionary<string, decimal>
        {
            ["cash"] = 0m, ["bank"] = 0m, ["card"] = 0m, ["mfs"] = 0m
        };

        void Add(string? method, decimal amount)
        {
            var key = string.IsNullOrWhiteSpace(method) ? "bank" : method.Trim().ToLowerInvariant();
            if (!buckets.ContainsKey(key)) buckets[key] = 0m;
            buckets[key] += amount;
        }

        foreach (var e in await _db.CapitalEntries.AsNoTracking().ToListAsync(ct))
            Add(e.Method, e.Type == CapitalEntryType.Withdrawal ? -e.Amount : e.Amount);

        foreach (var p in await _db.Payments.AsNoTracking()
                .Where(p => p.Status == PaymentRecordStatus.Completed).ToListAsync(ct))
            Add(p.Method, p.Direction == PaymentDirection.Incoming ? p.Amount : -p.Amount);

        foreach (var e in await _db.Expenses.AsNoTracking().ToListAsync(ct))
            Add(e.Method, -e.Amount);

        foreach (var p in await _db.SupplierPayments.AsNoTracking().ToListAsync(ct))
            Add(p.Method, -p.Amount);

        // Transfers move money between the cash and bank buckets.
        var headIds = await _db.FundTransfers.AsNoTracking()
            .Select(t => new { t.FromAccountHeadId, t.ToAccountHeadId, t.BdtAmount })
            .ToListAsync(ct);
        if (headIds.Count > 0)
        {
            var allIds = headIds.Select(t => t.FromAccountHeadId)
                .Concat(headIds.Select(t => t.ToAccountHeadId)).Distinct().ToList();
            var heads = await _db.AccountHeads.AsNoTracking()
                .Where(h => allIds.Contains(h.Id))
                .ToDictionaryAsync(h => h.Id, h => h.Type, ct);
            foreach (var t in headIds)
            {
                if (heads.GetValueOrDefault(t.FromAccountHeadId) == AccountHeadType.Cash)
                    buckets["cash"] -= t.BdtAmount;
                else if (heads.GetValueOrDefault(t.FromAccountHeadId) == AccountHeadType.Bank)
                    buckets["bank"] -= t.BdtAmount;

                if (heads.GetValueOrDefault(t.ToAccountHeadId) == AccountHeadType.Cash)
                    buckets["cash"] += t.BdtAmount;
                else if (heads.GetValueOrDefault(t.ToAccountHeadId) == AccountHeadType.Bank)
                    buckets["bank"] += t.BdtAmount;
            }
        }

        var cash = buckets["cash"];
        var bank = buckets["bank"] + buckets["card"] + buckets["mfs"];
        return (Money.Round(cash), Money.Round(bank));
    }

    private static CapitalEntryView ToView(CapitalEntry e) =>
        new(e.Id, e.Type, e.Amount, e.Method, e.Party, e.OccurredAtUtc, e.Note);
}
