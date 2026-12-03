using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Ledger;
using Commerce.Domain.Orders;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record ExchangeRateInput(string FromCurrency, string ToCurrency, decimal Rate,
    DateTime? EffectiveDate, bool IsDefault, string? Note);
public sealed record ExchangeRateView(Guid Id, string FromCurrency, string ToCurrency, decimal Rate,
    DateTime EffectiveDate, bool IsDefault, string? Note);

public sealed record AccountHeadInput(AccountHeadType Type, string Name, string? Code, bool IsActive);
public sealed record AccountHeadView(Guid Id, AccountHeadType Type, string Name, string? Code,
    bool IsSystem, bool IsActive);

public sealed record ApprovalView(Guid Id, string Type, string TargetId, string Summary,
    ApprovalStatus Status, Guid? RequestedByUserId, Guid? DecidedByUserId, string? DecisionNote,
    DateTime CreatedAtUtc, DateTime? DecidedAtUtc);

public sealed record RolePermissionInput(UserRole Role, string Module, bool CanView, bool CanAdd,
    bool CanEdit, bool CanApprove, bool CanExport, bool CanDelete);
public sealed record RolePermissionView(Guid Id, UserRole Role, string Module, bool CanView, bool CanAdd,
    bool CanEdit, bool CanApprove, bool CanExport, bool CanDelete);

public sealed class LedgerService
{
    private readonly CommerceDbContext _db;
    private readonly AuditService _audit;
    private readonly ITenantContext _tenant;
    private readonly OrderService _orders;
    private readonly ReconciliationService _reconciliation;

    public LedgerService(CommerceDbContext db, AuditService audit, ITenantContext tenant,
        OrderService orders, ReconciliationService reconciliation)
    {
        _db = db;
        _audit = audit;
        _tenant = tenant;
        _orders = orders;
        _reconciliation = reconciliation;
    }

    // ---- Exchange rates ----

    public async Task<IReadOnlyList<ExchangeRateView>> ListExchangeRatesAsync(CancellationToken ct = default)
    {
        var rows = await _db.ExchangeRates.AsNoTracking()
            .OrderByDescending(r => r.IsDefault).ThenByDescending(r => r.EffectiveDate).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<ExchangeRateView> CreateExchangeRateAsync(ExchangeRateInput input, CancellationToken ct = default)
    {
        if (input.Rate <= 0)
            throw new DomainException(DomainErrors.Validation, "Exchange rate must be greater than zero.");
        var from = input.FromCurrency.Trim().ToUpperInvariant();
        var to = input.ToCurrency.Trim().ToUpperInvariant();
        if (from == to)
            throw new DomainException(DomainErrors.Validation, "From and to currencies must differ.");

        if (input.IsDefault)
            foreach (var r in await _db.ExchangeRates.Where(r => r.FromCurrency == from && r.ToCurrency == to).ToListAsync(ct))
                r.IsDefault = false;

        var rate = new ExchangeRate
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            FromCurrency = from,
            ToCurrency = to,
            Rate = input.Rate,
            EffectiveDate = input.EffectiveDate ?? DateTime.UtcNow,
            IsDefault = input.IsDefault || !await _db.ExchangeRates.AnyAsync(r => r.FromCurrency == from && r.ToCurrency == to, ct),
            Note = input.Note?.Trim()
        };
        _db.ExchangeRates.Add(rate);
        _audit.Record("exchange_rate.created", "ExchangeRate", rate.Id.ToString(), $"{from}->{to} @ {rate.Rate}");
        await _db.SaveChangesAsync(ct);
        return ToView(rate);
    }

    public async Task DeleteExchangeRateAsync(Guid id, CancellationToken ct = default)
    {
        var rate = await _db.ExchangeRates.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Exchange rate not found.");
        _db.ExchangeRates.Remove(rate);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Returns the default rate for a pair, or the latest, or 1 when same currency.</summary>
    public Task<decimal> GetRateAsync(string from, string to, CancellationToken ct = default)
        => LookupRateAsync(_db, from, to, ct);

    /// <summary>Static lookup so services that sit below the ledger (landed cost)
    /// can resolve a rate without a dependency cycle.</summary>
    public static async Task<decimal> LookupRateAsync(CommerceDbContext db, string from, string to,
        CancellationToken ct = default)
    {
        from = from.Trim().ToUpperInvariant();
        to = to.Trim().ToUpperInvariant();
        if (from == to) return 1m;
        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.FromCurrency == from && r.ToCurrency == to)
            .OrderByDescending(r => r.IsDefault).ThenByDescending(r => r.EffectiveDate)
            .FirstOrDefaultAsync(ct);
        return rate?.Rate ?? 1m;
    }

    // ---- Account heads ----

    public async Task<IReadOnlyList<AccountHeadView>> ListAccountHeadsAsync(CancellationToken ct = default)
    {
        var rows = await _db.AccountHeads.AsNoTracking().OrderBy(h => h.Type).ThenBy(h => h.Name).ToListAsync(ct);
        return rows.Select(h => new AccountHeadView(h.Id, h.Type, h.Name, h.Code, h.IsSystem, h.IsActive)).ToList();
    }

    public async Task<AccountHeadView> CreateAccountHeadAsync(AccountHeadInput input, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new DomainException(DomainErrors.Validation, "Account head name is required.");
        var head = new AccountHead
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Type = input.Type,
            Name = input.Name.Trim(),
            Code = input.Code?.Trim(),
            IsActive = input.IsActive
        };
        _db.AccountHeads.Add(head);
        _audit.Record("account_head.created", "AccountHead", head.Id.ToString(), head.Name);
        await _db.SaveChangesAsync(ct);
        return new AccountHeadView(head.Id, head.Type, head.Name, head.Code, head.IsSystem, head.IsActive);
    }

    public async Task UpdateAccountHeadAsync(Guid id, AccountHeadInput input, CancellationToken ct = default)
    {
        var head = await _db.AccountHeads.FirstOrDefaultAsync(h => h.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Account head not found.");
        if (string.IsNullOrWhiteSpace(input.Name))
            throw new DomainException(DomainErrors.Validation, "Account head name is required.");
        head.Type = input.Type;
        head.Name = input.Name.Trim();
        head.Code = input.Code?.Trim();
        head.IsActive = input.IsActive;
        await _db.SaveChangesAsync(ct);
    }

    public async Task DeleteAccountHeadAsync(Guid id, CancellationToken ct = default)
    {
        var head = await _db.AccountHeads.FirstOrDefaultAsync(h => h.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Account head not found.");
        if (head.IsSystem)
            throw new DomainException(DomainErrors.Conflict, "System account heads cannot be deleted.");
        _db.AccountHeads.Remove(head);
        await _db.SaveChangesAsync(ct);
    }

    // ---- Approvals ----

    public async Task<IReadOnlyList<ApprovalView>> ListApprovalsAsync(ApprovalStatus? status, CancellationToken ct = default)
    {
        var query = _db.ApprovalRequests.AsNoTracking().AsQueryable();
        if (status is not null) query = query.Where(a => a.Status == status);
        var rows = await query.OrderByDescending(a => a.CreatedAtUtc).Take(200).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<ApprovalView> CreateApprovalAsync(string type, string targetId, string summary, CancellationToken ct = default)
    {
        var req = new ApprovalRequest
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Type = type,
            TargetId = targetId,
            Summary = summary,
            Status = ApprovalStatus.Pending
        };
        _db.ApprovalRequests.Add(req);
        _audit.Record("approval.requested", "ApprovalRequest", req.Id.ToString(), $"{type}:{targetId}");
        await _db.SaveChangesAsync(ct);
        return ToView(req);
    }

    public async Task<ApprovalView> DecideApprovalAsync(Guid id, ApprovalStatus status, string? note, CancellationToken ct = default)
    {
        var req = await _db.ApprovalRequests.FirstOrDefaultAsync(a => a.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Approval request not found.");
        if (req.Status != ApprovalStatus.Pending)
            throw new DomainException(DomainErrors.InvalidState, "This request has already been decided.");
        if (status == ApprovalStatus.Pending)
            throw new DomainException(DomainErrors.Validation, "Choose approved or rejected.");

        // A decision must apply the action it approves, not just change a badge.
        if (req.Type == "order.return" && Guid.TryParse(req.TargetId, out var returnId))
        {
            var ret = await _db.OrderReturns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == returnId, ct);
            if (ret is not null && ret.Status == ReturnStatus.Requested)
            {
                // ProcessReturnAsync updates the shared approval row itself.
                await _orders.ProcessReturnAsync(ret.OrderId, ret.Id, status == ApprovalStatus.Approved, ct);
                return ToView(await _db.ApprovalRequests.AsNoTracking().FirstAsync(a => a.Id == id, ct));
            }
        }
        else if (req.Type == "stock.reconciliation" && Guid.TryParse(req.TargetId, out var reconId))
        {
            var recon = await _db.StockReconciliations.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == reconId, ct);
            if (recon is not null && recon.Status == ReconciliationStatus.Submitted)
            {
                // DecideAsync updates the shared approval row itself.
                await _reconciliation.DecideAsync(recon.Id, status, note, ct);
                return ToView(await _db.ApprovalRequests.AsNoTracking().FirstAsync(a => a.Id == id, ct));
            }
        }

        req.Status = status;
        req.DecisionNote = note?.Trim();
        req.DecidedAtUtc = DateTime.UtcNow;
        req.DecidedByUserId = _tenant.UserId;
        _audit.Record($"approval.{status.ToString().ToLowerInvariant()}", "ApprovalRequest", req.Id.ToString(), note);
        await _db.SaveChangesAsync(ct);
        return ToView(req);
    }

    // ---- Role permissions ----

    public async Task<IReadOnlyList<RolePermissionView>> ListRolePermissionsAsync(CancellationToken ct = default)
    {
        var rows = await _db.RolePermissions.AsNoTracking().OrderBy(r => r.Role).ThenBy(r => r.Module).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<RolePermissionView> UpsertRolePermissionAsync(RolePermissionInput input, CancellationToken ct = default)
    {
        var module = input.Module.Trim();
        if (string.IsNullOrWhiteSpace(module))
            throw new DomainException(DomainErrors.Validation, "Module is required.");
        var existing = await _db.RolePermissions
            .FirstOrDefaultAsync(r => r.Role == input.Role && r.Module == module, ct);
        if (existing is null)
        {
            existing = new RolePermission
            {
                TenantId = _db.CurrentTenantId,
                WorkspaceId = _db.CurrentWorkspaceId,
                Role = input.Role,
                Module = module
            };
            _db.RolePermissions.Add(existing);
        }
        existing.CanView = input.CanView;
        existing.CanAdd = input.CanAdd;
        existing.CanEdit = input.CanEdit;
        existing.CanApprove = input.CanApprove;
        existing.CanExport = input.CanExport;
        existing.CanDelete = input.CanDelete;
        _audit.Record("role_permission.updated", "RolePermission", existing.Id.ToString(), $"{input.Role}:{module}");
        await _db.SaveChangesAsync(ct);
        return ToView(existing);
    }

    private static ExchangeRateView ToView(ExchangeRate r) =>
        new(r.Id, r.FromCurrency, r.ToCurrency, r.Rate, r.EffectiveDate, r.IsDefault, r.Note);

    private static ApprovalView ToView(ApprovalRequest a) =>
        new(a.Id, a.Type, a.TargetId, a.Summary, a.Status, a.RequestedByUserId, a.DecidedByUserId,
            a.DecisionNote, a.CreatedAtUtc, a.DecidedAtUtc);

    private static RolePermissionView ToView(RolePermission r) =>
        new(r.Id, r.Role, r.Module, r.CanView, r.CanAdd, r.CanEdit, r.CanApprove, r.CanExport, r.CanDelete);
}