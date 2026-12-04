using Commerce.Domain.Common;

namespace Commerce.Domain.Notifications;

/// <summary>
/// An outbound email waiting to be delivered. Emails are queued in the same
/// transaction as the business change (mirroring the event outbox) so a mail
/// server outage never breaks an order, a stock decision or a webhook retry.
/// </summary>
public class EmailMessage : WorkspaceEntity
{
    public string To { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    /// <summary>HTML body. Plain-text fallback is derived at send time.</summary>
    public string Body { get; set; } = string.Empty;
    /// <summary>Notification category that produced this message (order, low-stock, …).</summary>
    public string Category { get; set; } = "general";
    public EmailStatus Status { get; set; } = EmailStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SentAtUtc { get; set; }
    public string? LastError { get; set; }
    /// <summary>Source notification, when the message was generated from the inbox.</summary>
    public Guid? NotificationId { get; set; }
}
