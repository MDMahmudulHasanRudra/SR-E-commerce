using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var notifications = app.MapGroup("/api/v1/notifications").WithTags("Notifications");

        notifications.MapGet("", async (bool? unreadOnly, int? take, NotificationService service,
            CancellationToken ct) =>
            Results.Ok(await service.ListAsync(unreadOnly ?? false, take ?? 20, ct)))
            .RequireAuthorization("Member");

        notifications.MapGet("/unread-count", async (NotificationService service, CancellationToken ct) =>
            Results.Ok(new { count = await service.UnreadCountAsync(ct) }))
            .RequireAuthorization("Member");

        notifications.MapPost("/refresh", async (NotificationService service, CancellationToken ct) =>
            Results.Ok(new { created = await service.RefreshAsync(ct) }))
            .RequireAuthorization("Member");

        notifications.MapPost("/{id:guid}/read", async (Guid id, NotificationService service,
            CancellationToken ct) =>
        {
            await service.MarkReadAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Member");

        notifications.MapPost("/read-all", async (NotificationService service, CancellationToken ct) =>
            Results.Ok(new { updated = await service.MarkAllReadAsync(ct) }))
            .RequireAuthorization("Member");
    }
}
