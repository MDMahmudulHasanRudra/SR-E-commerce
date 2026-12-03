using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Purchasing;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Phase 2: ordered, shipped, in-transit and received stay distinct per line (spec §4, §22).</summary>
public sealed class ImportPipelineTests
{
    private static (CommerceApiFactory Factory, HttpClient Client, LoginResult Login) Boot()
    {
        var factory = new CommerceApiFactory();
        var client = factory.CreateClient();
        var login = client.LoginAsync().GetAwaiter().GetResult();
        client.Authorized(login.AccessToken);
        return (factory, client, login);
    }

    private static async Task<LandedCostService> ServiceAsync(CommerceApiFactory factory, LoginResult login)
    {
        var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        return scope.ServiceProvider.GetRequiredService<LandedCostService>();
    }

    [Fact]
    public async Task Partial_shipment_keeps_ordered_shipped_and_received_distinct()
    {
        var (factory, client, login) = Boot();
        using var _ = factory;
        var landed = await ServiceAsync(factory, login);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var database = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        var item = await database.PurchaseOrderItems.AsNoTracking().FirstAsync();
        var po = await database.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == item.PurchaseOrderId);

        // Ship half of the ordered quantity.
        var shipment = await landed.CreateShipmentAsync(new ShipmentInput(
            po.Id, ShipmentMode.Sea, "CHALLAN-1", null, null, null, null));
        await landed.AddShipmentLinesAsync(shipment.Id,
            new List<ShipmentLineInput> { new(item.Id, Math.Max(1, item.QuantityOrdered / 2), null) });

        await database.SaveChangesAsync();

        var line = await landed.GetImportPipelineAsync();
        var row = line.Single(r => r.PurchaseOrderItemId == item.Id);

        Assert.Equal(item.QuantityOrdered, row.QuantityOrdered);
        Assert.Equal(Math.Max(1, item.QuantityOrdered / 2), row.QuantityShipped);
        Assert.Equal(row.QuantityShipped, row.QuantityInTransit); // nothing received yet
        Assert.Equal(0, row.QuantityReceived);
        Assert.True(row.QuantityShipped <= row.QuantityOrdered);
    }

    [Fact]
    public async Task Receiving_reduces_in_transit_but_never_makes_it_negative()
    {
        var (factory, client, login) = Boot();
        using var _ = factory;
        var landed = await ServiceAsync(factory, login);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        var item = await db.PurchaseOrderItems.AsNoTracking().FirstAsync();
        var po = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == item.PurchaseOrderId);

        var shipment = await landed.CreateShipmentAsync(new ShipmentInput(
            po.Id, ShipmentMode.Air, "AWB-77", null, null, null, null));
        await landed.AddShipmentLinesAsync(shipment.Id,
            new List<ShipmentLineInput> { new(item.Id, item.QuantityOrdered, null) });
        await db.SaveChangesAsync();

        // Simulate a partial receipt directly on the PO line.
        var tracked = await db.PurchaseOrderItems.FirstAsync(i => i.Id == item.Id);
        tracked.QuantityReceived = Math.Min(tracked.QuantityShipped, 2);
        await db.SaveChangesAsync();

        var row = (await landed.GetImportPipelineAsync()).Single(r => r.PurchaseOrderItemId == item.Id);
        Assert.Equal(row.QuantityShipped, row.QuantityInTransit + row.QuantityReceived);
        Assert.True(row.QuantityInTransit >= 0);
        Assert.True(row.QuantityReceived <= row.QuantityShipped);
    }

    [Fact]
    public async Task Shipping_more_than_ordered_is_rejected()
    {
        var (factory, client, login) = Boot();
        using var _ = factory;
        var landed = await ServiceAsync(factory, login);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        var item = await db.PurchaseOrderItems.AsNoTracking().FirstAsync();
        var po = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == item.PurchaseOrderId);

        var shipment = await landed.CreateShipmentAsync(new ShipmentInput(
            po.Id, ShipmentMode.Sea, "CHALLAN-OVER", null, null, null, null));

        await Assert.ThrowsAsync<DomainException>(() => landed.AddShipmentLinesAsync(shipment.Id,
            new List<ShipmentLineInput> { new(item.Id, item.QuantityOrdered + 50, null) }));
    }

    [Fact]
    public async Task Shipment_carries_its_lines_and_pipeline_surfaces_the_shipment_status()
    {
        var (factory, client, login) = Boot();
        using var _ = factory;
        var landed = await ServiceAsync(factory, login);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        var item = await db.PurchaseOrderItems.AsNoTracking().FirstAsync();
        var po = await db.PurchaseOrders.AsNoTracking().FirstAsync(p => p.Id == item.PurchaseOrderId);

        var shipment = await landed.CreateShipmentAsync(new ShipmentInput(
            po.Id, ShipmentMode.Sea, "CHALLAN-9", "MV Alpha", null, DateTime.UtcNow.AddDays(20), "urgent"));
        await landed.AddShipmentLinesAsync(shipment.Id,
            new List<ShipmentLineInput> { new(item.Id, 1, "first tranche") });
        await landed.UpdateShipmentStatusAsync(shipment.Id, ShipmentStatus.InTransit);
        await db.SaveChangesAsync();

        var view = await landed.GetShipmentAsync(shipment.Id);
        Assert.Single(view.Items);
        Assert.Equal(1, view.Items[0].QuantityShipped);
        Assert.Equal(ShipmentStatus.InTransit, view.Status);

        var row = (await landed.GetImportPipelineAsync()).Single(r => r.PurchaseOrderItemId == item.Id);
        Assert.Equal("InTransit", row.ShipmentStatus);
        Assert.NotNull(row.ExpectedArrivalUtc);
    }

    [Fact]
    public async Task Api_pipeline_endpoint_returns_lines_for_authenticated_users()
    {
        var (factory, client, login) = Boot();
        using var _ = factory;

        var payload = await client.GetFromJsonAsync<JsonElement>("/api/v1/import/pipeline", ApiTestClient.Json);
        Assert.Equal(JsonValueKind.Array, payload.ValueKind);
    }
}