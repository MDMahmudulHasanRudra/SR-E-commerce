using Commerce.Domain.Common;

namespace Commerce.Domain.Notifications;

/// <summary>A per-user inbox item. Workspace scoped so switching branches keeps alerts separate.</summary>
public class Notification : WorkspaceEntity
{
    public Guid UserId { get; set; }
    /// <summary>Severity shown in the bell: <c>info</c>, <c>warning</c> or <c>error</c>.</summary>
    public string Kind { get; set; } = "info";
    /// <summary>
    /// What the alert is about (<c>order</c>, <c>low-stock</c>, <c>unpaid</c>,
    /// <c>webhook</c>, <c>general</c>). Drives the bell icon and the per-category
    /// email toggles.
    /// </summary>
    public string Category { get; set; } = "general";
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string? Link { get; set; }
    /// <summary>Stable key used to avoid creating the same alert twice for a user.</summary>
    public string? DedupeKey { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}
