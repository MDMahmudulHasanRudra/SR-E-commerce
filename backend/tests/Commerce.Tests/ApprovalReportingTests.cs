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

/// <summary>Phase 7: returns and reconciliation flow through the shared approval
/// queue, and the consolidated management reports (all ledgers, receipts &amp;
/// payments, balance statement) read the same records as the rest of the app
/// (spec §18, §19, §22).</summary>
public sealed class ApprovalReportingTests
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

    private static async Task<(Guid VariantId, Guid WarehouseId, int OnHand)> StockedVariantAsync(
        CommerceApiFactory factory, LoginResult login)
    {
        using var scope = Scope(factory, login, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var stock = await db.StockItems.AsNoTracking()
            .Where(s => s.QuantityOnHand > 20)
            .OrderByDescending(s => s.QuantityOnHand)
            .FirstAsync();
        return (stock.VariantId, stock.WarehouseId, stock.QuantityOnHand);
    }

    private static async Task<JsonElement> CreateConfirmedOrderAsync(HttpClient client, Guid variantId,
        int quantity, string buyer)
    {
        var created = await client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = (Guid?)null,
            customerName = buyer,
            customerEmail = "phase7@example.test",
            customerPhone = (string?)null,
            items = new[] { new { variantId, quantity } },
            couponCode = (string?)null,
            shippingTotal = 0m,
            notes = "Phase 7 approval test",
            shippingAddressJson = (string?)null,
            source = "standalone",
            externalOrderId = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);

        var confirm = await client.PostAsJsonAsync(
            $"/api/v1/orders/{order.GetProperty("id").GetGuid()}/status",
            new { status = "Confirmed", note = "Ready to ship" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        return await confirm.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
    }

    // ---- Returns enter the approval queue (spec §19) ----

    [Fact]
    public async Task Return_enters_the_approval_queue_and_the_decision_processes_it()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (variantId, warehouseId, _) = await StockedVariantAsync(factory, login);

        // Two lots so the return must restore the exact lot that was sold.
        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var landed = scope.ServiceProvider.GetRequiredService<LandedCostService>();
            await landed.CreateBatchAsync(new LandedCostInput(
                variantId, warehouseId, 10, 5m, 15m, "APR-A", null, null));
            await landed.CreateBatchAsync(new LandedCostInput(
                variantId, warehouseId, 10, 8m, 15m, "APR-B", null, null));
            await db.SaveChangesAsync();
        }

        var order = await CreateConfirmedOrderAsync(client, variantId, 5, "Return Buyer");
        var orderId = order.GetProperty("id").GetGuid();

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var batches = await db.Batches.AsNoTracking()
                .Where(b => b.VariantId == variantId).ToListAsync();
            Assert.Equal(5, batches.Single(b => b.LotNumber == "APR-A").QuantityRemaining);
            Assert.Equal(10, batches.Single(b => b.LotNumber == "APR-B").QuantityRemaining);
        }

        var requested = await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/returns", new
        {
            reason = "Damaged on arrival",
            refundAmount = 25m,
            itemsJson = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
        var withReturn = await requested.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var returnRow = withReturn.GetProperty("returns").EnumerateArray().Single();
        var returnId = returnRow.GetProperty("id").GetGuid();
        Assert.Equal("Requested", returnRow.GetProperty("status").GetString());

        // The return shows up in the shared queue — no separate return approval table.
        var approvals = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/approvals?status=Pending", ApiTestClient.Json);
        var approval = approvals.EnumerateArray().Single(a =>
            a.GetProperty("type").GetString() == "order.return"
            && a.GetProperty("targetId").GetString() == returnId.ToString());

        // A decision applies the real action: refund + stock/lot restore.
        var decide = await client.PostAsJsonAsync(
            $"/api/v1/approvals/{approval.GetProperty("id").GetGuid()}/decide",
            new { status = "Approved", note = "Refund approved" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, decide.StatusCode);
        var decided = await decide.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Approved", decided.GetProperty("status").GetString());
        Assert.NotNull(decided.GetProperty("decidedAtUtc").GetString());

        var after = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/orders/{orderId}", ApiTestClient.Json);
        Assert.Equal("Refunded", after.GetProperty("returns").EnumerateArray()
            .Single().GetProperty("status").GetString());
        Assert.Equal(25m, after.GetProperty("refundedTotal").GetDecimal());

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var batches = await db.Batches.AsNoTracking()
                .Where(b => b.VariantId == variantId).ToListAsync();
            Assert.Equal(10, batches.Single(b => b.LotNumber == "APR-A").QuantityRemaining);
            Assert.Equal(10, batches.Single(b => b.LotNumber == "APR-B").QuantityRemaining);

            var orderNumber = after.GetProperty("orderNumber").GetString();
            var restored = await db.StockMovements.AsNoTracking()
                .Where(m => m.Reference == orderNumber && m.Type == StockMovementType.Return)
                .SumAsync(m => m.Quantity);
            Assert.Equal(5, restored);

            var refund = await db.Refunds.AsNoTracking().SingleAsync(r => r.OrderId == orderId);
            Assert.Equal(25m, refund.Amount);
            Assert.Equal("completed", refund.Status);
        }

        // The request cannot be decided twice.
        var twice = await client.PostAsJsonAsync(
            $"/api/v1/approvals/{approval.GetProperty("id").GetGuid()}/decide",
            new { status = "Rejected", note = "Too late" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
    }

    [Fact]
    public async Task Rejecting_a_return_keeps_stock_and_marks_the_return_rejected()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (variantId, _, _) = await StockedVariantAsync(factory, login);
        var order = await CreateConfirmedOrderAsync(client, variantId, 2, "Reject Buyer");
        var orderId = order.GetProperty("id").GetGuid();

        var requested = await client.PostAsJsonAsync($"/api/v1/orders/{orderId}/returns", new
        {
            reason = "Changed mind", refundAmount = 10m, itemsJson = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
        var returnId = (await requested.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("returns").EnumerateArray().Single()
            .GetProperty("id").GetGuid();

        var approvals = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/approvals?status=Pending", ApiTestClient.Json);
        var approvalId = approvals.EnumerateArray().Single(a =>
            a.GetProperty("targetId").GetString() == returnId.ToString()).GetProperty("id").GetGuid();

        var decide = await client.PostAsJsonAsync($"/api/v1/approvals/{approvalId}/decide",
            new { status = "Rejected", note = "Outside return window" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, decide.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/orders/{orderId}", ApiTestClient.Json);
        Assert.Equal("Rejected", after.GetProperty("returns").EnumerateArray()
            .Single().GetProperty("status").GetString());
        Assert.Equal(0m, after.GetProperty("refundedTotal").GetDecimal());

        using var scope = Scope(factory, login, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        Assert.False(await db.Refunds.AsNoTracking().AnyAsync(r => r.OrderId == orderId));
    }

    // ---- Reconciliation decisions through the shared queue ----

    [Fact]
    public async Task Approving_a_reconciliation_from_the_queue_applies_the_count()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var (variantId, warehouseId, onHand) = await StockedVariantAsync(factory, login);

        var created = await client.PostAsJsonAsync("/api/v1/reconciliations", new
        {
            dateUtc = DateTime.UtcNow.Date.AddDays(-1),
            warehouseId,
            notes = "Two units short",
            lines = new[]
            {
                new { variantId, physicalCount = onHand - 2, reason = "Damaged", responsibleUserId = (Guid?)null }
            }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var recon = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Submitted", recon.GetProperty("status").GetString());
        var reconId = recon.GetProperty("id").GetGuid();
        var approvalId = recon.GetProperty("approvalRequestId").GetGuid();

        var decide = await client.PostAsJsonAsync($"/api/v1/approvals/{approvalId}/decide",
            new { status = "Approved", note = "Count verified" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, decide.StatusCode);
        var decided = await decide.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Approved", decided.GetProperty("status").GetString());

        // The decision changed the reconciliation, not just the approval badge.
        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var stored = await db.StockReconciliations.AsNoTracking().SingleAsync(r => r.Id == reconId);
            Assert.Equal(ReconciliationStatus.Approved, stored.Status);

            var approval = await db.ApprovalRequests.AsNoTracking().SingleAsync(a => a.Id == approvalId);
            Assert.Equal(ApprovalStatus.Approved, approval.Status);
            Assert.NotNull(approval.DecidedByUserId);
        }
    }

    // ---- Consolidated management reports (spec §18) ----

    private static async Task<Guid> CreateEmployeeAsync(HttpClient client, string name, decimal salary)
    {
        var response = await client.PostAsJsonAsync("/api/v1/employees", new
        {
            name,
            phone = "01711111111",
            email = "report@example.test",
            designation = "Accountant",
            department = "Finance",
            joinedAtUtc = (DateTime?)null,
            monthlySalary = salary,
            isActive = true,
            address = "Dhaka",
            notes = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task All_ledgers_rolls_up_clients_suppliers_and_employees()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var employeeId = await CreateEmployeeAsync(client, "Report Accountant", 5000m);
        var salary = await client.PostAsJsonAsync("/api/v1/salaries", new
        {
            employeeId, kind = "Salary", period = "2026-11", amount = 5000m, note = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, salary.StatusCode);

        var report = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/reports/all-ledgers", ApiTestClient.Json);

        Assert.Equal(JsonValueKind.Array, report.GetProperty("customers").ValueKind);
        Assert.Equal(JsonValueKind.Array, report.GetProperty("suppliers").ValueKind);
        var employees = report.GetProperty("employees").EnumerateArray().ToList();
        var row = employees.Single(e => e.GetProperty("id").GetGuid() == employeeId);
        Assert.Equal("Report Accountant", row.GetProperty("name").GetString());
        Assert.Equal(5000m, row.GetProperty("pending").GetDecimal());
        Assert.True(report.GetProperty("totalEmployeePending").GetDecimal() >= 5000m);

        // Totals are the rounded sum of their rows.
        var customers = report.GetProperty("customers").EnumerateArray().ToList();
        Assert.Equal(Money.Round(customers.Sum(c => c.GetProperty("outstanding").GetDecimal())),
            report.GetProperty("totalReceivable").GetDecimal());
        Assert.Equal(
            Money.Round(employees.Sum(e => e.GetProperty("pending").GetDecimal())),
            report.GetProperty("totalEmployeePending").GetDecimal());

        // The search filter narrows the employee roll-up.
        var filtered = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/reports/all-ledgers?search=Report%20Accountant", ApiTestClient.Json);
        Assert.Contains(filtered.GetProperty("employees").EnumerateArray(),
            e => e.GetProperty("id").GetGuid() == employeeId);
    }

    [Fact]
    public async Task Receipts_and_payments_report_totals_capital_entries_and_expenses()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var capital = await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "AdditionalCapital", amount = 1000m, method = "cash", party = "Owner",
            occurredAtUtc = DateTime.UtcNow, note = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, capital.StatusCode);
        var capitalId = (await capital.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();

        var expense = await client.PostAsJsonAsync("/api/v1/expenses", new
        {
            category = "rent",
            description = "Phase 7 receipts test",
            amount = 400m,
            paidAtUtc = DateTime.UtcNow,
            method = "bank"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, expense.StatusCode);
        var expenseId = (await expense.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("id").GetGuid();

        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var report = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/reports/receipts-payments?from={today}&to={today}", ApiTestClient.Json);

        var lines = report.GetProperty("lines").EnumerateArray().ToList();
        var receipt = lines.Single(l => l.GetProperty("id").GetGuid() == capitalId);
        Assert.Equal("Receipt", receipt.GetProperty("kind").GetString());
        Assert.Equal(1000m, receipt.GetProperty("amount").GetDecimal());
        var payment = lines.Single(l => l.GetProperty("id").GetGuid() == expenseId);
        Assert.Equal("Payment", payment.GetProperty("kind").GetString());
        Assert.Equal(400m, payment.GetProperty("amount").GetDecimal());

        var totalReceipts = report.GetProperty("totalReceipts").GetDecimal();
        var totalPayments = report.GetProperty("totalPayments").GetDecimal();
        Assert.True(totalReceipts >= 1000m);
        Assert.True(totalPayments >= 400m);
        Assert.Equal(Money.Round(totalReceipts - totalPayments), report.GetProperty("net").GetDecimal());
        Assert.Equal(lines.Count(l => l.GetProperty("kind").GetString() == "Receipt"),
            report.GetProperty("receiptCount").GetInt32());
        Assert.Equal(lines.Count(l => l.GetProperty("kind").GetString() == "Payment"),
            report.GetProperty("paymentCount").GetInt32());

        // An inverted range is a validation error.
        var invalid = await client.GetAsync(
            $"/api/v1/reports/receipts-payments?from={today}&to=2020-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Balance_statement_balances_assets_against_liabilities_and_capital()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        await client.PostAsJsonAsync("/api/v1/capital-entries", new
        {
            type = "OpeningCapital", amount = 50000m, method = "cash", party = "Owner",
            occurredAtUtc = DateTime.UtcNow, note = (string?)null
        }, ApiTestClient.Json);

        var balance = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/reports/balance", ApiTestClient.Json);
        var capital = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/capital/summary", ApiTestClient.Json);

        Assert.Equal(capital.GetProperty("stockValue").GetDecimal(),
            balance.GetProperty("stockValue").GetDecimal());
        Assert.Equal(capital.GetProperty("cashBalance").GetDecimal(),
            balance.GetProperty("cashBalance").GetDecimal());
        Assert.Equal(capital.GetProperty("bankBalance").GetDecimal(),
            balance.GetProperty("bankBalance").GetDecimal());
        Assert.Equal(capital.GetProperty("marketDue").GetDecimal(),
            balance.GetProperty("receivables").GetDecimal());
        Assert.Equal(capital.GetProperty("totalInvested").GetDecimal(),
            balance.GetProperty("capitalInvested").GetDecimal());

        var assets = balance.GetProperty("assets").EnumerateArray().ToList();
        var liabilities = balance.GetProperty("liabilities").EnumerateArray().ToList();
        var equity = balance.GetProperty("equity").EnumerateArray().ToList();
        Assert.NotEmpty(assets);
        Assert.NotEmpty(liabilities);
        Assert.NotEmpty(equity);

        var assetTotal = Money.Round(assets.Sum(a => a.GetProperty("amount").GetDecimal()));
        var liabilityTotal = Money.Round(liabilities.Sum(l => l.GetProperty("amount").GetDecimal()));
        Assert.Equal(Money.Round(balance.GetProperty("stockValue").GetDecimal()
                + balance.GetProperty("cashBalance").GetDecimal()
                + balance.GetProperty("bankBalance").GetDecimal()
                + balance.GetProperty("receivables").GetDecimal()),
            assetTotal);
        Assert.Equal(Money.Round(assetTotal - liabilityTotal),
            balance.GetProperty("netPosition").GetDecimal());
        Assert.Equal(50000m, balance.GetProperty("capitalInvested").GetDecimal());
    }

    [Fact]
    public async Task Management_report_endpoints_require_authentication()
    {
        var factory = new CommerceApiFactory();
        using var _ = factory;
        var anonymous = factory.CreateClient();

        foreach (var path in new[]
        {
            "/api/v1/reports/all-ledgers",
            "/api/v1/reports/receipts-payments",
            "/api/v1/reports/balance"
        })
        {
            var response = await anonymous.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{path} returned {(int)response.StatusCode}");
        }
    }
}
