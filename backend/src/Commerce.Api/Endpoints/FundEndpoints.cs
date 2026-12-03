using Commerce.Domain;
using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public static class FundEndpoints
{
    public static void MapFundEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- Capital entries (spec §15) ----
        var capital = app.MapGroup("/api/v1/capital-entries").WithTags("Capital");
        capital.MapGet("", async (FundService service, CancellationToken ct) =>
            Results.Ok(await service.ListCapitalEntriesAsync(ct))).RequireAuthorization("Member");
        capital.MapPost("", async (CapitalEntryInput input, FundService service, CancellationToken ct) =>
        {
            var entry = await service.CreateCapitalEntryAsync(input, ct);
            return Results.Created($"/api/v1/capital-entries/{entry.Id}", entry);
        }).RequireAuthorization("Manager");
        capital.MapDelete("/{id:guid}", async (Guid id, FundService service, CancellationToken ct) =>
        {
            await service.DeleteCapitalEntryAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");

        app.MapGet("/api/v1/capital/summary", async (FundService service, CancellationToken ct) =>
            Results.Ok(await service.GetCapitalSummaryAsync(ct)))
            .WithTags("Capital").RequireAuthorization("Member");

        // ---- Fund transfers between account heads (spec §10) ----
        var transfers = app.MapGroup("/api/v1/fund-transfers").WithTags("Fund Transfers");
        transfers.MapGet("", async (FundService service, CancellationToken ct) =>
            Results.Ok(await service.ListFundTransfersAsync(ct))).RequireAuthorization("Member");
        transfers.MapPost("", async (FundTransferInput input, FundService service, CancellationToken ct) =>
        {
            var t = await service.CreateFundTransferAsync(input, ct);
            return Results.Created($"/api/v1/fund-transfers/{t.Id}", t);
        }).RequireAuthorization("Manager");

        // ---- Daily stock reconciliation (spec §12) ----
        var recons = app.MapGroup("/api/v1/reconciliations").WithTags("Reconciliation");
        recons.MapGet("", async (Guid? warehouseId, DateTime? from, DateTime? to,
            ReconciliationService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(warehouseId, from, to, ct))).RequireAuthorization("Member");
        recons.MapGet("/compute", async (DateTime date, Guid warehouseId,
            ReconciliationService service, CancellationToken ct) =>
            Results.Ok(await service.ComputeAsync(date, warehouseId, ct))).RequireAuthorization("Member");
        recons.MapGet("/{id:guid}", async (Guid id, ReconciliationService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(id, ct))).RequireAuthorization("Member");
        recons.MapPost("", async (ReconciliationInput input, ReconciliationService service,
            CancellationToken ct) =>
        {
            var recon = await service.CreateAsync(input, ct);
            return Results.Created($"/api/v1/reconciliations/{recon.Id}", recon);
        }).RequireAuthorization("Manager");
        recons.MapPost("/{id:guid}/decide", async (Guid id, DecideReconciliationInput input,
            ReconciliationService service, CancellationToken ct) =>
            Results.Ok(await service.DecideAsync(id, input.Status, input.Note, ct)))
            .RequireAuthorization("Manager");
    }

    public sealed record DecideReconciliationInput(ApprovalStatus Status, string? Note);
}
