using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Identity;
using Commerce.Domain.Notifications;
using Commerce.Domain.Orders;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Options;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Commerce.Infrastructure.Services;

public sealed record NotificationView(Guid Id, string Kind, string Category, string Title, string? Body,
    string? Link, bool IsRead, DateTime CreatedAtUtc, DateTime? ReadAtUtc);
public sealed record NotificationFeed(int UnreadCount, IReadOnlyList<NotificationView> Items);

/// <summary>
/// Per-user in-app inbox. Alerts are generated on demand from workspace state and
/// deduplicated per user per day, so polling never creates duplicates. When SMTP
/// is configured and the workspace has the matching toggle on, each new alert is
/// also queued as an email.
/// </summary>
public sealed class NotificationService
{
    private readonly CommerceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly EmailOptions _email;

    public NotificationService(CommerceDbContext db, ITenantContext tenant, IOptions<EmailOptions> email)
    {
        _db = db;
        _tenant = tenant;
        _email = email.Value;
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
            created += await UpsertAsync(userId.Value, "low-stock", "warning",
                $"{lowStock} variant(s) at or below the reorder point",
                "Create a draft purchase order from the low-stock list in Purchasing.",
                "/purchasing", $"low-stock:{day}", ct);

        var pending = await _db.Orders.AsNoTracking().CountAsync(o => o.Status == OrderStatus.Pending, ct);
        if (pending > 0)
            created += await UpsertAsync(userId.Value, "order", "info",
                $"{pending} order(s) awaiting confirmation",
                "Confirm pending orders to reserve stock and issue invoices.",
                "/orders?status=Pending", $"pending-orders:{day}", ct);

        var unpaid = await _db.Orders.AsNoTracking().CountAsync(o =>
            o.PaymentStatus == OrderPaymentStatus.Unpaid &&
            o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Refunded, ct);
        if (unpaid > 0)
            created += await UpsertAsync(userId.Value, "unpaid", "warning",
                $"{unpaid} unpaid order(s)",
                "Follow up on outstanding balances.",
                "/orders?paymentStatus=Unpaid", $"unpaid-orders:{day}", ct);

        var since = DateTime.UtcNow.AddDays(-1);
        var failed = await _db.DeliveryLogs.AsNoTracking()
            .CountAsync(d => !d.Success && d.CreatedAtUtc >= since, ct);
        if (failed > 0)
            created += await UpsertAsync(userId.Value, "webhook", "error",
                $"{failed} webhook delivery failure(s) in the last 24 hours",
                "Review failed deliveries under Integration and retry them.",
                "/integration", $"webhook-failures:{day}", ct);

        if (created > 0) await _db.SaveChangesAsync(ct);
        return created;
    }

    /// <summary>Fan-out used by business flows such as a newly placed order.</summary>
    public async Task NotifyWorkspaceAsync(string kind, string title, string? body, string? link,
        string dedupeKey, string category = "general", CancellationToken ct = default)
    {
        var userIds = await _db.Memberships.AsNoTracking()
            .Where(m => m.IsActive)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(ct);
        foreach (var userId in userIds)
            await UpsertAsync(userId, category, kind, title, body, link, $"{dedupeKey}:{userId}", ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<int> UpsertAsync(Guid userId, string category, string kind, string title, string? body,
        string? link, string dedupeKey, CancellationToken ct)
    {
        var exists = await _db.Notifications.AnyAsync(n =>
            n.UserId == userId && n.DedupeKey == dedupeKey, ct);
        if (exists) return 0;

        var notification = new Notification
        {
            TenantId = _db.CurrentTenantId,
            WorkspaceId = _db.CurrentWorkspaceId,
            UserId = userId,
            Kind = kind,
            Category = category,
            Title = title,
            Body = body,
            Link = link,
            DedupeKey = dedupeKey
        };
        _db.Notifications.Add(notification);
        await QueueEmailAsync(notification, ct);
        return 1;
    }

    /// <summary>
    /// Mirrors a fresh notification to email when SMTP is configured and this
    /// workspace opted into the category. Runs in the same SaveChanges, so the
    /// mail queue and the inbox never disagree.
    /// </summary>
    private async Task QueueEmailAsync(Notification notification, CancellationToken ct)
    {
        if (!_email.IsConfigured) return;

        var automation = await _db.Automations.AsNoTracking()
            .FirstOrDefaultAsync(a => a.WorkspaceId == notification.WorkspaceId, ct);
        if (automation is null || !EmailEnabledFor(automation, notification.Category)) return;

        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == notification.UserId, ct);
        if (user is null || string.IsNullOrWhiteSpace(user.Email)) return;

        _db.EmailMessages.Add(new EmailMessage
        {
            TenantId = notification.TenantId,
            WorkspaceId = notification.WorkspaceId,
            To = user.Email,
            Subject = notification.Title,
            Body = RenderEmailBody(notification),
            Category = notification.Category,
            NotificationId = notification.Id
        });
    }

    private static bool EmailEnabledFor(WorkspaceAutomation automation, string category) => category switch
    {
        "order" => automation.EmailNewOrders,
        "low-stock" => automation.EmailLowStock,
        "unpaid" => automation.EmailUnpaidOrders,
        "webhook" => automation.EmailWebhookFailures,
        _ => false
    };

    private string RenderEmailBody(Notification notification)
    {
        var link = string.IsNullOrWhiteSpace(notification.Link)
            ? null
            : new Uri(new Uri(_email.PublicBaseUrl.TrimEnd('/')), notification.Link).ToString();
        var safeTitle = System.Net.WebUtility.HtmlEncode(notification.Title);
        var safeBody = System.Net.WebUtility.HtmlEncode(notification.Body ?? string.Empty);
        var footer = link is null
            ? string.Empty
            : $"<p><a href=\"{System.Net.WebUtility.HtmlEncode(link)}\">Open in Commerce</a></p>";
        return $"""
            <div style="font-family:Segoe UI,Helvetica,Arial,sans-serif;line-height:1.5;color:#171914">
              <h2 style="font-size:16px;margin:0 0 8px">{safeTitle}</h2>
              {(string.IsNullOrEmpty(safeBody) ? string.Empty : $"<p style=\"margin:0 0 12px;color:#3d413a\">{safeBody}</p>")}
              {footer}
              <p style="margin:16px 0 0;font-size:12px;color:#666b60">You are receiving this because workspace email alerts are enabled.</p>
            </div>
            """;
    }

    private Guid RequireUser() => _tenant.UserId
        ?? throw new DomainException(DomainErrors.Unauthorized, "No signed-in user.");

    private static NotificationView ToView(Notification n) =>
        new(n.Id, n.Kind, n.Category, n.Title, n.Body, n.Link, n.IsRead, n.CreatedAtUtc, n.ReadAtUtc);
}
