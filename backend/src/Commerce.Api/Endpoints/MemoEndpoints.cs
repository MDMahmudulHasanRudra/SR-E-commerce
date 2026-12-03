using Commerce.Domain.Sales;
using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public sealed record MemoStatusRequest(MemoStatus Status);

public static class MemoEndpoints
{
    public static void MapMemoEndpoints(this IEndpointRouteBuilder app)
    {
        var memos = app.MapGroup("/api/v1/memos").WithTags("Memos");

        memos.MapGet("", async (string? search, MemoStatus? status, DateTime? from, DateTime? to,
            MemoService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(search, status, from, to, ct)))
            .RequireAuthorization("Member");

        memos.MapGet("/{id:guid}", async (Guid id, MemoService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct))).RequireAuthorization("Member");

        memos.MapPost("", async (MemoInput input, MemoService service, CancellationToken ct) =>
        {
            var memo = await service.CreateAsync(input, ct);
            return Results.Created($"/api/v1/memos/{memo.Id}", memo);
        }).RequireAuthorization("Staff");

        memos.MapPut("/{id:guid}", async (Guid id, MemoInput input, MemoService service,
            CancellationToken ct) =>
            Results.Ok(await service.UpdateAsync(id, input, ct))).RequireAuthorization("Staff");

        memos.MapPost("/{id:guid}/status", async (Guid id, MemoStatusRequest input, MemoService service,
            CancellationToken ct) =>
            Results.Ok(await service.SetStatusAsync(id, input.Status, ct))).RequireAuthorization("Staff");

        memos.MapPost("/{id:guid}/invoice", async (Guid id, MemoService service, CancellationToken ct) =>
            Results.Ok(await service.GenerateInvoiceAsync(id, ct))).RequireAuthorization("Staff");

        memos.MapDelete("/{id:guid}", async (Guid id, MemoService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Staff");
    }
}
