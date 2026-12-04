using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Domain.Notifications;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Commerce.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Coverage for volume price tiers, gift cards, loyalty, workspace
/// automation (scheduled reorder + email) and purchasing analytics.</summary>
public sealed class RewardAutomationTests
{
    private static async Task<(CommerceApiFactory Factory, HttpClient Client, LoginResult Login)> BootAsync()
    {
        var factory = new CommerceApiFactory();
        var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);
        return (factory, client, login);
    }

    private static async Task<Guid> StockedVariantAsync(CommerceApiFactory factory, LoginResult login)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        var stock = await db.StockItems.AsNoTracking()
            .Where(s => s.QuantityOnHand > 20)
            .OrderByDescending(s => s.QuantityOnHand)
            .FirstAsync();
        return stock.VariantId;
    }

    private static async Task<(Guid VariantId, Guid WarehouseId)> CreateStockedProductAsync(HttpClient client)
    {
        var warehouses = await client.GetFromJsonAsync<JsonElement>("/api/v1/warehouses");
        var warehouseId = warehouses.EnumerateArray()
            .OrderByDescending(w => w.GetProperty("isDefault").GetBoolean())
            .First().GetProperty("id").GetGuid();

        var sku = $"RW{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var created = await client.PostAsJsonAsync("/api/v1/products", new
        {
            name = "Rewards Widget",
            sku,
            shortDescription = (string?)null,
            description = (string?)null,
            categoryId = (Guid?)null,
            brandId = (Guid?)null,
            status = "Active",
            costPrice = 2m,
            basePrice = 10m,
            compareAtPrice = (decimal?)null,
            taxRate = 0m,
            isFeatured = false,
            tags = (string?)null,
            seoTitle = (string?)null,
            seoDescription = (string?)null,
            variants = new[]
            {
                new
                {
                    id = (Guid?)null, name = "Default", sku = $"{sku}-D", attributesJson = (string?)null,
                    costPrice = 2m, price = 10m, isActive = true, isDefault = true
                }
            },
            images = Array.Empty<string>()
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var variantId = product.GetProperty("variants")[0].GetProperty("id").GetGuid();

        var adjusted = await client.PostAsJsonAsync("/api/v1/inventory/adjust", new
        {
            warehouseId,
            variantId,
            quantityDelta = 40,
            note = "Opening stock"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, adjusted.StatusCode);
        return (variantId, warehouseId);
    }

    private static async Task<Guid> CreateCustomerAsync(HttpClient client, string firstName, string? tags = null)
    {
        var response = await client.PostAsJsonAsync("/api/v1/customers", new
        {
            firstName,
            lastName = "Buyer",
            email = $"{firstName.ToLowerInvariant()}-{Guid.NewGuid():N}@example.test",
            phone = (string?)null,
            companyName = (string?)null,
            notes = (string?)null,
            tags,
            isBusiness = false,
            externalSource = (string?)null,
            externalId = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var customer = await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        return customer.GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> CreateOrderAsync(HttpClient client, Guid variantId,
        Guid? customerId = null, int quantity = 1, object? extra = null)
    {
        var response = await PostOrderAsync(client, variantId, customerId, quantity, extra);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))!;
    }

    private static Task<HttpResponseMessage> PostOrderAsync(HttpClient client, Guid variantId,
        Guid? customerId = null, int quantity = 1, object? extra = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["customerId"] = customerId,
            ["customerName"] = customerId is null ? "Rewards Buyer" : null,
            ["customerEmail"] = null,
            ["customerPhone"] = null,
            ["items"] = new[] { new { variantId, quantity } },
            ["couponCode"] = null,
            ["shippingTotal"] = 0m,
            ["notes"] = null,
            ["shippingAddressJson"] = null,
            ["source"] = "standalone",
            ["externalOrderId"] = null
        };
        if (extra is not null)
            foreach (var pair in extra.GetType().GetProperties())
                body[pair.Name] = pair.GetValue(extra);

        return client.PostAsJsonAsync("/api/v1/orders", body, ApiTestClient.Json);
    }

    private static async Task<Guid> EnsureSupplierAsync(HttpClient client)
    {
        var suppliers = await client.GetFromJsonAsync<JsonElement>("/api/v1/suppliers");
        var existing = suppliers.EnumerateArray().FirstOrDefault();
        if (existing.ValueKind == JsonValueKind.Object)
            return existing.GetProperty("id").GetGuid();

        var created = await client.PostAsJsonAsync("/api/v1/suppliers", new
        {
            name = "Rewards Supplier",
            contactName = "Rina",
            email = "supplier@example.test",
            phone = (string?)null,
            address = (string?)null,
            notes = (string?)null,
            isActive = true
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var supplier = await created.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        return supplier.GetProperty("id").GetGuid();
    }

    private static async Task EnableAutomationAsync(HttpClient client, Guid supplierId,
        Action<Dictionary<string, object?>>? mutate = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["autoReorderEnabled"] = true,
            ["autoReorderSupplierId"] = supplierId,
            ["autoReorderIntervalMinutes"] = 5,
            ["emailNewOrders"] = true,
            ["emailLowStock"] = true,
            ["emailUnpaidOrders"] = true,
            ["emailWebhookFailures"] = false,
            ["loyaltyEnabled"] = true,
            ["loyaltyEarnRate"] = 1m,
            ["loyaltyRedemptionEnabled"] = true,
            ["loyaltyPointValue"] = 0.01m
        };
        mutate?.Invoke(body);
        var response = await client.PutAsJsonAsync("/api/v1/settings/automation", body, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<List<EmailMessage>> EmailsAsync(CommerceApiFactory factory, LoginResult login)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>()
            .Set(login.TenantId, login.WorkspaceId, login.UserId, UserRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
        return await db.EmailMessages.AsNoTracking()
            .Where(m => m.WorkspaceId == login.WorkspaceId)
            .OrderByDescending(m => m.CreatedAtUtc)
            .ToListAsync();
    }

    [Fact]
    public async Task Volume_tiers_change_the_price_with_quantity()
    {
        var (factory, client, _) = await BootAsync();
        using var _ = factory;

        var (variantId, _) = await CreateStockedProductAsync(client);
        var customerId = await CreateCustomerAsync(client, "Tier");

        foreach (var tier in new[] { new { min = 1, price = 10m }, new { min = 10, price = 8m } })
        {
            var entry = await client.PostAsJsonAsync("/api/v1/price-lists", new
            {
                customerId,
                tag = (string?)null,
                variantId,
                price = tier.price,
                isActive = true,
                note = (string?)null,
                minQuantity = tier.min
            }, ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Created, entry.StatusCode);
        }

        var shallow = await client.PostAsJsonAsync("/api/v1/pricing/quote",
            new { variantId, quantity = 5, customerId }, ApiTestClient.Json);
        var shallowBody = (await shallow.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("quote");
        Assert.Equal(10m, shallowBody.GetProperty("listPrice").GetDecimal());
        Assert.Equal(1, shallowBody.GetProperty("priceListMinQuantity").GetInt32());

        var deep = await client.PostAsJsonAsync("/api/v1/pricing/quote",
            new { variantId, quantity = 10, customerId }, ApiTestClient.Json);
        var deepBody = (await deep.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))
            .GetProperty("quote");
        Assert.Equal(8m, deepBody.GetProperty("listPrice").GetDecimal());
        Assert.Equal(10, deepBody.GetProperty("priceListMinQuantity").GetInt32());
        Assert.Contains("10+", deepBody.GetProperty("priceListName").GetString());

        var order = await CreateOrderAsync(client, variantId, customerId, quantity: 10);
        Assert.Equal(8m, order.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal());

        var duplicate = await client.PostAsJsonAsync("/api/v1/price-lists", new
        {
            customerId, tag = (string?)null, variantId, price = 7m, isActive = true, note = (string?)null,
            minQuantity = 10
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var invalid = await client.PostAsJsonAsync("/api/v1/price-lists", new
        {
            customerId, tag = (string?)null, variantId, price = 7m, isActive = true, note = (string?)null,
            minQuantity = 0
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var listed = await client.GetFromJsonAsync<JsonElement>($"/api/v1/price-lists?customerId={customerId}");
        Assert.Equal(2, listed.GetArrayLength());
    }

    [Fact]
    public async Task Gift_card_is_redeemed_as_a_payment()
    {
        var (factory, client, _) = await BootAsync();
        using var _ = factory;

        var (variantId, _) = await CreateStockedProductAsync(client);
        var customerId = await CreateCustomerAsync(client, "Card");

        var issued = await client.PostAsJsonAsync("/api/v1/gift-cards", new
        {
            initialBalance = 10_000m,
            customerId = (Guid?)null,
            expiresAtUtc = (DateTime?)null,
            note = "Promo"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, issued.StatusCode);
        var card = await issued.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var code = card.GetProperty("code").GetString()!;
        Assert.StartsWith("GC-", code);
        Assert.Equal(10_000m, card.GetProperty("balance").GetDecimal());
        Assert.Equal("Active", card.GetProperty("status").GetString());

        var order = await CreateOrderAsync(client, variantId, customerId,
            extra: new { giftCardCode = code });
        var paidTotal = order.GetProperty("paidTotal").GetDecimal();
        var grandTotal = order.GetProperty("grandTotal").GetDecimal();
        Assert.True(paidTotal > 0);
        Assert.Equal(grandTotal, paidTotal);
        Assert.Equal("Paid", order.GetProperty("paymentStatus").GetString());
        Assert.Contains(order.GetProperty("payments").EnumerateArray(),
            p => p.GetProperty("method").GetString() == "giftcard"
                && p.GetProperty("reference").GetString() == code);

        var refreshed = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/gift-cards/{card.GetProperty("id").GetGuid()}");
        Assert.Equal(10_000m - grandTotal, refreshed.GetProperty("balance").GetDecimal());
        Assert.Contains(refreshed.GetProperty("transactions").EnumerateArray(),
            t => t.GetProperty("type").GetString() == "redeem"
                && t.GetProperty("orderId").GetGuid() == order.GetProperty("id").GetGuid());

        var unknown = await PostOrderAsync(client, variantId, customerId,
            extra: new { giftCardCode = "GC-NOPE-NOPE-NOPE" });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Gift_card_rejects_disabled_and_foreign_cards()
    {
        var (factory, client, _) = await BootAsync();
        using var _ = factory;

        var (variantId, _) = await CreateStockedProductAsync(client);
        var owner = await CreateCustomerAsync(client, "Owner");
        var stranger = await CreateCustomerAsync(client, "Stranger");

        var issued = await client.PostAsJsonAsync("/api/v1/gift-cards", new
        {
            initialBalance = 5_000m,
            customerId = owner,
            expiresAtUtc = (DateTime?)null,
            note = (string?)null
        }, ApiTestClient.Json);
        var card = await issued.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var cardId = card.GetProperty("id").GetGuid();

        var foreign = await PostOrderAsync(client, variantId, stranger,
            extra: new { giftCardCode = card.GetProperty("code").GetString() });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);

        var disabled = await client.PutAsJsonAsync($"/api/v1/gift-cards/{cardId}/status",
            new { status = "Disabled" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);

        var blocked = await PostOrderAsync(client, variantId, owner,
            extra: new { giftCardCode = card.GetProperty("code").GetString() });
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
    }

    [Fact]
    public async Task Loyalty_points_are_earned_on_confirmation_and_redeemed_at_checkout()
    {
        var (factory, client, _) = await BootAsync();
        using var _ = factory;

        var (variantId, _) = await CreateStockedProductAsync(client);
        var customerId = await CreateCustomerAsync(client, "Loyal");

        var defaults = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/automation");
        Assert.True(defaults.GetProperty("loyaltyEnabled").GetBoolean());
        Assert.Equal(1m, defaults.GetProperty("loyaltyEarnRate").GetDecimal());
        Assert.Equal(0.01m, defaults.GetProperty("loyaltyPointValue").GetDecimal());

        var first = await CreateOrderAsync(client, variantId, customerId);
        var firstId = first.GetProperty("id").GetGuid();
        var expected = (int)Math.Floor(first.GetProperty("grandTotal").GetDecimal());
        if (expected > 0)
        {
            var confirmed = await client.PostAsJsonAsync($"/api/v1/orders/{firstId}/status",
                new { status = "Confirmed", note = (string?)null }, ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        }

        var afterEarn = await client.GetFromJsonAsync<JsonElement>($"/api/v1/customers/{customerId}");
        var balance = afterEarn.GetProperty("loyaltyPoints").GetInt32();
        Assert.Equal(expected, balance);

        if (balance > 0)
        {
            await CreateOrderAsync(client, variantId, customerId,
                extra: new { loyaltyPointsToRedeem = balance });

            var afterSpend = await client.GetFromJsonAsync<JsonElement>($"/api/v1/customers/{customerId}");
            Assert.Equal(0, afterSpend.GetProperty("loyaltyPoints").GetInt32());

            var ledger = await client.GetFromJsonAsync<JsonElement>($"/api/v1/customers/{customerId}/loyalty");
            Assert.Contains(ledger.EnumerateArray(), t => t.GetProperty("points").GetInt32() == -balance);
            Assert.Contains(ledger.EnumerateArray(), t => t.GetProperty("points").GetInt32() == balance);
        }

        var tooMany = await PostOrderAsync(client, variantId, customerId,
            extra: new { loyaltyPointsToRedeem = 999_999 });
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
    }

    [Fact]
    public async Task Automation_settings_persist_and_validate()
    {
        var (factory, client, _) = await BootAsync();
        using var _ = factory;

        var defaults = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/automation");
        Assert.False(defaults.GetProperty("autoReorderEnabled").GetBoolean());
        Assert.True(defaults.GetProperty("emailNewOrders").GetBoolean());

        var supplierId = await EnsureSupplierAsync(client);

        var tooFast = await client.PutAsJsonAsync("/api/v1/settings/automation", new
        {
            autoReorderEnabled = true,
            autoReorderSupplierId = supplierId,
            autoReorderIntervalMinutes = 1,
            emailNewOrders = true,
            emailLowStock = true,
            emailUnpaidOrders = true,
            emailWebhookFailures = false,
            loyaltyEnabled = true,
            loyaltyEarnRate = 1m,
            loyaltyRedemptionEnabled = true,
            loyaltyPointValue = 0.01m
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, tooFast.StatusCode);

        var noSupplier = await client.PutAsJsonAsync("/api/v1/settings/automation", new
        {
            autoReorderEnabled = true,
            autoReorderSupplierId = (Guid?)null,
            autoReorderIntervalMinutes = 30,
            emailNewOrders = true,
            emailLowStock = true,
            emailUnpaidOrders = true,
            emailWebhookFailures = false,
            loyaltyEnabled = true,
            loyaltyEarnRate = 1m,
            loyaltyRedemptionEnabled = true,
            loyaltyPointValue = 0.01m
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.BadRequest, noSupplier.StatusCode);

        await EnableAutomationAsync(client, supplierId, body =>
        {
            body["autoReorderEnabled"] = false;
            body["emailWebhookFailures"] = true;
            body["loyaltyEarnRate"] = 2m;
        });

        var saved = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/automation");
        Assert.False(saved.GetProperty("autoReorderEnabled").GetBoolean());
        Assert.Equal(supplierId, saved.GetProperty("autoReorderSupplierId").GetGuid());
        Assert.True(saved.GetProperty("emailWebhookFailures").GetBoolean());
        Assert.Equal(2m, saved.GetProperty("loyaltyEarnRate").GetDecimal());
        Assert.True(saved.GetProperty("emailConfigured").GetBoolean());

        var test = await client.PostAsJsonAsync("/api/v1/settings/email/test", new { }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, test.StatusCode);
        var queued = await test.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.True(queued.GetProperty("configured").GetBoolean());
        Assert.True(queued.GetProperty("queued").GetBoolean());
        Assert.Equal(CommerceApiFactory.DemoEmail, queued.GetProperty("to").GetString());
    }

    [Fact]
    public async Task Scheduled_automation_builds_a_reorder_draft_once()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var (variantId, warehouseId) = await CreateStockedProductAsync(client);
        var supplierId = await EnsureSupplierAsync(client);

        var thresholds = await client.PutAsJsonAsync("/api/v1/inventory/reorder", new
        {
            warehouseId,
            variantId,
            reorderPoint = 60,
            reorderQuantity = 5
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, thresholds.StatusCode);

        await EnableAutomationAsync(client, supplierId);

        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/purchase-orders?pageSize=1");
        var beforeCount = before.GetProperty("totalCount").GetInt32();

        var scheduler = factory.Services.GetRequiredService<AutomationScheduler>();
        var handled = await scheduler.RunOnceAsync();
        Assert.True(handled >= 1);

        var afterFirst = await client.GetFromJsonAsync<JsonElement>("/api/v1/purchase-orders?pageSize=1");
        Assert.Equal(beforeCount + 1, afterFirst.GetProperty("totalCount").GetInt32());

        var settings = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/automation");
        Assert.NotNull(settings.GetProperty("lastAutoReorderAtUtc").GetString());
        Assert.Equal(supplierId, settings.GetProperty("autoReorderSupplierId").GetGuid());

        var feed = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications?take=50");
        Assert.Contains(feed.GetProperty("items").EnumerateArray(),
            n => n.GetProperty("title").GetString()!.StartsWith("Auto-reorder draft"));

        // The variant is now on an open draft, so the next run has nothing to add.
        await scheduler.RunOnceAsync();
        var afterSecond = await client.GetFromJsonAsync<JsonElement>("/api/v1/purchase-orders?pageSize=1");
        Assert.Equal(afterFirst.GetProperty("totalCount").GetInt32(),
            afterSecond.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Order_notification_is_queued_and_sent_as_email()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var supplierId = await EnsureSupplierAsync(client);
        await EnableAutomationAsync(client, supplierId);

        var variantId = await StockedVariantAsync(factory, login);
        var order = await CreateOrderAsync(client, variantId);
        var orderNumber = order.GetProperty("orderNumber").GetString()!;

        var queued = await EmailsAsync(factory, login);
        var message = queued.FirstOrDefault(m => m.Subject.Contains(orderNumber));
        Assert.NotNull(message);
        Assert.Equal("order", message!.Category);
        Assert.Equal(EmailStatus.Pending, message.Status);

        var dispatcher = factory.Services.GetRequiredService<EmailDispatcher>();
        var sent = await dispatcher.SendOnceAsync();
        Assert.True(sent >= 1);

        var after = await EmailsAsync(factory, login);
        var delivered = after.First(m => m.Id == message.Id);
        Assert.Equal(EmailStatus.Sent, delivered.Status);
        Assert.NotNull(delivered.SentAtUtc);
        Assert.Contains(factory.Emails.Sent, m => m.Id == message.Id);
        Assert.Contains(orderNumber, factory.Emails.Sent.First(m => m.Id == message.Id).Subject);
    }

    [Fact]
    public async Task Email_queue_retries_then_gives_up_and_skips_when_unconfigured()
    {
        using var factory = new CommerceApiFactory();
        var client = factory.CreateClient();
        var login = await client.LoginAsync();
        client.Authorized(login.AccessToken);

        factory.Emails.Fail = _ => true;
        var supplierId = await EnsureSupplierAsync(client);
        await EnableAutomationAsync(client, supplierId);

        var variantId = await StockedVariantAsync(factory, login);
        await CreateOrderAsync(client, variantId);

        var queued = await EmailsAsync(factory, login);
        var message = queued.First(m => m.Category == "order");

        var dispatcher = factory.Services.GetRequiredService<EmailDispatcher>();
        await dispatcher.SendOnceAsync();

        var after = await EmailsAsync(factory, login);
        var failed = after.First(m => m.Id == message.Id);
        Assert.Equal(EmailStatus.Pending, failed.Status);
        Assert.Equal(1, failed.Attempts);
        Assert.NotNull(failed.LastError);
        Assert.True(failed.NextAttemptAtUtc > DateTime.UtcNow);

        // Immediately retried messages are held back by the backoff.
        var sentDuringBackoff = await dispatcher.SendOnceAsync();
        Assert.Equal(0, sentDuringBackoff);

        // Without SMTP the queue is retired instead of growing forever.
        using var offline = new CommerceApiFactory { EmailEnabled = false };
        var offlineClient = offline.CreateClient();
        var offlineLogin = await offlineClient.LoginAsync();
        offlineClient.Authorized(offlineLogin.AccessToken);

        using (var scope = offline.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>()
                .Set(offlineLogin.TenantId, offlineLogin.WorkspaceId, offlineLogin.UserId, UserRole.Owner);
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            db.EmailMessages.Add(new EmailMessage
            {
                To = "someone@example.test",
                Subject = "Queued while offline",
                Body = "<p>hello</p>"
            });
            await db.SaveChangesAsync();
        }

        var skipped = await offline.Services.GetRequiredService<EmailDispatcher>().SendOnceAsync();
        Assert.Equal(1, skipped);
        using (var scope = offline.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>()
                .Set(offlineLogin.TenantId, offlineLogin.WorkspaceId, offlineLogin.UserId, UserRole.Owner);
            var db = scope.ServiceProvider.GetRequiredService<CommerceDbContext>();
            var row = await db.EmailMessages.AsNoTracking().FirstAsync(m => m.Subject == "Queued while offline");
            Assert.Equal(EmailStatus.Skipped, row.Status);
        }
    }

    [Fact]
    public async Task Purchasing_analytics_report_and_csv_export()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var variantId = await StockedVariantAsync(factory, login);

        // A supplier of its own keeps the analytics row exact.
        var supplierName = $"Analytics {Guid.NewGuid():N}"[..20];
        var supplierResponse = await client.PostAsJsonAsync("/api/v1/suppliers", new
        {
            name = supplierName,
            contactName = (string?)null,
            email = (string?)null,
            phone = (string?)null,
            address = (string?)null,
            notes = (string?)null,
            isActive = true
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, supplierResponse.StatusCode);
        var supplierPayload = await supplierResponse.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var supplierId = supplierPayload.GetProperty("id").GetGuid();

        var warehouses = await client.GetFromJsonAsync<JsonElement>("/api/v1/warehouses");
        var warehouseId = warehouses.EnumerateArray()
            .OrderByDescending(w => w.GetProperty("isDefault").GetBoolean())
            .First().GetProperty("id").GetGuid();

        var po = await client.PostAsJsonAsync("/api/v1/purchase-orders", new
        {
            supplierId,
            expectedDateUtc = DateTime.UtcNow.AddDays(7),
            taxTotal = 0m,
            notes = "Analytics run",
            items = new[] { new { variantId, quantityOrdered = 10, unitCost = 4m } }
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, po.StatusCode);
        var purchaseOrder = await po.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var poId = purchaseOrder.GetProperty("id").GetGuid();
        var lineId = purchaseOrder.GetProperty("items")[0].GetProperty("id").GetGuid();

        var ordered = await client.PostAsync($"/api/v1/purchase-orders/{poId}/order", null);
        Assert.Equal(HttpStatusCode.OK, ordered.StatusCode);

        var received = await client.PostAsJsonAsync($"/api/v1/purchase-orders/{poId}/receive", new
        {
            warehouseId,
            lines = new[] { new { purchaseOrderItemId = lineId, quantity = 10 } },
            notes = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, received.StatusCode);

        var paid = await client.PostAsJsonAsync("/api/v1/supplier-payments", new
        {
            supplierId,
            purchaseOrderId = poId,
            amount = 20m,
            method = "bank",
            reference = "ANALYTICS",
            paidAtUtc = (DateTime?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, paid.StatusCode);

        var from = DateTime.UtcNow.AddDays(-60).ToString("yyyy-MM-dd");
        var report = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/reports/purchasing?from={from}");
        var summary = report.GetProperty("summary");
        Assert.True(summary.GetProperty("purchaseOrders").GetInt32() >= 1);
        Assert.True(summary.GetProperty("orderedTotal").GetDecimal() >= 40m);
        Assert.True(summary.GetProperty("fillRatePct").GetDecimal() >= 0m);
        Assert.Equal(JsonValueKind.Number, summary.GetProperty("averageLeadTimeDays").ValueKind);

        var row = report.GetProperty("suppliers").EnumerateArray()
            .First(s => s.GetProperty("supplierId").GetGuid() == supplierId);
        Assert.Equal(40m, row.GetProperty("orderedTotal").GetDecimal());
        Assert.Equal(10, row.GetProperty("linesOrdered").GetInt32());
        Assert.Equal(10, row.GetProperty("linesReceived").GetInt32());
        Assert.Equal(40m, row.GetProperty("receivedValue").GetDecimal());
        Assert.Equal(20m, row.GetProperty("paidTotal").GetDecimal());
        Assert.Equal(20m, row.GetProperty("outstanding").GetDecimal());
        Assert.Equal(100m, row.GetProperty("fillRatePct").GetDecimal());

        Assert.Equal(4, report.GetProperty("ageing").GetArrayLength());

        var csv = await client.GetStringAsync($"/api/v1/reports/purchasing/export?from={from}");
        Assert.Contains("Supplier,PurchaseOrders,OrderedTotal", csv);
        Assert.Contains(supplierName, csv);

        var invalid = await client.GetAsync("/api/v1/reports/purchasing?from=2026-12-05&to=2026-12-01");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }
}
