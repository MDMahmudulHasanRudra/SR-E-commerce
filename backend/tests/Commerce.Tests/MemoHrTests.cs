using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Common;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Phase 6: sales memos (draft/confirm/cancel and invoice generation,
/// spec §16) and employees/salary (generate, pay through an Expense, ledger,
/// spec §17).</summary>
public sealed class MemoHrTests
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

    private static async Task<Guid> StockedVariantAsync(CommerceApiFactory factory, LoginResult login)
    {
        using var scope = Scope(factory, login, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var stock = await db.StockItems.AsNoTracking()
            .Where(s => s.QuantityOnHand > 20)
            .OrderByDescending(s => s.QuantityOnHand)
            .FirstAsync();
        return stock.VariantId;
    }

    private static async Task<JsonElement> CreateMemoAsync(HttpClient client, Guid variantId, int quantity,
        decimal unitPrice = 50m, decimal discount = 0m, string customer = "Memo Buyer")
    {
        var response = await client.PostAsJsonAsync("/api/v1/memos", new
        {
            customerId = (Guid?)null,
            customerName = customer,
            customerPhone = "01700000000",
            customerEmail = "memo@example.test",
            dateUtc = (DateTime?)null,
            notes = "Phase 6 memo",
            lines = new[]
            {
                new { variantId = (Guid?)variantId, productName = "Memo Item", sku = "MEMO-1",
                    quantity, unitPrice, discountAmount = discount }
            }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
    }

    // ---- Memos (spec §16) ----

    [Fact]
    public async Task Draft_memo_never_moves_stock_or_creates_an_order()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        int movementsBefore, ordersBefore;
        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            movementsBefore = await db.StockMovements.CountAsync();
            ordersBefore = await db.Orders.CountAsync();
        }

        var memo = await CreateMemoAsync(client, variantId, 3, 50m, 10m, "Draft Buyer");
        Assert.StartsWith("MEMO-", memo.GetProperty("memoNumber").GetString());
        Assert.Equal("Draft", memo.GetProperty("status").GetString());
        Assert.Equal(150m, memo.GetProperty("subtotal").GetDecimal());
        Assert.Equal(10m, memo.GetProperty("discountTotal").GetDecimal());
        Assert.Equal(140m, memo.GetProperty("total").GetDecimal());

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            Assert.Equal(movementsBefore, await db.StockMovements.CountAsync());
            Assert.Equal(ordersBefore, await db.Orders.CountAsync());
        }
    }

    [Fact]
    public async Task Confirmed_memo_generates_a_sales_invoice_and_moves_stock()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        var memo = await CreateMemoAsync(client, variantId, 2, 75m, 0m, "Invoice Buyer");
        var memoId = memo.GetProperty("id").GetGuid();

        // Invoicing a draft is rejected — it must be confirmed first.
        var early = await client.PostAsync($"/api/v1/memos/{memoId}/invoice", null);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        var confirm = await client.PostAsJsonAsync($"/api/v1/memos/{memoId}/status",
            new { status = "Confirmed" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var invoice = await client.PostAsync($"/api/v1/memos/{memoId}/invoice", null);
        Assert.Equal(HttpStatusCode.OK, invoice.StatusCode);
        var invoiced = await invoice.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);

        var orderId = invoiced.GetProperty("generatedOrderId").GetGuid();
        Assert.NotEqual(Guid.Empty, invoiced.GetProperty("invoiceId").GetGuid());
        Assert.StartsWith("ORD-", invoiced.GetProperty("generatedOrderNumber").GetString());

        // The real order carries the memo's prices and a generated invoice.
        var order = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/orders/{orderId}", ApiTestClient.Json);
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        Assert.Equal("memo", order.GetProperty("source").GetString());
        Assert.Equal(150m, order.GetProperty("grandTotal").GetDecimal());
        Assert.Equal("Issued", order.GetProperty("invoice").GetProperty("status").GetString());
        var line = order.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(75m, line.GetProperty("unitPrice").GetDecimal());

        // Stock left the warehouse exactly once for this order.
        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var orderNumber = order.GetProperty("orderNumber").GetString();
            var sales = await db.StockMovements.AsNoTracking()
                .Where(m => m.Reference == orderNumber)
                .ToListAsync();
            Assert.Equal(-2, sales.Sum(m => m.Quantity));
        }

        // Generating again is a conflict, and the memo can no longer be cancelled.
        var again = await client.PostAsync($"/api/v1/memos/{memoId}/invoice", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var cancel = await client.PostAsJsonAsync($"/api/v1/memos/{memoId}/status",
            new { status = "Cancelled" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
    }

    [Fact]
    public async Task Cancel_and_delete_rules_keep_only_drafts_editable()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        var memo = await CreateMemoAsync(client, variantId, 1, 30m);
        var memoId = memo.GetProperty("id").GetGuid();

        // Drafts are editable.
        var update = await client.PutAsJsonAsync($"/api/v1/memos/{memoId}", new
        {
            customerId = (Guid?)null,
            customerName = "Edited Buyer",
            customerPhone = (string?)null,
            customerEmail = (string?)null,
            dateUtc = (DateTime?)null,
            notes = "Edited",
            lines = new[]
            {
                new { variantId = (Guid?)variantId, productName = "Edited Item", sku = "MEMO-1",
                    quantity = 4, unitPrice = 25m, discountAmount = 0m }
            }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var edited = await update.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Edited Buyer", edited.GetProperty("customerName").GetString());
        Assert.Equal(100m, edited.GetProperty("total").GetDecimal());

        // Confirming freezes editing.
        await client.PostAsJsonAsync($"/api/v1/memos/{memoId}/status",
            new { status = "Confirmed" }, ApiTestClient.Json);
        var frozen = await client.PutAsJsonAsync($"/api/v1/memos/{memoId}", new
        {
            customerName = "Nope",
            lines = Array.Empty<object>()
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, frozen.StatusCode);
        var deleteConfirmed = await client.DeleteAsync($"/api/v1/memos/{memoId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteConfirmed.StatusCode);

        // A fresh draft can be cancelled, then is no longer deletable but is listed.
        var draft = await CreateMemoAsync(client, variantId, 1, 10m, customer: "Cancel Buyer");
        var draftId = draft.GetProperty("id").GetGuid();
        var cancel = await client.PostAsJsonAsync($"/api/v1/memos/{draftId}/status",
            new { status = "Cancelled" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var cancelled = await cancel.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Cancelled", cancelled.GetProperty("status").GetString());
        Assert.NotNull(cancelled.GetProperty("cancelledAtUtc").GetString());

        var list = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/memos?status=Cancelled", ApiTestClient.Json);
        Assert.Contains(list.EnumerateArray(),
            m => m.GetProperty("id").GetGuid() == draftId);
    }

    // ---- Employees & salary (spec §17) ----

    private static async Task<Guid> CreateEmployeeAsync(HttpClient client, string name = "Rahim Uddin",
        decimal salary = 20000m)
    {
        var response = await client.PostAsJsonAsync("/api/v1/employees", new
        {
            name,
            phone = "01800000000",
            email = "rahim@example.test",
            designation = "Store keeper",
            department = "Operations",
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
    public async Task Salary_generate_pay_books_one_expense_and_fills_the_ledger()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var employeeId = await CreateEmployeeAsync(client, "Salaried Employee", 18000m);

        // Generate creates one pending row; regenerating the same month adds none.
        var generated = await client.PostAsJsonAsync("/api/v1/salaries/generate",
            new { period = "2026-11" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, generated.StatusCode);
        var rows = await generated.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var first = rows.EnumerateArray().Single(r => r.GetProperty("employeeId").GetGuid() == employeeId);
        Assert.Equal("Pending", first.GetProperty("status").GetString());
        Assert.Equal(18000m, first.GetProperty("amount").GetDecimal());

        var again = await client.PostAsJsonAsync("/api/v1/salaries/generate",
            new { period = "2026-11" }, ApiTestClient.Json);
        var againRows = await again.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.DoesNotContain(againRows.EnumerateArray(),
            r => r.GetProperty("employeeId").GetGuid() == employeeId);

        // Paying the row records a real Expense with the salary category.
        var salaryId = first.GetProperty("id").GetGuid();
        var pay = await client.PostAsJsonAsync($"/api/v1/salaries/{salaryId}/pay",
            new { method = "bank", paidAtUtc = (DateTime?)null }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, pay.StatusCode);
        var paid = await pay.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        var expenseId = paid.GetProperty("expenseId").GetGuid();

        using (var scope = Scope(factory, login, UserRole.Owner))
        {
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var expense = await db.Expenses.AsNoTracking().SingleAsync(e => e.Id == expenseId);
            Assert.Equal(18000m, expense.Amount);
            Assert.Equal("bank", expense.Method);
            Assert.Contains("Salaried Employee", expense.Description);
        }

        // Paying twice is rejected.
        var twice = await client.PostAsJsonAsync($"/api/v1/salaries/{salaryId}/pay",
            new { method = "cash", paidAtUtc = (DateTime?)null }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);

        // The employee ledger reports the payment and totals.
        var ledger = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/employees/{employeeId}/ledger", ApiTestClient.Json);
        Assert.Equal(18000m, ledger.GetProperty("totalPaid").GetDecimal());
        Assert.Equal(0m, ledger.GetProperty("pendingAmount").GetDecimal());
        Assert.Contains(ledger.GetProperty("lines").EnumerateArray(),
            l => l.GetProperty("id").GetGuid() == salaryId);
    }

    [Fact]
    public async Task Advance_and_bonus_are_separate_expense_categories()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var employeeId = await CreateEmployeeAsync(client, "Advance Employee", 10000m);

        var advance = await client.PostAsJsonAsync("/api/v1/salaries", new
        {
            employeeId, kind = "Advance", period = (string?)null, amount = 3000m, note = "Medical"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, advance.StatusCode);

        var bonus = await client.PostAsJsonAsync("/api/v1/salaries", new
        {
            employeeId, kind = "Bonus", period = (string?)null, amount = 1500m, note = "Eid"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, bonus.StatusCode);

        foreach (var (response, category) in new[]
                 {
                     (advance, "Salary advance"),
                     (bonus, "Bonus")
                 })
        {
            var row = await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
            var paid = await client.PostAsJsonAsync(
                $"/api/v1/salaries/{row.GetProperty("id").GetGuid()}/pay",
                new { method = "cash", paidAtUtc = (DateTime?)null }, ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
            var paidRow = await paid.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);

            using var scope = Scope(factory, login, UserRole.Owner);
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var expense = await db.Expenses.AsNoTracking()
                .SingleAsync(e => e.Id == paidRow.GetProperty("expenseId").GetGuid());
            Assert.Equal(category, expense.Category);
        }

        // Net salary for a month must not collide with advances/bonuses.
        var salary = await client.PostAsJsonAsync("/api/v1/salaries/generate",
            new { period = "2026-10" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, salary.StatusCode);
    }

    [Fact]
    public async Task Employee_with_salary_history_is_deactivated_not_deleted()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var fresh = await CreateEmployeeAsync(client, "No History");
        var removed = await client.DeleteAsync($"/api/v1/employees/{fresh}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var listAfterDelete = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/employees", ApiTestClient.Json);
        Assert.DoesNotContain(listAfterDelete.EnumerateArray(),
            e => e.GetProperty("id").GetGuid() == fresh);

        var withHistory = await CreateEmployeeAsync(client, "Has History", 12000m);
        var salary = await client.PostAsJsonAsync("/api/v1/salaries", new
        {
            employeeId = withHistory, kind = "Salary", period = "2026-09", amount = 12000m,
            note = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, salary.StatusCode);

        var deactivate = await client.DeleteAsync($"/api/v1/employees/{withHistory}");
        Assert.Equal(HttpStatusCode.NoContent, deactivate.StatusCode);

        var all = await client.GetFromJsonAsync<JsonElement>("/api/v1/employees", ApiTestClient.Json);
        var kept = all.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == withHistory);
        Assert.False(kept.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Memo_and_hr_endpoints_require_authentication()
    {
        var factory = new CommerceApiFactory();
        using var _ = factory;
        var anonymous = factory.CreateClient();

        foreach (var path in new[]
        {
            "/api/v1/memos",
            "/api/v1/employees",
            "/api/v1/salaries"
        })
        {
            var response = await anonymous.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{path} returned {(int)response.StatusCode}");
        }
    }
}
