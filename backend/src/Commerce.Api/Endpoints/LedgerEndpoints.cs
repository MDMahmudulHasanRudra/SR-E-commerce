using Commerce.Domain;
using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public static class LedgerEndpoints
{
    public static void MapLedgerEndpoints(this IEndpointRouteBuilder app)
    {
        // ---- Exchange rates ----
        var rates = app.MapGroup("/api/v1/exchange-rates").WithTags("Exchange Rates");
        rates.MapGet("", async (LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.ListExchangeRatesAsync(ct))).RequireAuthorization("Member");
        rates.MapPost("", async (ExchangeRateInput input, LedgerService service, CancellationToken ct) =>
        {
            var r = await service.CreateExchangeRateAsync(input, ct);
            return Results.Created($"/api/v1/exchange-rates/{r.Id}", r);
        }).RequireAuthorization("Manager");
        rates.MapDelete("/{id:guid}", async (Guid id, LedgerService service, CancellationToken ct) =>
        {
            await service.DeleteExchangeRateAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");

        // ---- Account heads ----
        var heads = app.MapGroup("/api/v1/account-heads").WithTags("Account Heads");
        heads.MapGet("", async (LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.ListAccountHeadsAsync(ct))).RequireAuthorization("Member");
        heads.MapPost("", async (AccountHeadInput input, LedgerService service, CancellationToken ct) =>
        {
            var h = await service.CreateAccountHeadAsync(input, ct);
            return Results.Created($"/api/v1/account-heads/{h.Id}", h);
        }).RequireAuthorization("Manager");
        heads.MapPut("/{id:guid}", async (Guid id, AccountHeadInput input, LedgerService service, CancellationToken ct) =>
        {
            await service.UpdateAccountHeadAsync(id, input, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");
        heads.MapDelete("/{id:guid}", async (Guid id, LedgerService service, CancellationToken ct) =>
        {
            await service.DeleteAccountHeadAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");

        // ---- Approvals ----
        var approvals = app.MapGroup("/api/v1/approvals").WithTags("Approvals");
        approvals.MapGet("", async (ApprovalStatus? status, LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.ListApprovalsAsync(status, ct))).RequireAuthorization("Member");
        approvals.MapPost("/{id:guid}/decide", async (Guid id, DecideApprovalInput input, LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.DecideApprovalAsync(id, input.Status, input.Note, ct))).RequireAuthorization("Manager");

        // ---- Role permissions ----
        var perms = app.MapGroup("/api/v1/role-permissions").WithTags("Role Permissions");
        perms.MapGet("", async (LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.ListRolePermissionsAsync(ct))).RequireAuthorization("Admin");
        perms.MapPut("", async (RolePermissionInput input, LedgerService service, CancellationToken ct) =>
            Results.Ok(await service.UpsertRolePermissionAsync(input, ct))).RequireAuthorization("Admin");

        // ---- Shipments ----
        var shipments = app.MapGroup("/api/v1/shipments").WithTags("Shipments");
        shipments.MapGet("", async (Guid? purchaseOrderId, LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.ListShipmentsAsync(purchaseOrderId, ct))).RequireAuthorization("Member");
        shipments.MapGet("/{id:guid}", async (Guid id, LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.GetShipmentAsync(id, ct))).RequireAuthorization("Member");
        shipments.MapPost("", async (ShipmentInput input, LandedCostService service, CancellationToken ct) =>
        {
            var s = await service.CreateShipmentAsync(input, ct);
            return Results.Created($"/api/v1/shipments/{s.Id}", s);
        }).RequireAuthorization("Manager");
        shipments.MapPost("/{id:guid}/status", async (Guid id, ShipmentStatusInput input, LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.UpdateShipmentStatusAsync(id, input.Status, ct))).RequireAuthorization("Manager");
        shipments.MapPost("/{id:guid}/lines", async (Guid id, IReadOnlyList<ShipmentLineInput> lines,
            LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.AddShipmentLinesAsync(id, lines, ct))).RequireAuthorization("Manager");
        shipments.MapPost("/{id:guid}/costs", async (Guid id, ShipmentCostInput input, LandedCostService service, CancellationToken ct) =>
        {
            var c = await service.AddShipmentCostAsync(id, input, ct);
            return Results.Created($"/api/v1/shipments/{id}/costs", c);
        }).RequireAuthorization("Manager");
        shipments.MapDelete("/costs/{costId:guid}", async (Guid costId, LandedCostService service, CancellationToken ct) =>
        {
            await service.DeleteShipmentCostAsync(costId, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");

        // ---- Import pipeline (ordered / shipped / in-transit / received) ----
        app.MapGet("/api/v1/import/pipeline", async (LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.GetImportPipelineAsync(ct))).RequireAuthorization("Member")
            .WithTags("Import Pipeline");

        // ---- Batches ----
        var batches = app.MapGroup("/api/v1/batches").WithTags("Batches");
        batches.MapGet("", async (Guid? variantId, Guid? warehouseId, LandedCostService service, CancellationToken ct) =>
            Results.Ok(await service.ListBatchesAsync(variantId, warehouseId, ct))).RequireAuthorization("Member");

        // ---- Customer market due & ledgers ----
        app.MapGet("/api/v1/market-due", async (string? search, DueService service, CancellationToken ct) =>
            Results.Ok(await service.GetMarketDueAsync(search, ct))).RequireAuthorization("Member")
            .WithTags("Ledgers");

        var customerLedgers = app.MapGroup("/api/v1/customer-ledgers").WithTags("Ledgers");
        customerLedgers.MapGet("", async (DueService service, CancellationToken ct) =>
            Results.Ok(await service.ListCustomerLedgersAsync(ct))).RequireAuthorization("Member");
        customerLedgers.MapGet("/{customerId:guid}", async (Guid customerId, DueService service, CancellationToken ct) =>
            Results.Ok(await service.GetCustomerLedgerAsync(customerId, ct))).RequireAuthorization("Member");

        // ---- China / supplier ledger (RMB) ----
        app.MapGet("/api/v1/china-ledger", async (string? search, DueService service, CancellationToken ct) =>
            Results.Ok(await service.GetChinaLedgerAsync(search, ct))).RequireAuthorization("Member")
            .WithTags("Ledgers");

        app.MapGet("/api/v1/suppliers/{supplierId:guid}/ledger", async (Guid supplierId,
            DueService service, CancellationToken ct) =>
            Results.Ok(await service.GetSupplierLedgerAsync(supplierId, ct))).RequireAuthorization("Member")
            .WithTags("Ledgers");

        // ---- Account statement ----
        app.MapGet("/api/v1/account-statement", async (Guid? accountHeadId, DateTime? from, DateTime? to,
            DueService service, CancellationToken ct) =>
            Results.Ok(await service.GetAccountStatementAsync(accountHeadId, from, to, ct)))
            .RequireAuthorization("Member").WithTags("Ledgers");
    }

    public sealed record DecideApprovalInput(ApprovalStatus Status, string? Note);
    public sealed record ShipmentStatusInput(ShipmentStatus Status);
}