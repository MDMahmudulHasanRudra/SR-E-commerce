using Commerce.Domain.Common;

namespace Commerce.Domain.Notifications;

/// <summary>A per-user inbox item. Workspace scoped so switching branches keeps alerts separate.</summary>
public class Notification : WorkspaceEntity
{
    public Guid UserId { get; set; }
    public string Kind { get; set; } = "info";
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string? Link { get; set; }
    /// <summary>Stable key used to avoid creating the same alert twice for a user.</summary>
    public string? DedupeKey { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}
