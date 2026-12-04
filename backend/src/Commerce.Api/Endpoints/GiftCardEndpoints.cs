using Commerce.Domain;
using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public static class GiftCardEndpoints
{
    public static void MapGiftCardEndpoints(this IEndpointRouteBuilder app)
    {
        var cards = app.MapGroup("/api/v1/gift-cards").WithTags("Gift cards");

        cards.MapGet("", async (string? search, GiftCardStatus? status, Guid? customerId, int? page,
            int? pageSize, GiftCardService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(search, status, customerId, page ?? 1, pageSize ?? 20, ct)))
            .RequireAuthorization("Member");

        cards.MapGet("/{id:guid}", async (Guid id, GiftCardService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct))).RequireAuthorization("Member");

        cards.MapPost("", async (GiftCardInput input, GiftCardService service, CancellationToken ct) =>
            Results.Created("/api/v1/gift-cards", await service.CreateAsync(input, ct)))
            .RequireAuthorization("Manager");

        cards.MapPut("/{id:guid}/status", async (Guid id, UpdateGiftCardStatusInput input,
            GiftCardService service, CancellationToken ct) =>
            Results.Ok(await service.UpdateStatusAsync(id, input, ct))).RequireAuthorization("Manager");
    }
}
