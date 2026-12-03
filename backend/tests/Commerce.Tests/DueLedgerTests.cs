using System.Net;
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

/// <summary>Phase 3: market due, ageing, customer/supplier ledgers, China RMB ledger,
/// frozen per-transaction FX rates and account statements.</summary>
public sealed class DueLedgerTests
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

    [Fact]
    public async Task Market_due_lists_only_unpaid_customer_balances_with_matching_ageing()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var payload = await client.GetFromJsonAsync<JsonElement>("/api/v1/market-due", ApiTestClient.Json);
        Assert.Equal(JsonValueKind.Object, payload.ValueKind);

        var rows = payload.GetProperty("rows").EnumerateArray().ToList();
        var total = payload.GetProperty("totalOutstanding").GetDecimal();

        // Every listed customer owes something; nobody fully paid appears.
        Assert.All(rows, r => Assert.True(r.GetProperty("outstanding").GetDecimal() > 0m));
        Assert.Equal(rows.Count, payload.GetProperty("customerCount").GetInt32());
        Assert.Equal(Money.Round(rows.Sum(r => r.GetProperty("outstanding").GetDecimal())), total);

        // Ageing buckets partition the total exactly.
        var ageing = payload.GetProperty("ageing").EnumerateArray().ToList();
        Assert.Equal(4, ageing.Count);
        Assert.Equal(total, Money.Round(ageing.Sum(a => a.GetProperty("amount").GetDecimal())));

        // Demo seed has unpaid/partial orders, so at least one customer is due.
        Assert.NotEmpty(rows);
        Assert.True(total > 0m);
    }

    [Fact]
    public async Task Customer_ledger_running_balance_ends_at_the_outstanding_amount()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        using var scope = Scope(factory, login);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var customerId = await db.Orders.AsNoTracking()
            .Where(o => o.CustomerId != null && o.PaidTotal < o.GrandTotal && o.Status != OrderStatus.Cancelled)
            .Select(o => o.CustomerId!.Value).FirstAsync();

        var ledger = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/customer-ledgers/{customerId}", ApiTestClient.Json);
        var entries = ledger.GetProperty("entries").EnumerateArray().ToList();
        Assert.NotEmpty(entries);

        // Running balance after each line equals cumulative debits − credits.
        var running = 0m;
        foreach (var entry in entries)
        {
            running = Money.Round(running
                + entry.GetProperty("debit").GetDecimal()
                - entry.GetProperty("credit").GetDecimal());
            Assert.Equal(running, entry.GetProperty("balanceAfter").GetDecimal());
        }

        Assert.Equal(running, ledger.GetProperty("outstanding").GetDecimal());
        Assert.Equal(Money.Round(entries.Sum(e => e.GetProperty("debit").GetDecimal())),
            ledger.GetProperty("invoiced").GetDecimal());
        Assert.Equal(Money.Round(entries.Sum(e => e.GetProperty("credit").GetDecimal())),
            ledger.GetProperty("received").GetDecimal());
    }

    [Fact]
    public async Task Supplier_payment_freezes_the_fx_rate_and_the_china_ledger_uses_it()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        using var scope = Scope(factory, login);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();

        // Convert the demo purchase order into an RMB bill with a frozen rate.
        var po = await db.PurchaseOrders.FirstAsync();
        po.CurrencyCode = "RMB";
        po.FxRate = 15.25m;
        var supplierId = po.SupplierId;
        await db.SaveChangesAsync();

        // Pay part of it in RMB at a different, transaction-level rate.
        var paid = 1000m;
        var txRate = 15.30m;
        var response = await client.PostAsJsonAsync("/api/v1/supplier-payments", new
        {
            supplierId,
            purchaseOrderId = po.Id,
            amount = paid,
            method = "bank",
            reference = "RMB-TX-1",
            currencyCode = "RMB",
            fxRate = txRate
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var payment = await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal("RMB", payment.GetProperty("currencyCode").GetString());
        Assert.Equal(txRate, payment.GetProperty("fxRate").GetDecimal());
        Assert.Equal(Money.Round(paid * txRate), payment.GetProperty("bdtAmount").GetDecimal());

        // The China ledger shows billed / paid / outstanding in RMB with a BDT equivalent.
        var china = await client.GetFromJsonAsync<JsonElement>("/api/v1/china-ledger", ApiTestClient.Json);
        var row = china.GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("supplierId").GetGuid() == supplierId);

        Assert.Equal(po.Total, row.GetProperty("rmbBilled").GetDecimal());
        Assert.Equal(paid, row.GetProperty("rmbPaid").GetDecimal());
        Assert.Equal(Money.Round(po.Total - paid), row.GetProperty("rmbOutstanding").GetDecimal());

        // BDT outstanding values the remainder at the bill's frozen rate (spec §8).
        Assert.Equal(Money.Round((po.Total - paid) * 15.25m), row.GetProperty("bdtOutstanding").GetDecimal());
    }

    [Fact]
    public async Task Supplier_ledger_keeps_bills_and_payments_in_chronological_order()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        using var scope = Scope(factory, login);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var supplierId = await db.Suppliers.AsNoTracking().Select(s => s.Id).FirstAsync();

        var ledger = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/suppliers/{supplierId}/ledger", ApiTestClient.Json);

        Assert.Equal(supplierId, ledger.GetProperty("supplierId").GetGuid());
        var entries = ledger.GetProperty("entries").EnumerateArray().ToList();
        Assert.NotEmpty(entries);

        var dates = entries.Select(e => e.GetProperty("atUtc").GetDateTime()).ToList();
        Assert.Equal(dates.OrderBy(d => d), dates);

        var billed = ledger.GetProperty("billed").GetDecimal();
        var paid = ledger.GetProperty("paid").GetDecimal();
        Assert.Equal(Money.Round(billed - paid), ledger.GetProperty("outstanding").GetDecimal());
        Assert.Equal(billed, Money.Round(entries.Sum(e => e.GetProperty("debit").GetDecimal())));
        Assert.Equal(paid, Money.Round(entries.Sum(e => e.GetProperty("credit").GetDecimal())));
    }

    [Fact]
    public async Task Account_statement_is_chronological_and_balances_to_its_totals()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var payload = await client.GetFromJsonAsync<JsonElement>("/api/v1/account-statement", ApiTestClient.Json);
        var lines = payload.GetProperty("lines").EnumerateArray().ToList();
        Assert.NotEmpty(lines);

        var dates = lines.Select(l => l.GetProperty("date").GetString()).ToList();
        Assert.Equal(dates.OrderBy(d => d, StringComparer.Ordinal), dates);

        var debit = payload.GetProperty("totalDebit").GetDecimal();
        var credit = payload.GetProperty("totalCredit").GetDecimal();
        Assert.Equal(Money.Round(debit - credit), payload.GetProperty("closingBalance").GetDecimal());
        Assert.Equal(lines.Count > 0 ? Money.Round(debit - credit) : 0m,
            payload.GetProperty("closingBalance").GetDecimal());
    }

    [Fact]
    public async Task Ledger_endpoints_require_authentication()
    {
        var factory = new CommerceApiFactory();
        using var _ = factory;
        var anonymous = factory.CreateClient();

        foreach (var path in new[]
        {
            "/api/v1/market-due",
            "/api/v1/customer-ledgers",
            "/api/v1/china-ledger",
            "/api/v1/account-statement"
        })
        {
            var response = await anonymous.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{path} returned {(int)response.StatusCode}");
        }
    }
}
