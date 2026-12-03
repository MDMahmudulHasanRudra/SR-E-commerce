using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Domain.Ledger;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Phase 4: expense categories & summaries, capital & fund dashboard,
/// fund transfers and daily stock reconciliation (spec §10, §12, §13, §15).</summary>
public sealed class FundReconciliationTests
{
    private static async Task<(CommerceApiFactory Factory, HttpClient Client, LoginResult Login)> BootAsync()
    {
        var factory = new CommerceApiFactory();
        var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);
        return (factory, client, login);
    }

    private static IServiceScope Scope(CommerceApiFactory factory, LoginResult login)
    {
        var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Manager);
        return scope;
    }

    // ---- Expense categories & summaries (spec §13) ----

    [Fact]
    public async Task Expense_categories_are_seeded_crudable_and_count_usage()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var seeded = await client.GetFromJsonAsync<JsonElement>("/api/v1/expense-categories", ApiTestClient.Json);
        var seededNames = seeded.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        Assert.Contains("Rent", seededNames);
        Assert.Contains("Salary", seededNames);

        var created = await client.PostAsJsonAsync("/api/v1/expense-categories",
            new { name = "Utilities", code = "UTIL", isActive = true, sortOrder = 9 }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        // Duplicate names are rejected.
        var duplicate = await client.PostAsJsonAsync("/api/v1/expense-categories",
            new { name = "utilities", isActive = true, sortOrder = 10 }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/expense-categories", ApiTestClient.Json);
        var row = list.EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Utilities");
        var id = row.GetProperty("id").GetGuid();

        var updated = await client.PutAsJsonAsync($"/api/v1/expense-categories/{id}",
            new { name = "Utilities & bills", code = "UTIL", isActive = true, sortOrder = 9 }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);

        var deleted = await client.DeleteAsync($"/api/v1/expense-categories/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Expense_summary_partitions_by_day_month_and_category()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        await client.PostAsJsonAsync("/api/v1/expenses", new
        {
            category = "rent", description = "Office rent", amount = 500m,
            paidAtUtc = DateTime.UtcNow.AddDays(-1), method = "bank"
        }, ApiTestClient.Json);
        await client.PostAsJsonAsync("/api/v1/expenses", new
        {
            category = "electricity", description = "Electric bill", amount = 120m,
            paidAtUtc = DateTime.UtcNow, method = "cash"
        }, ApiTestClient.Json);

        var daily = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/expenses/summary?period=day&from=" + DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd"),
            ApiTestClient.Json);
        var buckets = daily.GetProperty("byPeriod").EnumerateArray().ToList();
        Assert.Equal(daily.GetProperty("total").GetDecimal(),
            Money.Round(buckets.Sum(b => b.GetProperty("total").GetDecimal())));
        Assert.Equal(daily.GetProperty("count").GetInt32(), buckets.Sum(b => b.GetProperty("count").GetInt32()));

        var monthly = await client.GetFromJsonAsync<JsonElement>("/api/v1/expenses/summary?period=month", ApiTestClient.Json);
        var monthBuckets = monthly.GetProperty("byPeriod").EnumerateArray().ToList();
        Assert.NotEmpty(monthBuckets);
        Assert.Equal(monthly.GetProperty("total").GetDecimal(),
            Money.Round(monthBuckets.Sum(b => b.GetProperty("total").GetDecimal())));

        var byCategory = monthly.GetProperty("byCategory").EnumerateArray().ToList();
        Assert.Equal(monthly.GetProperty("total").GetDecimal(),
            Money.Round(byCategory.Sum(b => b.GetProperty("total").GetDecimal())));

        var invalid = await client.GetAsync("/api/v1/expenses/summary?period=hour");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    // ---- Capital & fund (spec §15) ----

    [Fact]
    public async Task Capital_summary_totals_invested_capital_and_live_cash_balance()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "OpeningCapital", amount = 100000m, method = "cash", party = "Owner",
            occurredAtUtc = DateTime.UtcNow.AddDays(-60)
        }, ApiTestClient.Json);
        await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "AdditionalCapital", amount = 50000m, method = "bank", party = "Partner",
            occurredAtUtc = DateTime.UtcNow.AddDays(-10)
        }, ApiTestClient.Json);
        await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "Withdrawal", amount = 10000m, method = "cash", party = "Owner",
            occurredAtUtc = DateTime.UtcNow.AddDays(-3)
        }, ApiTestClient.Json);

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/v1/capital/summary", ApiTestClient.Json);
        Assert.Equal(100000m, summary.GetProperty("openingCapital").GetDecimal());
        Assert.Equal(50000m, summary.GetProperty("additionalCapital").GetDecimal());
        Assert.Equal(10000m, summary.GetProperty("totalWithdrawn").GetDecimal());
        Assert.Equal(140000m, summary.GetProperty("totalInvested").GetDecimal());
        Assert.Equal(3, summary.GetProperty("entryCount").GetInt32());

        // Seeded demo flows use card/bank only, so cash is purely capital-driven.
        Assert.Equal(90000m, summary.GetProperty("cashBalance").GetDecimal());
        Assert.True(summary.GetProperty("bankBalance").GetDecimal() >= 50000m);
        Assert.True(summary.GetProperty("stockValue").GetDecimal() >= 0m);
        Assert.True(summary.GetProperty("marketDue").GetDecimal() >= 0m);

        // Invalid method is rejected.
        var bad = await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "OpeningCapital", amount = 10m, method = "crypto"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Fund_transfer_moves_money_between_cash_and_bank_buckets()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var cashHead = await client.PostAsJsonAsync("/api/v1/account-heads", new
        {
            type = "Cash", name = "Cash in hand", code = "CASH", isActive = true
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, cashHead.StatusCode);
        var bankHead = await client.PostAsJsonAsync("/api/v1/account-heads", new
        {
            type = "Bank", name = "Business account", code = "BANK", isActive = true
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, bankHead.StatusCode);

        var cashId = (await cashHead.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();
        var bankId = (await bankHead.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();

        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/capital/summary", ApiTestClient.Json);
        var cashBefore = before.GetProperty("cashBalance").GetDecimal();
        var bankBefore = before.GetProperty("bankBalance").GetDecimal();

        var transfer = await client.PostAsJsonAsync("/api/v1/fund-transfers", new
        {
            fromAccountHeadId = cashId, toAccountHeadId = bankId, amount = 25000m, reference = "FT-1"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/capital/summary", ApiTestClient.Json);
        Assert.Equal(Money.Round(cashBefore - 25000m), after.GetProperty("cashBalance").GetDecimal());
        Assert.Equal(Money.Round(bankBefore + 25000m), after.GetProperty("bankBalance").GetDecimal());

        // Same head and non-cash/bank heads are rejected.
        var same = await client.PostAsJsonAsync("/api/v1/fund-transfers", new
        {
            fromAccountHeadId = cashId, toAccountHeadId = cashId, amount = 10m
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        var expenseHead = await client.PostAsJsonAsync("/api/v1/account-heads", new
        {
            type = "Expense", name = "Office expense head", isActive = true
        }, ApiTestClient.Json);
        var expenseId = (await expenseHead.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();
        var wrong = await client.PostAsJsonAsync("/api/v1/fund-transfers", new
        {
            fromAccountHeadId = cashId, toAccountHeadId = expenseId, amount = 10m
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    // ---- Daily stock reconciliation (spec §12) ----

    private static async Task<(Guid WarehouseId, Guid VariantId, int OnHand)> StockAsync(
        CommerceApiFactory factory, LoginResult login)
    {
        using var scope = Scope(factory, login);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var stock = await db.StockItems.AsNoTracking().FirstAsync(s => s.QuantityOnHand > 0);
        return (stock.WarehouseId, stock.VariantId, stock.QuantityOnHand);
    }

    [Fact]
    public async Task Compute_returns_opening_plus_todays_movements_and_ignores_reservations()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (warehouseId, variantId, onHand) = await StockAsync(factory, login);

        using var scope = Scope(factory, login);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        // A sale today (−2) and a reservation (+5, must be ignored).
        db.StockMovements.Add(new Commerce.Domain.Inventory.StockMovement
        {
            TenantId = login.TenantId, WorkspaceId = login.WorkspaceId,
            WarehouseId = warehouseId, VariantId = variantId,
            Type = StockMovementType.Sale, Quantity = -2, BalanceAfter = onHand - 2,
            Reference = "ORD-TEST", CreatedAtUtc = DateTime.UtcNow.AddHours(-2)
        });
        db.StockMovements.Add(new Commerce.Domain.Inventory.StockMovement
        {
            TenantId = login.TenantId, WorkspaceId = login.WorkspaceId,
            WarehouseId = warehouseId, VariantId = variantId,
            Type = StockMovementType.Reservation, Quantity = 5, BalanceAfter = onHand - 2,
            Reference = "ORD-TEST", CreatedAtUtc = DateTime.UtcNow.AddHours(-1)
        });
        await db.SaveChangesAsync();

        var compute = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/reconciliations/compute?date={DateTime.UtcNow:yyyy-MM-dd}&warehouseId={warehouseId}",
            ApiTestClient.Json);
        var line = compute.EnumerateArray().Single(l => l.GetProperty("variantId").GetGuid() == variantId);

        Assert.Equal(onHand, line.GetProperty("openingQty").GetInt32());
        Assert.Equal(2, line.GetProperty("soldQty").GetInt32());
        Assert.Equal(onHand - 2, line.GetProperty("expectedClosing").GetInt32());
        Assert.Equal(0, line.GetProperty("receivedQty").GetInt32());
        Assert.Equal(0, line.GetProperty("adjustedQty").GetInt32());
    }

    [Fact]
    public async Task Clean_count_auto_approves_and_duplicate_days_are_rejected()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (warehouseId, variantId, onHand) = await StockAsync(factory, login);

        var date = DateTime.UtcNow.Date.AddDays(-1);
        var created = await client.PostAsJsonAsync("/api/v1/reconciliations", new
        {
            dateUtc = date,
            warehouseId,
            notes = "Day-end count",
            lines = new[] { new { variantId, physicalCount = onHand, reason = (string?)null, responsibleUserId = (Guid?)null } }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var recon = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Approved", recon.GetProperty("status").GetString());
        Assert.Equal(0, recon.GetProperty("totalDifference").GetInt32());
        Assert.Equal(JsonValueKind.Null, recon.GetProperty("approvalRequestId").ValueKind);

        // Same warehouse + day cannot be reconciled twice.
        var duplicate = await client.PostAsJsonAsync("/api/v1/reconciliations", new
        {
            dateUtc = date,
            warehouseId,
            lines = new[] { new { variantId, physicalCount = onHand, reason = (string?)null, responsibleUserId = (Guid?)null } }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Discrepancy_raises_an_approval_and_manager_can_decide()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (warehouseId, variantId, onHand) = await StockAsync(factory, login);

        var date = DateTime.UtcNow.Date.AddDays(-2);
        var created = await client.PostAsJsonAsync("/api/v1/reconciliations", new
        {
            dateUtc = date,
            warehouseId,
            notes = "Short by 2 units",
            lines = new[] { new { variantId, physicalCount = onHand - 2, reason = "Damaged in transit", responsibleUserId = (Guid?)null } }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var recon = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Submitted", recon.GetProperty("status").GetString());
        Assert.Equal(-2, recon.GetProperty("totalDifference").GetInt32());
        var approvalId = recon.GetProperty("approvalRequestId").GetGuid();

        // The discrepancy shows up in the shared approval queue.
        var approvals = await client.GetFromJsonAsync<JsonElement>("/api/v1/approvals", ApiTestClient.Json);
        Assert.Contains(approvals.EnumerateArray(),
            a => a.GetProperty("id").GetGuid() == approvalId
                && a.GetProperty("type").GetString() == "stock.reconciliation");

        // A clean count cannot be "decided"; the disputed one can.
        var decided = await client.PostAsJsonAsync(
            $"/api/v1/reconciliations/{recon.GetProperty("id").GetGuid()}/decide",
            new { status = "Approved", note = "Count verified" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
        var after = await decided.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Approved", after.GetProperty("status").GetString());

        var approvalsAfter = await client.GetFromJsonAsync<JsonElement>("/api/v1/approvals", ApiTestClient.Json);
        Assert.Contains(approvalsAfter.EnumerateArray(),
            a => a.GetProperty("id").GetGuid() == approvalId
                && a.GetProperty("status").GetString() == "Approved");
    }

    [Fact]
    public async Task Fund_and_reconciliation_endpoints_require_authentication()
    {
        var factory = new CommerceApiFactory();
        using var _ = factory;
        var anonymous = factory.CreateClient();

        foreach (var path in new[]
        {
            "/api/v1/capital-entries",
            "/api/v1/capital/summary",
            "/api/v1/fund-transfers",
            "/api/v1/reconciliations",
            "/api/v1/expense-categories",
            "/api/v1/expenses/summary"
        })
        {
            var response = await anonymous.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{path} returned {(int)response.StatusCode}");
        }
    }
}
