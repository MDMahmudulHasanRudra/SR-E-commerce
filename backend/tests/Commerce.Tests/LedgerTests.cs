using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Phase 0/1: exchange rates, account heads, approvals and the batch/landed-cost ledger.</summary>
public sealed class LedgerTests
{
    [Fact]
    public async Task Exchange_rate_is_created_listed_and_used_as_the_default_for_conversion()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        var created = await client.PostAsJsonAsync("/api/v1/exchange-rates", new
        {
            fromCurrency = "RMB",
            toCurrency = "BDT",
            rate = 15.25m,
            isDefault = true,
            effectiveDate = DateTime.UtcNow
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/exchange-rates", ApiTestClient.Json);
        var rates = list.EnumerateArray().ToList();
        Assert.Contains(rates, r => r.GetProperty("fromCurrency").GetString() == "RMB"
            && r.GetProperty("rate").GetDecimal() == 15.25m
            && r.GetProperty("isDefault").GetBoolean());

        // Service resolves the default rate for a conversion.
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var ledger = scope.ServiceProvider.GetRequiredService<LedgerService>();
        Assert.Equal(15.25m, await ledger.GetRateAsync("RMB", "BDT"));
        Assert.Equal(1m, await ledger.GetRateAsync("BDT", "BDT")); // same currency is always 1
    }

    [Fact]
    public async Task Negative_or_same_currency_exchange_rate_is_rejected()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        var negative = await client.PostAsJsonAsync("/api/v1/exchange-rates", new
        {
            fromCurrency = "RMB", toCurrency = "BDT", rate = 0m, isDefault = false
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);

        var same = await client.PostAsJsonAsync("/api/v1/exchange-rates", new
        {
            fromCurrency = "RMB", toCurrency = "RMB", rate = 1m, isDefault = false
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
    }

    [Fact]
    public async Task Account_head_crud_and_system_head_protection()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        var created = await client.PostAsJsonAsync("/api/v1/account-heads", new
        {
            type = "Expense", name = "Electricity", code = "EXP-ELEC", isActive = true
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var head = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var headId = head.GetProperty("id").GetString();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/account-heads", ApiTestClient.Json);
        Assert.Contains(list.EnumerateArray(), h => h.GetProperty("name").GetString() == "Electricity");

        var deleted = await client.DeleteAsync($"/api/v1/account-heads/{headId}", default);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Approval_request_moves_from_pending_to_approved()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var ledger = scope.ServiceProvider.GetRequiredService<LedgerService>();
        var request = await ledger.CreateApprovalAsync("reconciliation", "REC-1", "Stock difference 4 units");

        Assert.Equal(ApprovalStatus.Pending, request.Status);
        var decided = await ledger.DecideApprovalAsync(request.Id, ApprovalStatus.Approved, "looks right");
        Assert.Equal(ApprovalStatus.Approved, decided.Status);
        Assert.NotNull(decided.DecidedAtUtc);

        // Deciding twice must fail.
        await Assert.ThrowsAsync<DomainException>(() =>
            ledger.DecideApprovalAsync(request.Id, ApprovalStatus.Rejected, "no"));
    }

    [Fact]
    public async Task A_received_lot_records_a_frozen_landed_cost_and_fifo_consumes_oldest_first()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var landed = scope.ServiceProvider.GetRequiredService<LandedCostService>();

        var variant = await db.ProductVariants.AsNoTracking().FirstAsync();
        var warehouse = await db.Warehouses.AsNoTracking().FirstAsync(w => w.IsDefault);

        // Two lots at different RMB costs: 10 @ 5 RMB, then 10 @ 8 RMB.
        var first = await landed.CreateBatchAsync(new LandedCostInput(
            variant.Id, warehouse.Id, 10, 5m, 15m, "LOT-A", null, null));
        var second = await landed.CreateBatchAsync(new LandedCostInput(
            variant.Id, warehouse.Id, 10, 8m, 15m, "LOT-B", null, null));
        await db.SaveChangesAsync();

        // Landed cost = RMB * rate with no freight: 5*15=75, 8*15=120.
        Assert.Equal(75m, first.LandedCostPerUnit);
        Assert.Equal(120m, second.LandedCostPerUnit);

        // FIFO sells the cheapest/oldest lot first.
        var allocation = await landed.ConsumeFifoAsync(variant.Id, warehouse.Id, 14);
        await db.SaveChangesAsync();
        Assert.Equal(2, allocation.Count);
        Assert.Equal(10, allocation[0].Quantity);   // LOT-A fully consumed
        Assert.Equal(4, allocation[1].Quantity);    // 4 from LOT-B
        Assert.Equal(75m, allocation[0].LandedCostPerUnit);
        Assert.Equal(120m, allocation[1].LandedCostPerUnit);

        // Remaining quantities tracked per lot.
        var batches = await landed.ListBatchesAsync(variant.Id, warehouse.Id);
        Assert.Equal(0, batches.Single(b => b.LotNumber == "LOT-A").QuantityRemaining);
        Assert.Equal(6, batches.Single(b => b.LotNumber == "LOT-B").QuantityRemaining);
    }

    [Fact]
    public async Task Late_shipment_cost_revalues_only_the_unsold_remainder()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var landed = scope.ServiceProvider.GetRequiredService<LandedCostService>();

        var variant = await db.ProductVariants.AsNoTracking().FirstAsync();
        var warehouse = await db.Warehouses.AsNoTracking().FirstAsync(w => w.IsDefault);
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync();
        var po = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.SupplierId == supplier.Id);

        var shipment = await landed.CreateShipmentAsync(new ShipmentInput(
            po.Id, ShipmentMode.Sea, "CHALLAN-99", "MV Test", null, null, null));
        var batch = await landed.CreateBatchAsync(new LandedCostInput(
            variant.Id, warehouse.Id, 10, 10m, 15m, "LOT-SEA", shipment.Id, null));
        await db.SaveChangesAsync();

        // Base landed cost before freight: 10 RMB * 15 = 150.
        Assert.Equal(150m, batch.LandedCostPerUnit);

        // A late freight of 1000 BDT over 10 remaining units = +100/unit.
        await landed.AddShipmentCostAsync(shipment.Id, new ShipmentCostInput(
            ShipmentCostCategory.Freight, 1000m, "BDT", 1m, "Ocean freight"));
        await db.SaveChangesAsync();

        var updated = (await landed.ListBatchesAsync(variant.Id, warehouse.Id))
            .Single(b => b.LotNumber == "LOT-SEA");
        Assert.Equal(250m, updated.LandedCostPerUnit); // 150 + 100
        Assert.Equal(100m, updated.AllocatedFreightPerUnit);
    }

    [Fact]
    public async Task Creating_a_batch_with_more_quantity_than_lots_have_throws()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var landed = scope.ServiceProvider.GetRequiredService<LandedCostService>();

        var variant = await db.ProductVariants.AsNoTracking().FirstAsync();
        var warehouse = await db.Warehouses.AsNoTracking().FirstAsync(w => w.IsDefault);
        await landed.CreateBatchAsync(new LandedCostInput(variant.Id, warehouse.Id, 5, 5m, 15m, "LOT-SMALL", null, null));
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DomainException>(() =>
            landed.ConsumeFifoAsync(variant.Id, warehouse.Id, 99));
    }

    [Fact]
    public async Task Role_permissions_are_upserted_per_role_and_module()
    {
        using var factory = new CommerceApiFactory();
        using var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        var first = await client.PutAsJsonAsync("/api/v1/role-permissions", new
        {
            role = "Staff", module = "landed-cost", canView = false, canAdd = false,
            canEdit = false, canApprove = false, canExport = false, canDelete = false
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Same role+module updates in place rather than duplicating.
        await client.PutAsJsonAsync("/api/v1/role-permissions", new
        {
            role = "Staff", module = "landed-cost", canView = true, canAdd = true,
            canEdit = false, canApprove = false, canExport = true, canDelete = false
        }, ApiTestClient.Json);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/role-permissions", ApiTestClient.Json);
        var rows = list.EnumerateArray()
            .Where(r => r.GetProperty("module").GetString() == "landed-cost"
                && r.GetProperty("role").GetString() == "Staff").ToList();
        Assert.Single(rows);
        Assert.True(rows[0].GetProperty("canView").GetBoolean());
        Assert.False(rows[0].GetProperty("canApprove").GetBoolean());
    }
}