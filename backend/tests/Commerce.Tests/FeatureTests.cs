using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Commerce.Domain;
using Commerce.Infrastructure.Abstractions;
using Commerce.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

/// <summary>Coverage for the six operational additions: notifications, customer
/// price lists, reorder drafts, media uploads, bulk actions/CSV exports and the
/// range-aware dashboard.</summary>
public sealed class FeatureTests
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

    private static async Task<JsonElement> CreateProductAsync(HttpClient client, string name, decimal price = 10m)
    {
        var sku = $"T{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var response = await client.PostAsJsonAsync("/api/v1/products", new
        {
            name,
            sku,
            shortDescription = (string?)null,
            description = (string?)null,
            categoryId = (Guid?)null,
            brandId = (Guid?)null,
            status = "Active",
            costPrice = 4m,
            basePrice = price,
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
                    costPrice = 4m, price, isActive = true, isDefault = true
                }
            },
            images = Array.Empty<string>()
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))!;
    }

    private static async Task<JsonElement> CreateCustomerAsync(HttpClient client, string firstName,
        string? tags = null)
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
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))!;
    }

    private static async Task<JsonElement> CreateOrderAsync(HttpClient client, Guid variantId,
        Guid? customerId = null, string customerName = "Feature Buyer")
    {
        var response = await client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId,
            customerName,
            customerEmail = (string?)null,
            customerPhone = (string?)null,
            items = new[] { new { variantId, quantity = 1 } },
            couponCode = (string?)null,
            shippingTotal = 0m,
            notes = (string?)null,
            shippingAddressJson = (string?)null,
            source = "standalone",
            externalOrderId = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json))!;
    }

    private static async Task<Guid> EnsureSupplierAsync(HttpClient client)
    {
        var suppliers = await client.GetFromJsonAsync<JsonElement>("/api/v1/suppliers");
        var existing = suppliers.EnumerateArray().FirstOrDefault();
        if (existing.ValueKind == JsonValueKind.Object)
            return existing.GetProperty("id").GetGuid();

        var created = await client.PostAsJsonAsync("/api/v1/suppliers", new
        {
            name = "Feature Supplier",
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

    [Fact]
    public async Task Notifications_are_generated_deduped_and_marked_read()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        var order = await CreateOrderAsync(client, variantId, customerName: "Notify Buyer");
        var orderNumber = order.GetProperty("orderNumber").GetString();

        var feed = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications?take=50");
        var items = feed.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, n => n.GetProperty("title").GetString()!.Contains(orderNumber!));
        Assert.True(feed.GetProperty("unreadCount").GetInt32() >= 1);

        var firstRefresh = await client.PostAsync("/api/v1/notifications/refresh", null);
        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);
        var secondRefresh = await client.PostAsync("/api/v1/notifications/refresh", null);
        var second = await secondRefresh.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal(0, second.GetProperty("created").GetInt32());

        var before = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count");
        var unreadBefore = before.GetProperty("count").GetInt32();
        Assert.True(unreadBefore >= 1);

        var targetId = items.First(n => !n.GetProperty("isRead").GetBoolean()).GetProperty("id").GetGuid();
        var read = await client.PostAsync($"/api/v1/notifications/{targetId}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count");
        Assert.Equal(unreadBefore - 1, after.GetProperty("count").GetInt32());

        var all = await client.PostAsync("/api/v1/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.OK, all.StatusCode);
        var cleared = await client.GetFromJsonAsync<JsonElement>("/api/v1/notifications/unread-count");
        Assert.Equal(0, cleared.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Customer_and_tag_price_lists_override_the_list_price()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        var customer = await CreateCustomerAsync(client, "PriceList", tags: "vip");
        var customerId = customer.GetProperty("id").GetGuid();

        var exact = await client.PostAsJsonAsync("/api/v1/price-lists", new
        {
            customerId,
            tag = (string?)null,
            variantId,
            price = 3m,
            isActive = true,
            note = "Negotiated"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        var exactEntry = await exact.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal(customerId, exactEntry.GetProperty("customerId").GetGuid());
        Assert.Equal(3m, exactEntry.GetProperty("price").GetDecimal());

        var quote = await client.PostAsJsonAsync("/api/v1/pricing/quote",
            new { variantId, quantity = 1, customerId }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        var quoteBody = await quote.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var quoteNode = quoteBody.GetProperty("quote");
        Assert.Equal(3m, quoteNode.GetProperty("listPrice").GetDecimal());
        Assert.True(quoteNode.GetProperty("unitPrice").GetDecimal() <= 3m);
        Assert.Equal("Customer price", quoteNode.GetProperty("priceListName").GetString());

        var order = await CreateOrderAsync(client, variantId, customerId);
        var orderLine = order.GetProperty("items")[0];
        Assert.Equal(3m, orderLine.GetProperty("unitPrice").GetDecimal());
        Assert.Equal(quoteNode.GetProperty("offerDiscount").GetDecimal(),
            orderLine.GetProperty("discountAmount").GetDecimal());

        var tagCustomer = await CreateCustomerAsync(client, "TagBuyer", tags: "vip");
        var tagEntry = await client.PostAsJsonAsync("/api/v1/price-lists", new
        {
            customerId = (Guid?)null,
            tag = "vip",
            variantId,
            price = 2m,
            isActive = true,
            note = (string?)null
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, tagEntry.StatusCode);

        var tagQuote = await client.PostAsJsonAsync("/api/v1/pricing/quote",
            new { variantId, quantity = 1, customerId = tagCustomer.GetProperty("id").GetGuid() },
            ApiTestClient.Json);
        var tagBody = await tagQuote.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var tagNode = tagBody.GetProperty("quote");
        Assert.Equal(2m, tagNode.GetProperty("listPrice").GetDecimal());
        Assert.True(tagNode.GetProperty("unitPrice").GetDecimal() <= 2m);
        Assert.Equal("Tag: vip", tagNode.GetProperty("priceListName").GetString());

        var listed = await client.GetFromJsonAsync<JsonElement>($"/api/v1/price-lists?customerId={customerId}");
        Assert.Contains(listed.EnumerateArray(), e => e.GetProperty("id").GetGuid() == exactEntry.GetProperty("id").GetGuid());

        var deleted = await client.DeleteAsync($"/api/v1/price-lists/{exactEntry.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Reorder_draft_builds_one_purchase_order_from_low_stock()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;

        var stock = await client.GetFromJsonAsync<JsonElement>("/api/v1/inventory/stock?pageSize=1");
        var row = stock.GetProperty("items")[0];
        var warehouseId = row.GetProperty("warehouseId").GetGuid();
        var variantId = row.GetProperty("variantId").GetGuid();
        var onHand = row.GetProperty("onHand").GetInt32();

        var saved = await client.PutAsJsonAsync("/api/v1/inventory/reorder", new
        {
            warehouseId, variantId, reorderPoint = onHand + 5, reorderQuantity = 3
        });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var supplierId = await EnsureSupplierAsync(client);
        var draft = await client.PostAsJsonAsync("/api/v1/purchase-orders/reorder-draft",
            new { supplierId, warehouseId = (Guid?)null }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var result = await draft.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var lineCount = result.GetProperty("lineCount").GetInt32();
        Assert.True(lineCount >= 1);
        var po = result.GetProperty("purchaseOrder");
        Assert.Equal("Draft", po.GetProperty("status").GetString());
        Assert.Equal(lineCount, po.GetProperty("items").GetArrayLength());
        Assert.Contains(po.GetProperty("items").EnumerateArray(),
            i => i.GetProperty("variantId").GetGuid() == variantId);

        var again = await client.PostAsJsonAsync("/api/v1/purchase-orders/reorder-draft",
            new { supplierId, warehouseId = (Guid?)null }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Media_upload_is_served_listed_and_deletable()
    {
        var (factory, client, _) = await BootAsync();
        using var __ = factory;

        using var form = new MultipartFormDataContent();
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "file", "pixel.png");
        form.Add(new StringContent("Test pixel"), "altText");

        var upload = await client.PostAsync("/api/v1/media", form);
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        var asset = await upload.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        var url = asset.GetProperty("url").GetString()!;
        Assert.StartsWith("/media/", url);
        Assert.Equal("Test pixel", asset.GetProperty("altText").GetString());

        using var anonymous = factory.CreateClient();
        var served = await anonymous.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType?.MediaType);

        var listed = await client.GetFromJsonAsync<JsonElement>("/api/v1/media");
        Assert.Contains(listed.EnumerateArray(),
            m => m.GetProperty("id").GetGuid() == asset.GetProperty("id").GetGuid());

        var deleted = await client.DeleteAsync($"/api/v1/media/{asset.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/v1/media");
        Assert.DoesNotContain(after.EnumerateArray(),
            m => m.GetProperty("id").GetGuid() == asset.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Bulk_product_and_customer_actions_change_many_records()
    {
        var (factory, client, _) = await BootAsync();
        using var __ = factory;

        var first = await CreateProductAsync(client, "Bulk Alpha");
        var second = await CreateProductAsync(client, "Bulk Beta");
        var productIds = new[]
        {
            first.GetProperty("id").GetGuid(),
            second.GetProperty("id").GetGuid()
        };

        var archived = await client.PostAsJsonAsync("/api/v1/products/bulk",
            new { ids = productIds, action = "archive" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var archiveResult = await archived.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal(2, archiveResult.GetProperty("affected").GetInt32());
        var archivedProduct = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{productIds[0]}");
        Assert.Equal("Archived", archivedProduct.GetProperty("status").GetString());

        var activated = await client.PostAsJsonAsync("/api/v1/products/bulk",
            new { ids = productIds, action = "activate" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        var activatedProduct = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/{productIds[0]}");
        Assert.Equal("Active", activatedProduct.GetProperty("status").GetString());

        var customersBefore = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers?pageSize=1");
        var totalBefore = customersBefore.GetProperty("totalCount").GetInt32();
        var firstCustomer = await CreateCustomerAsync(client, "BulkOne");
        var secondCustomer = await CreateCustomerAsync(client, "BulkTwo");

        var export = await client.GetAsync("/api/v1/customers/export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var csv = await export.Content.ReadAsStringAsync();
        Assert.Contains("Name,Email", csv);
        Assert.Contains("BulkOne", csv);

        var deleted = await client.PostAsJsonAsync("/api/v1/customers/bulk", new
        {
            ids = new[]
            {
                firstCustomer.GetProperty("id").GetGuid(),
                secondCustomer.GetProperty("id").GetGuid()
            },
            action = "delete"
        }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var deleteResult = await deleted.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal(2, deleteResult.GetProperty("affected").GetInt32());

        var customersAfter = await client.GetFromJsonAsync<JsonElement>("/api/v1/customers?pageSize=1");
        Assert.Equal(totalBefore, customersAfter.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Bulk_order_confirm_and_csv_exports_include_the_records()
    {
        var (factory, client, login) = await BootAsync();
        using var _ = factory;
        var variantId = await StockedVariantAsync(factory, login);

        var order = await CreateOrderAsync(client, variantId, customerName: "Bulk Order Buyer");
        var orderId = order.GetProperty("id").GetGuid();
        var orderNumber = order.GetProperty("orderNumber").GetString()!;

        var confirmed = await client.PostAsJsonAsync("/api/v1/orders/bulk",
            new { ids = new[] { orderId }, action = "confirm" }, ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var result = await confirmed.Content.ReadFromJsonAsync<JsonElement>(ApiTestClient.Json);
        Assert.Equal(1, result.GetProperty("affected").GetInt32());

        var refreshed = await client.GetFromJsonAsync<JsonElement>($"/api/v1/orders/{orderId}");
        Assert.Equal("Confirmed", refreshed.GetProperty("status").GetString());

        var ordersCsv = await client.GetStringAsync($"/api/v1/orders/export?search={orderNumber}");
        Assert.Contains("OrderNumber,Customer", ordersCsv);
        Assert.Contains(orderNumber, ordersCsv);

        var productsCsv = await client.GetStringAsync("/api/v1/products/export");
        Assert.Contains("SKU,Name", productsCsv);

        var paymentsCsv = await client.GetStringAsync("/api/v1/payments/export");
        Assert.Contains("Reference,Order", paymentsCsv);
    }

    [Fact]
    public async Task Dashboard_accepts_a_date_range_and_returns_category_sales()
    {
        var (factory, client, _) = await BootAsync();
        using var __ = factory;

        var dashboard = await client.GetFromJsonAsync<JsonElement>("/api/v1/dashboard");
        Assert.True(dashboard.TryGetProperty("rangeFrom", out _));
        Assert.True(dashboard.TryGetProperty("rangeTo", out _));
        Assert.True(dashboard.TryGetProperty("salesByCategory", out var categories));
        Assert.Equal(JsonValueKind.Array, categories.ValueKind);

        var ranged = await client.GetFromJsonAsync<JsonElement>(
            "/api/v1/dashboard?from=2026-11-01&to=2026-11-28");
        Assert.True(ranged.GetProperty("ordersInRange").GetInt32() >= 0);
        Assert.True(ranged.GetProperty("revenueInRange").GetDecimal() >= 0);
        Assert.StartsWith("2026-11-01", ranged.GetProperty("rangeFrom").GetString());

        var invalid = await client.GetAsync("/api/v1/dashboard?from=2026-11-28&to=2026-11-01");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var tooWide = await client.GetAsync("/api/v1/dashboard?from=2024-01-01&to=2026-11-28");
        Assert.Equal(HttpStatusCode.BadRequest, tooWide.StatusCode);
    }
}
