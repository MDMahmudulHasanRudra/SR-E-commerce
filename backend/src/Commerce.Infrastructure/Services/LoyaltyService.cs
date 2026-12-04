using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Customers;
using Commerce.Domain.Identity;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

/// <summary>
/// Customer loyalty points. Points are earned when an order is confirmed and
/// redeemed as a discount at checkout; both movements are written to an
/// append-only ledger while <see cref="Customer.LoyaltyPoints"/> holds the
/// denormalised balance. Rates come from <see cref="WorkspaceAutomation"/>.
/// </summary>
public sealed class LoyaltyService
{
    private readonly CommerceDbContext _db;

    public LoyaltyService(CommerceDbContext db) => _db = db;

    /// <summary>Discount value of the redeemed points. Throws when redemption is not possible.</summary>
    public async Task<decimal> RedeemAsync(Guid customerId, int points, Guid? orderId, string reason,
        CancellationToken ct = default)
    {
        if (points <= 0)
            throw new DomainException(DomainErrors.Validation, "Enter the number of points to redeem.");
        var automation = await AutomationAsync(ct);
        if (!automation.LoyaltyRedemptionEnabled)
            throw new DomainException(DomainErrors.Validation, "Loyalty redemption is turned off for this workspace.");

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Customer not found.");
        if (points > customer.LoyaltyPoints)
            throw new DomainException(DomainErrors.Validation,
                $"This customer only has {customer.LoyaltyPoints} point(s).");

        var value = Money.Round(points * automation.LoyaltyPointValue);
        if (value <= 0)
            throw new DomainException(DomainErrors.Validation, "These points are worth less than the minimum amount.");

        customer.LoyaltyPoints -= points;
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            CustomerId = customer.Id,
            Points = -points,
            BalanceAfter = customer.LoyaltyPoints,
            Reason = reason,
            OrderId = orderId
        });
        return value;
    }

    /// <summary>Awards points for a confirmed order. Returns the points earned (0 when disabled).</summary>
    public async Task<int> AwardAsync(Guid customerId, decimal grandTotal, Guid orderId, string orderNumber,
        CancellationToken ct = default)
    {
        var automation = await AutomationAsync(ct);
        if (!automation.LoyaltyEnabled) return 0;

        var earned = (int)Math.Floor(grandTotal * automation.LoyaltyEarnRate);
        if (earned <= 0) return 0;

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && !c.IsDeleted, ct);
        if (customer is null) return 0;

        customer.LoyaltyPoints += earned;
        _db.LoyaltyTransactions.Add(new LoyaltyTransaction
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            CustomerId = customer.Id,
            Points = earned,
            BalanceAfter = customer.LoyaltyPoints,
            Reason = $"Order {orderNumber}",
            OrderId = orderId
        });
        return earned;
    }

    public async Task<IReadOnlyList<LoyaltyTransactionView>> ListLedgerAsync(Guid customerId,
        CancellationToken ct = default) =>
        await _db.LoyaltyTransactions.AsNoTracking()
            .Where(t => t.CustomerId == customerId)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(200)
            .Select(t => new LoyaltyTransactionView(t.Id, t.Points, t.BalanceAfter, t.Reason, t.OrderId,
                t.CreatedAtUtc))
            .ToListAsync(ct);

    /// <summary>Workspace settings, falling back to entity defaults when never configured.</summary>
    private async Task<WorkspaceAutomation> AutomationAsync(CancellationToken ct) =>
        await _db.Automations.AsNoTracking()
            .FirstOrDefaultAsync(a => a.WorkspaceId == _db.CurrentWorkspaceId, ct)
        ?? new WorkspaceAutomation();
}
