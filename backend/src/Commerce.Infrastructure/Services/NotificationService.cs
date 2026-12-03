using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Notifications;
using Commerce.Domain.Orders;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Infrastructure.Services;

public sealed record NotificationView(Guid Id, string Kind, string Title, string? Body, string? Link,
    bool IsRead, DateTime CreatedAtUtc, DateTime? ReadAtUtc);
public sealed record NotificationFeed(int UnreadCount, IReadOnlyList<NotificationView> Items);

/// <summary>
/// Per-user in-app inbox. Alerts are generated on demand from workspace state and
/// deduplicated per user per day, so polling never creates duplicates.
/// </summary>
public sealed class NotificationService
{
    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;

    public NotificationService(CommerceDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<NotificationFeed> ListAsync(bool unreadOnly, int take, CancellationToken ct = default)
    {
        var userId = RequireUser();
        var query = _db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (unreadOnly) query = query.Where(n => !n.IsRead);
        var items = await query.OrderByDescending(n => n.CreatedAtUtc)
            .Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
        var unread = await _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
        return new NotificationFeed(unread, items.Select(ToView).ToList());
    }

    public Task<int> UnreadCountAsync(CancellationToken ct = default)
    {
        var userId = RequireUser();
        return _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct = default)
    {
        var userId = RequireUser();
        var notification = await _db.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct)
            ?? throw new DomainException(DomainErrors.NotFound, "Notification not found.");
        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct = default)
    {
        var userId = RequireUser();
        var now = DateTime.UtcNow;
        return await _db.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.IsRead, true)
                .SetProperty(n => n.ReadAtUtc, now), ct);
    }

    /// <summary>Recomputes the workspace signals that back the bell. Safe to call repeatedly.</summary>
    public async Task<int> RefreshAsync(CancellationToken ct = default)
    {
        var userId = _tenant.UserId;
        if (userId is null) return 0;

        var day = DateTime.UtcNow.ToString("yyyyMMdd");
        var created = 0;

        var lowStock = await _db.StockItems.AsNoTracking()
            .Where(s => s.ReorderPoint > 0 && s.QuantityOnHand - s.QuantityReserved <= s.ReorderPoint)
            .Select(s => s.VariantId).Distinct().CountAsync(ct);
        if (lowStock > 0)
            created += await UpsertAsync(userId.Value, "warning",
                $"{lowStock} variant(s) at or below the reorder point",
                "Create a draft purchase order from the low-stock list in Purchasing.",
                "/purchasing", $"low-stock:{day}", ct);

        var pending = await _db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.Pending, ct);
        if (pending > 0)
            created += await UpsertAsync(userId.Value, "info",
                $"{pending} order(s) awaiting confirmation",
                "Confirm pending orders to reserve stock and issue invoices.",
                "/orders?status=Pending", $"pending-orders:{day}", ct);

        var unpaid = await _db.Orders.AsNoTracking().CountAsync(o =>
            o.PaymentStatus == OrderPaymentStatus.Unpaid &&
            o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded, ct);
        if (unpaid > 0)
            created += await UpsertAsync(userId.Value, "warning",
                $"{unpaid} unpaid order(s)",
                "Follow up on outstanding balances.",
                "/orders?paymentStatus=Unpaid", $"unpaid-orders:{day}", ct);

        var since = DateTime.UtcNow.AddDays(-1);
        var failed = await _db.DeliveryLogs.AsNoTracking()
            .CountAsync(d => !d.Success && d.CreatedAtUtc >= since, ct);
        if (failed > 0)
            created += await UpsertAsync(userId.Value, "error",
                $"{failed} webhook delivery failure(s) in the last 24 hours",
                "Review failed deliveries under Integration and retry them.",
                "/integration", $"webhook-failures:{day}", ct);

        if (created > 0) await _db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>Fan-out used by business flows such as a newly placed order.</summary>
    public async Task NotifyWorkspaceAsync(string kind, string title, string? body, string? link,
        string dedupeKey, CancellationToken ct = default)
    {
        var userIds = await _db.Memberships.AsNoTracking()
            .Where(m => m.IsActive)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(ct);
        foreach (var userId in userIds)
            await UpsertAsync(userId, kind, title, body, link, $"{dedupeKey}:{userId}", ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<int> UpsertAsync(Guid userId, string kind, string title, string? body, string? link,
        string dedupeKey, CancellationToken ct)
    {
        var exists = await _db.Notifications.AnyAsync(n =>
            n.UserId == userId && n.DedupeKey == dedupeKey, ct);
        if (exists) return 0;

        _db.Notifications.Add(new Notification
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            UserId = userId,
            Kind = kind,
            Title = title,
            Body = body,
            Link = link,
            DedupeKey = dedupeKey
        });
        return 1;
    }

    private Guid RequireUser() => _tenant.UserId
        ?? throw new DomainException(DomainErrors.Unauthorized, "No signed-in user.");

    private static NotificationView ToView(Notification n) =>
        new(n.Id, n.Kind, n.Title, n.Body, n.Link, n.IsRead, n.CreatedAtUtc, n.ReadAtUtc);
}
