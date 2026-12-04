using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Customers;
using Commerce.Domain.Payments;
using Commerce.Domain.Orders;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Commerce.Infrastructure.Options;

namespace Commerce.Infrastructure.Services;

public sealed record GiftCardInput(decimal InitialBalance, Guid? CustomerId, DateTime? ExpiresAtUtc, string? Note);
public sealed record GiftCardTransactionView(Guid Id, string Type, decimal Amount, decimal BalanceAfter,
    Guid? OrderId, string? Note, DateTime CreatedAtUtc);
public sealed record GiftCardView(Guid Id, string Code, decimal InitialBalance, decimal Balance,
    Guid? CustomerId, string? CustomerName, DateTime? ExpiresAtUtc, GiftCardStatus Status, string? Note,
    DateTime CreatedAtUtc, IReadOnlyList<GiftCardTransactionView> Transactions);
public sealed record UpdateGiftCardStatusInput(GiftCardStatus Status);
public sealed record LoyaltyTransactionView(Guid Id, int Points, int BalanceAfter, string Reason,
    Guid? OrderId, DateTime CreatedAtUtc);

/// <summary>
/// Stored-value gift cards. A card is redeemed as a payment tender against an
/// order, so the money shows up in finance, payment status and reports like any
/// other collection.
/// </summary>
public sealed class GiftCardService
{
    private const string RedemptionsAreClosed = "This gift card can no longer be used.";
    private static readonly char[] CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();

    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly AuditService _audit;
    private readonly OutboxService _outbox;

    public GiftCardService(CommerceDbContext db, ITenantContext tenant, AuditService audit, OutboxService outbox)
    {
        _db = db;
        _tenant = tenant;
        _audit = audit;
        _outbox = outbox;
    }

    public async Task<PagedResult<GiftCardView>> ListAsync(string? search, GiftCardStatus? status,
        Guid? customerId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = _db.GiftCards.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(g => g.Code.ToLower().Contains(term)
                || (g.Note != null && g.Note.ToLower().Contains(term)));
        }
        if (status is not null) query = query.Where(g => g.Status == status);
        if (customerId is not null) query = query.Where(g => g.CustomerId == customerId);

        var total = await query.CountAsync(ct);
        var cards = await query.OrderByDescending(g => g.CreatedAtUtc)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var views = await BuildViewsAsync(cards, includeTransactions: false, ct);
        return new PagedResult<GiftCardView>(views, page, pageSize, total);
    }

    public async Task<GiftCardView> GetAsync(Guid id, CancellationToken ct = default)
    {
        var card = await _db.GiftCards.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Gift card not found.");
        return (await BuildViewsAsync([card], includeTransactions: true, ct))[0];
    }

    public async Task<GiftCardView> CreateAsync(GiftCardInput input, CancellationToken ct = default)
    {
        if (input.InitialBalance <= 0)
            throw new DomainException(DomainErrors.Validation, "Opening balance must be greater than zero.");
        if (input.CustomerId is not null &&
            !await _db.Customers.AnyAsync(c => c.Id == input.CustomerId && !c.IsDeleted, ct))
            throw new DomainException(DomainErrors.NotFound, "Customer not found.");
        if (input.ExpiresAtUtc is not null && input.ExpiresAtUtc <= DateTime.UtcNow)
            throw new DomainException(DomainErrors.Validation, "Expiry must be in the future.");

        var card = new GiftCard
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            Code = await NextCodeAsync(ct),
            InitialBalance = Money.Round(input.InitialBalance),
            Balance = Money.Round(input.InitialBalance),
            CustomerId = input.CustomerId,
            ExpiresAtUtc = input.ExpiresAtUtc,
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            IssuedByUserId = _tenant.UserId
        };
        _db.GiftCards.Add(card);
        _db.GiftCardTransactions.Add(new GiftCardTransaction
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            GiftCardId = card.Id,
            Type = "issue",
            Amount = card.Balance,
            BalanceAfter = card.Balance,
            Note = "Issued"
        });

        _audit.Record("giftcard.issued", "GiftCard", card.Id.ToString(), $"{card.Code} · {card.Balance:0.00}");
        await _db.SaveChangesAsync(ct);
        return await GetAsync(card.Id, ct);
    }

    public async Task<GiftCardView> UpdateStatusAsync(Guid id, UpdateGiftCardStatusInput input,
        CancellationToken ct = default)
    {
        var card = await _db.GiftCards.FirstOrDefaultAsync(g => g.Id == id, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Gift card not found.");
        if (input.Status == GiftCardStatus.Exhausted)
            throw new DomainException(DomainErrors.Validation,
                "The exhausted state is derived from the balance; it cannot be set directly.");
        card.Status = input.Status;
        _audit.Record("giftcard.status", "GiftCard", card.Id.ToString(), input.Status.ToString());
        await _db.SaveChangesAsync(ct);
        return await GetAsync(card.Id, ct);
    }

    /// <summary>
    /// Applies as much of the card's balance as the order still needs, records the
    /// payment and the card movement, and updates the order's payment status.
    /// The order may not be persisted yet — everything is written in the caller's
    /// transaction.
    /// </summary>
    public async Task<decimal> RedeemAsync(Order order, string code, Guid? orderCustomerId,
        CancellationToken ct = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        var card = await _db.GiftCards.FirstOrDefaultAsync(g => g.Code == normalized, ct)
            ?? throw new DomainException(DomainErrors.Validation, RedemptionsAreClosed);
        if (!card.IsRedeemableAt(DateTime.UtcNow))
            throw new DomainException(DomainErrors.Conflict,
                card.Status != GiftCardStatus.Active ? RedemptionsAreClosed
                : card.Balance <= 0 ? "This gift card has no balance left."
                : "This gift card has expired.");
        if (card.CustomerId is not null && card.CustomerId != orderCustomerId)
            throw new DomainException(DomainErrors.Validation, "This gift card belongs to another customer.");

        var outstanding = order.GrandTotal - order.PaidTotal;
        if (outstanding <= 0)
            throw new DomainException(DomainErrors.Validation, "This order is already paid in full.");

        var applied = Money.Round(Math.Min(card.Balance, outstanding));
        if (applied <= 0)
            throw new DomainException(DomainErrors.Validation, RedemptionsAreClosed);

        card.Balance = Money.Round(card.Balance - applied);
        if (card.Balance <= 0) card.Status = GiftCardStatus.Exhausted;

        _db.GiftCardTransactions.Add(new GiftCardTransaction
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            GiftCardId = card.Id,
            Type = "redeem",
            Amount = -applied,
            BalanceAfter = card.Balance,
            OrderId = order.Id,
            Note = $"Redeemed on {order.OrderNumber}"
        });

        var payment = new Payment
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            OrderId = order.Id,
            CustomerId = orderCustomerId,
            Direction = PaymentDirection.Incoming,
            Method = "giftcard",
            Amount = applied,
            CurrencyCode = order.CurrencyCode,
            Status = PaymentRecordStatus.Completed,
            Reference = card.Code,
            Notes = "Gift card redemption"
        };
        _db.Payments.Add(payment);

        order.PaidTotal = Money.Round(order.PaidTotal + applied);
        order.PaymentStatus = order.PaidTotal + 0.01m >= order.GrandTotal
            ? OrderPaymentStatus.Paid
            : OrderPaymentStatus.Partial;

        _db.OrderEvents.Add(new OrderEvent
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            OrderId = order.Id,
            Type = "payment",
            Message = $"Gift card {card.Code} applied ({applied:0.00} {order.CurrencyCode})",
            UserId = _tenant.UserId
        });
        _outbox.Enqueue("commerce.payment.recorded", payment.Id.ToString(), new
        {
            paymentId = payment.Id,
            orderId = order.Id,
            orderNumber = order.OrderNumber,
            amount = payment.Amount,
            currency = payment.CurrencyCode,
            method = payment.Method,
            status = "COMPLETED"
        });
        _audit.Record("giftcard.redeemed", "GiftCard", card.Id.ToString(),
            $"{card.Code} · {applied:0.00} on {order.OrderNumber}");

        await _db.SaveChangesAsync(ct);
        return applied;
    }

    private async Task<string> NextCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var segments = new string[3];
            for (var i = 0; i < segments.Length; i++)
            {
                var buffer = new char[4];
                for (var j = 0; j < buffer.Length; j++)
                    buffer[j] = CodeAlphabet[Random.Shared.Next(CodeAlphabet.Length)];
                segments[i] = new string(buffer);
            }
            var code = $"GC-{string.Join('-', segments)}";
            if (!await _db.GiftCards.IgnoreQueryFilters()
                    .AnyAsync(g => g.TenantId == _db.CurrentTenantId && g.Code == code, ct))
                return code;
        }
        throw new DomainException(DomainErrors.Conflict, "Could not allocate a gift card code; try again.");
    }

    private async Task<IReadOnlyList<GiftCardView>> BuildViewsAsync(List<GiftCard> cards,
        bool includeTransactions, CancellationToken ct)
    {
        var customerIds = cards.Where(c => c.CustomerId != null).Select(c => c.CustomerId!.Value)
            .Distinct().ToList();
        var customers = customerIds.Count == 0
            ? []
            : await _db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToListAsync(ct);

        var transactions = includeTransactions && cards.Count > 0
            ? await _db.GiftCardTransactions.AsNoTracking()
                .Where(t => cards.Select(c => c.Id).Contains(t.GiftCardId))
                .OrderByDescending(t => t.CreatedAtUtc).ToListAsync(ct)
            : [];

        return cards.Select(card => new GiftCardView(card.Id, card.Code, card.InitialBalance, card.Balance,
            card.CustomerId,
            card.CustomerId is null ? null : customers.FirstOrDefault(c => c.Id == card.CustomerId)?.DisplayName,
            card.ExpiresAtUtc, card.Status, card.Note, card.CreatedAtUtc,
            transactions.Where(t => t.GiftCardId == card.Id)
                .Select(t => new GiftCardTransactionView(t.Id, t.Type, t.Amount, t.BalanceAfter, t.OrderId,
                    t.Note, t.CreatedAtUtc)).ToList())).ToList();
    }
}
