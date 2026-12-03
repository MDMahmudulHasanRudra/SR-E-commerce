using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Inventory;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Phase 5: FIFO landed cost stamped at order confirmation, batch-tagged
/// sale movements, lot restoration on cancel, and the owner-only P&amp;L report
/// (spec §14, §22).</summary>
public sealed class ProfitLossTests
{
    private static async Task<(CommerceApiFactory Factory, HttpClient Client, LoginResult Login)> BootAsync()
    {
        var factory = new CommerceApiFactory();
        var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);
        return (factory, client, login);
    }

    private static IServiceScope Scope(CommerceApiFactory factory, LoginResult login, UserRole role)
    {
        var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, role);
        return scope;
    }

    private static async Task<(Guid VariantId, int OnHand)> StockedVariantAsync(
        CommerceApiFactory factory, LoginResult login)
    {
        using var scope = Scope(factory, login, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var stock = await db.StockItems.AsNoTracking()
            .Where(s => s.QuantityOnHand > 20)
            .OrderByDescending(s => s.QuantityOnHand)
            .FirstAsync(s => s.QuantityOnHand > 20);
        return (stock.VariantId, stock.QuantityOnHand);
    }

    // ---- FIFO landed cost at confirmation (spec §14 COGS, §22) ----

    [Fact]
    public async Task Confirming_an_order_stamps_fifo_landed_cost_and_cancel_restores_lots()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (variantId, _) = await StockedVariantAsync(factory, login);

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var landed = scope.ServiceProvider.GetRequiredService<LandedCostService>();
            var warehouse = await db.Warehouses.AsNoTracking().FirstAsync(w => w.IsDefault);

            // Two lots: 10 units @ 75 landed, 10 units @ 120 landed.
            await landed.CreateBatchAsync(new LandedCostInput(
                variantId, warehouse.Id, 10, 5m, 15m, "PNL-A", null, null));
            await landed.CreateBatchAsync(new LandedCostInput(
                variantId, warehouse.Id, 10, 8m, 15m, "PNL-B", null, null));
            await db.SaveChangesAsync();
        }

        var order = await client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = (Guid?)null,
            customerName = "P&L Buyer",
            customerEmail = "pnl@example.test",
            customerPhone = (string?)null,
            items = new[] { new { variantId, quantity = 14 } },
            couponCode = (string?)null,
            shippingTotal = 0m,
            notes = "FIFO cost check",
            shippingAddressJson = (string?)null,
            source = "standalone",
            externalOrderId = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var created = await order.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var orderId = created.GetProperty("id").GetGuid();

        var confirm = await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",
            new { status = "Confirmed", note = "Paid" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        // Line cost = FIFO weighted: (10*75 + 4*120) / 14 = 87.86.
        var confirmed = await confirm.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var line = confirmed.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(87.86m, line.GetProperty("unitCost").GetDecimal());

        // Sale movements carry the lots they consumed.
        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var orderNumber = confirmed.GetProperty("orderNumber").GetString();
            var sales = await db.StockMovements.AsNoTracking()
                .Where(m => m.Reference == orderNumber && m.Type == StockMovementType.Sale)
                .ToListAsync();
            Assert.Equal(2, sales.Count);           // 10 from PNL-A + 4 from PNL-B
            Assert.Equal(2, sales.Count(m => m.BatchId != null));
            Assert.Equal(-14, sales.Sum(m => m.Quantity));

            // Lots consumed: PNL-A empty, PNL-B down to 6.
            var batches = await db.Batches.AsNoTracking()
                .Where(b => b.VariantId == variantId).ToListAsync();
            Assert.Equal(0, batches.Single(b => b.LotNumber == "PNL-A").QuantityRemaining);
            Assert.Equal(6, batches.Single(b => b.LotNumber == "PNL-B").QuantityRemaining);
        }

        // Cancelling the confirmed order restores both stock and the exact lots.
        var cancel = await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/status",
            new { status = "Cancelled", note = "Changed mind" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var batches = await db.Batches.AsNoTracking()
                .Where(b => b.VariantId == variantId).ToListAsync();
            Assert.Equal(10, batches.Single(b => b.LotNumber == "PNL-A").QuantityRemaining);
            Assert.Equal(10, batches.Single(b => b.LotNumber == "PNL-B").QuantityRemaining);
        }
    }

    [Fact]
    public async Task Orders_without_recorded_lots_fall_back_to_standard_cost()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (variantId, _) = await StockedVariantAsync(factory, login);

        // No batches exist for this variant — confirmation must still succeed.
        var order = await client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = (Guid?)null,
            customerName = "Std Cost Buyer",
            customerEmail = "std@example.test",
            customerPhone = (string?)null,
            items = new[] { new { variantId, quantity = 3 } },
            couponCode = (string?)null,
            shippingTotal = 0m,
            notes = (string?)null,
            shippingAddressJson = (string?)null,
            source = "standalone",
            externalOrderId = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var created = await order.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);

        var confirm = await client.PostAsJsonAsync(
            $"/api/v1/orders/{created.GetProperty("id").GetGuid()}/status",
            new { status = "Confirmed", note = "ok" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var confirmed = await confirm.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var line = confirmed.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(3, line.GetProperty("quantity").GetInt32());
        Assert.True(line.GetProperty("unitCost").GetDecimal() > 0m);
    }

    // ---- Owner-only P&L (spec §14) ----

    [Fact]
    public async Task Profit_loss_is_owner_only_until_the_module_is_granted()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        // Manager is denied by default — no grant row can be read yet.
        using (var scope = Scope(factory, login, UserRole.Manager))
        {
            var service = scope.ServiceProvider.GetRequiredService<ProfitAndLossService>();
            var denied = await Assert.ThrowsAsync<DomainException>(() =>
                service.GetReportAsync("day", null, null));
            Assert.Equal(DomainErrors.Forbidden, denied.Code);
        }

        // Owner passes and gets a coherent statement.
        var report = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/reports/profit-loss?period=day", ApiTestClient.Json);
        Assert.Equal("day", report.GetProperty("period").GetString());
        Assert.Equal(Money.Round(report.GetProperty("sales").GetDecimal()
                - report.GetProperty("cogs").GetDecimal()),
            report.GetProperty("grossProfit").GetDecimal());
        Assert.Equal(Money.Round(report.GetProperty("grossProfit").GetDecimal()
                - report.GetProperty("expenses").GetDecimal()),
            report.GetProperty("netProfit").GetDecimal());

        // Rows add up to the totals.
        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(report.GetProperty("sales").GetDecimal(),
            Money.Round(rows.Sum(r => r.GetProperty("sales").GetDecimal())));
        Assert.Equal(report.GetProperty("cogs").GetDecimal(),
            Money.Round(rows.Sum(r => r.GetProperty("cogs").GetDecimal())));

        // Admin grants the Manager role the "Profit & loss" module.
        var grant = await client.PutAsJsonAsync("/api/v1/role-permissions", new
        {
            role = "Manager",
            module = "Profit & loss",
            canView = true, canAdd = false, canEdit = false,
            canApprove = false, canExport = false, canDelete = false
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);

        using (var scope = Scope(factory, login, UserRole.Manager))
        {
            var service = scope.ServiceProvider.GetRequiredService<ProfitAndLossService>();
            var allowed = await service.GetReportAsync("day", null, null);
            Assert.NotNull(allowed.Rows);
            var products = await service.GetProductProfitAsync(null, null, 10);
            Assert.NotNull(products);
        }

        // Revoking the grant puts the Manager back outside.
        var revoke = await client.PutAsJsonAsync("/api/v1/role-permissions", new
        {
            role = "Manager",
            module = "Profit & loss",
            canView = false, canAdd = false, canEdit = false,
            canApprove = false, canExport = false, canDelete = false
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);

        using (var scope = Scope(factory, login, UserRole.Manager))
        {
            var service = scope.ServiceProvider.GetRequiredService<ProfitAndLossService>();
            var denied = await Assert.ThrowsAsync<DomainException>(() =>
                service.GetProductProfitAsync(null, null, 10));
            Assert.Equal(DomainErrors.Forbidden, denied.Code);
        }
    }

    [Fact]
    public async Task Daily_report_partitions_sales_cogs_and_expenses()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var expense = await client.PostAsJsonAsync("/api/v1/expenses", new
        {
            category = "rent", description = "P&L test rent", amount = 300m,
            paidAtUtc = DateTime.UtcNow, method = "bank"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, expense.StatusCode);

        var from = DateTime.UtcNow.Date.AddDays(-6).ToString("yyyy-MM-dd");
        var to = DateTime.UtcNow.Date.ToString("yyyy-MM-dd");
        var report = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/reports/profit-loss?period=day&from={from}&to={to}", ApiTestClient.Json);

        var today = DateTime.UtcNow.Date.ToString("yyyy-MM-dd");
        var todayRow = report.GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("period").GetString() == today);
        Assert.Equal(300m, todayRow.GetProperty("expenses").GetDecimal());
        Assert.Equal(Money.Round(todayRow.GetProperty("sales").GetDecimal()
                - todayRow.GetProperty("cogs").GetDecimal()),
            todayRow.GetProperty("grossProfit").GetDecimal());
        Assert.Equal(Money.Round(todayRow.GetProperty("grossProfit").GetDecimal()
                - 300m), todayRow.GetProperty("netProfit").GetDecimal());

        // Bad period is rejected.
        var bad = await client.GetAsync("/api/v1/reports/profit-loss?period=hour");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Report_endpoints_require_authentication()
    {
        var factory = new CommerceApiFactory();
        using var _ = factory;
        var anonymous = factory.CreateClient();

        foreach (var path in new[]
        {
            "/api/v1/reports/profit-loss",
            "/api/v1/reports/product-profit"
        })
        {
            var response = await anonymous.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{path} returned {(int)response.StatusCode}");
        }
    }
}
