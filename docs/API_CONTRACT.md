# API Contract

- **Base URL (local):** `http://localhost:5250`
- **Version:** `v1` in the path (`/api/v1/...`)
- **Format:** JSON, camelCase properties, UTF-8
- **Enums:** serialized as strings (for example `"Confirmed"`, `"products.read"`)
- **Dates:** ISO 8601 UTC (`2026-11-14T09:30:00Z`)
- **Money:** decimal numbers as JSON numbers, two fractional digits
- **OpenAPI:** `GET /openapi/v1.json`; interactive UI at `GET /docs`

The dashboard API (`/api/v1/*`) and the host-platform API
(`/api/v1/integrations/*`) share the same process and business services. The
host API is the stable external contract; dashboard endpoints are versioned with
the same `v1` prefix but may gain fields.

## Authentication

### People (dashboard)

```http
Authorization: Bearer <access token>
```

- Access tokens: JWT HS256, 30 minutes (configurable).
- Refresh tokens: opaque, hashed at rest, 14 days, rotated on use.
- Every request re-validates membership server-side.

### Host platform (machine)

```http
X-Api-Key: cmk_<prefix>_<secret>
```

- Keys are shown once at creation/provisioning, stored only as SHA-256 hashes.
- Keys carry read-only scopes: `products.read`, `customers.read`,
  `orders.read`, `offers.read`.
- A key is rejected when revoked, when its workspace is inactive, or when
  `GetAssist:RequireActiveConnection` is true and the workspace connection is
  not `Active`.
- Key requests never receive cookies and never fall back to a user session.

### Provisioning

HMAC-SHA256 over `{timestamp}.{rawBody}`:

```http
X-GetAssist-Timestamp: 1763112345
X-GetAssist-Signature: <lowercase hex or sha256=hex>
```

Timestamp must be within five minutes of server time.

## Response envelopes

### Success

Most endpoints return the resource or a page object directly:

```json
{
  "items": [],
  "page": 1,
  "pageSize": 20,
  "totalCount": 0,
  "totalPages": 0
}
```

### Error

```json
{
  "error": {
    "code": "INVALID_STATE",
    "message": "Only pending orders can be confirmed."
  },
  "correlationId": "9f6f2f2d8a4c4d1e9f0b0a1b2c3d4e5f"
}
```

| HTTP | Code | Meaning |
| --- | --- | --- |
| 400 | `VALIDATION_ERROR` | Invalid input or business rule |
| 400 | `INVALID_REQUEST` | Malformed HTTP request |
| 401 | `UNAUTHORIZED` | Missing/invalid token or key |
| 403 | `FORBIDDEN` | Role, membership or scope denied |
| 403 | `INTEGRATION_DISABLED` | Host connection is not active |
| 404 | `NOT_FOUND` | Resource does not exist in this workspace |
| 409 | `CONFLICT` | Duplicate or uniqueness conflict |
| 409 | `INSUFFICIENT_STOCK` | Not enough available stock |
| 409 | `INVALID_STATE` | Illegal workflow transition |
| 429 | — | Rate limit exceeded |
| 500 | `INTERNAL_ERROR` | Unexpected failure |
| 501 | `SSO_NOT_CONFIGURED` | SSO exchange is not implemented |
| 503 | `INTEGRATION_NOT_CONFIGURED` | Provisioning secret is absent |

`X-Correlation-ID` is accepted and echoed; otherwise the server generates one.
Logs and error responses use the same value.

## Rate limits

| Policy | Applies to | Limit |
| --- | --- | --- |
| `auth` | `/auth/register`, `/login`, `/refresh` | 20/min per IP |
| `integration` | `/integrations/*` | 180/min per key prefix/IP |
| `provisioning` | `/integrations/provision` | 30/min per IP |

## Authorization roles

| Policy | Roles |
| --- | --- |
| `Member` | Owner, Admin, Manager, Staff, Viewer |
| `Staff` | Owner, Admin, Manager, Staff |
| `Manager` | Owner, Admin, Manager |
| `Admin` | Owner, Admin |
| `scope:<name>` | API key with that scope |

## Endpoints

### Health and docs

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/health/live` | anonymous |
| GET | `/health/ready` | anonymous |
| GET | `/openapi/v1.json` | anonymous |
| GET | `/docs` | anonymous |

### Authentication

| Method | Path | Auth |
| --- | --- | --- |
| POST | `/api/v1/auth/register` | anonymous, rate-limited |
| POST | `/api/v1/auth/login` | anonymous, rate-limited |
| POST | `/api/v1/auth/refresh` | anonymous, rate-limited |
| POST | `/api/v1/auth/logout` | anonymous |
| GET | `/api/v1/auth/me` | Member |
| GET | `/api/v1/auth/workspaces` | Member |
| POST | `/api/v1/auth/switch-workspace` | Member |
| POST | `/api/v1/auth/change-password` | Member, rate-limited |
| GET | `/api/v1/auth/sso/status` | anonymous |

`POST /api/v1/auth/register`

```json
{
  "companyName": "Northwind Commerce",
  "fullName": "Alex Morgan",
  "email": "admin@commerce.local",
  "password": "admin@123#",
  "workspaceName": "Main Store",
  "currency": "USD",
  "seedDemoData": true
}
```

`POST /api/v1/auth/login`

```json
{ "email": "admin@commerce.local", "password": "admin@123#" }
```

`email` accepts a bare username too: `"admin"` is resolved to
`admin@{Auth:UsernameDomain}` (`commerce.local` by default) before lookup.

Auth response:

```json
{
  "accessToken": "eyJ...",
  "accessTokenExpiresAtUtc": "2026-11-14T10:00:00Z",
  "refreshToken": "opaque-token",
  "refreshTokenExpiresAtUtc": "2026-11-28T09:30:00Z",
  "user": {
    "userId": "…",
    "tenantId": "…",
    "workspaceId": "…",
    "email": "admin@commerce.local",
    "fullName": "Alex Morgan",
    "companyName": "Northwind Commerce",
    "workspaceName": "Main Store",
    "role": "Owner",
    "currencyCode": "USD",
    "timeZone": "UTC",
    "permissions": ["dashboard.read", "products.read", "…"]
  }
}
```

`POST /api/v1/auth/switch-workspace`

```json
{ "workspaceId": "…" }
```

Returns the same auth response scoped to the new workspace.

`POST /api/v1/auth/change-password`

```json
{ "currentPassword": "admin@123#", "newPassword": "NewPassword123!" }
```

Returns `204`. A wrong current password returns `401`; a new password shorter
than 8 characters returns `400`. Changing the password revokes every refresh
token for the account, so other sessions end when their access token expires.

### Catalog

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/products` | Member |
| GET | `/api/v1/products/{id}` | Member |
| GET | `/api/v1/products/{id}/price-history` | Member |
| POST | `/api/v1/products` | Manager |
| PUT | `/api/v1/products/{id}` | Manager |
| DELETE | `/api/v1/products/{id}` | Manager |
| GET | `/api/v1/products/export` | Member |
| POST | `/api/v1/products/import` | Manager |
| POST | `/api/v1/products/bulk` | Manager |
| GET | `/api/v1/media` | Member |
| POST | `/api/v1/media` | Manager |
| DELETE | `/api/v1/media/{id}` | Manager |
| GET/POST | `/api/v1/categories` | Member / Manager |
| PUT/DELETE | `/api/v1/categories/{id}` | Manager |
| GET/POST | `/api/v1/brands` | Member / Manager |
| PUT/DELETE | `/api/v1/brands/{id}` | Manager |

Product list filters: `search`, `categoryId`, `brandId`, `status`, `lowStock`,
`sort`, `page`, `pageSize`.

`POST /api/v1/products` body (abridged):

```json
{
  "name": "Aurora Desk Lamp",
  "sku": "LAMP-AUR-01",
  "shortDescription": "Warm dimmable desk lamp",
  "categoryId": "…",
  "brandId": "…",
  "status": "Active",
  "costPrice": 24.5,
  "basePrice": 59.0,
  "compareAtPrice": 69.0,
  "taxRate": 10,
  "isFeatured": true,
  "tags": "lighting,desk",
  "variants": [
    {
      "name": "Default",
      "sku": "LAMP-AUR-01-STD",
      "costPrice": 24.5,
      "price": 59.0,
      "isActive": true,
      "isDefault": true
    }
  ],
  "images": ["https://example.com/lamp.jpg"]
}
```

CSV import accepts `text/csv`, `text/plain`, or a multipart form body.

Bulk products:

```json
{ "ids": ["…", "…"], "action": "archive" }
```

`action` is `activate`, `archive` or `delete`; the response is
`{ "affected": 2, "errors": [] }`.

Media upload is a `multipart/form-data` POST with a `file` field (png, jpg,
jpeg, webp, gif, avif) and an optional `altText` field. It returns `201` with:

```json
{
  "id": "…",
  "fileName": "lamp-front.png",
  "url": "/media/9f2c1a4b7d0e4f6a8b1c2d3e4f5a6b7c.png",
  "contentType": "image/png",
  "sizeBytes": 183422,
  "altText": "Aurora Desk Lamp",
  "createdAtUtc": "2026-11-28T09:20:00Z"
}
```

Files are served unauthenticated from `{url}` under the API host, are limited
to `Media:MaxBytes` (8 MB by default), and are removed by
`DELETE /api/v1/media/{id}`.

`GET /api/v1/products/{id}/price-history` returns up to 200 variant price
changes, newest first, recorded automatically when `PUT /api/v1/products/{id}`
changes a variant price:

```json
[
  {
    "variantId": "…",
    "variantName": "Default",
    "sku": "LAMP-AUR-01-STD",
    "oldPrice": 59.0,
    "newPrice": 64.0,
    "reason": "Product update",
    "changedBy": null,
    "changedAtUtc": "2026-11-28T09:15:00Z"
  }
]
```

### Inventory

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/warehouses` | Member |
| POST | `/api/v1/warehouses` | Manager |
| PUT/DELETE | `/api/v1/warehouses/{id}` | Manager |
| GET | `/api/v1/inventory/stock` | Member |
| GET | `/api/v1/inventory/low-stock` | Member |
| GET | `/api/v1/inventory/movements` | Member |
| POST | `/api/v1/inventory/adjust` | Staff |
| POST | `/api/v1/inventory/transfer` | Manager |
| PUT | `/api/v1/inventory/reorder` | Manager |

Stock filters: `search`, `warehouseId`, `lowStock`, `page`, `pageSize`.
Movement filters: `variantId`, `warehouseId`, `type`, `page`, `pageSize`.

Adjust:

```json
{ "warehouseId": "…", "variantId": "…", "quantityDelta": -2, "note": "Damaged" }
```

Transfer:

```json
{
  "fromWarehouseId": "…",
  "toWarehouseId": "…",
  "variantId": "…",
  "quantity": 5,
  "note": "Rebalance"
}
```

Reorder thresholds (creates the stock record with zero quantities if the
variant has never been stocked in that warehouse):

```json
{ "warehouseId": "…", "variantId": "…", "reorderPoint": 5, "reorderQuantity": 20 }
```

### Customers

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/customers` | Member |
| GET | `/api/v1/customers/duplicates` | Member |
| GET | `/api/v1/customers/export` | Member |
| POST | `/api/v1/customers/bulk` | Manager |
| GET | `/api/v1/customers/{id}` | Member |
| GET | `/api/v1/customers/{id}/loyalty` | Member |
| POST | `/api/v1/customers` | Staff |
| PUT | `/api/v1/customers/{id}` | Staff |
| DELETE | `/api/v1/customers/{id}` | Manager |
| POST | `/api/v1/customers/{id}/addresses` | Staff |
| DELETE | `/api/v1/customers/{id}/addresses/{addressId}` | Staff |
| POST | `/api/v1/customers/{id}/link-external` | Manager |
| DELETE | `/api/v1/customers/{id}/link-external` | Manager |

List and export filters: `search`, `tag`, `isBusiness`, `page`, `pageSize`
(`page`/`pageSize` are ignored by the export).

Bulk body: `{ "ids": ["…"], "action": "delete" }` → `{ "affected": 1, "errors": [] }`.

`GET /api/v1/customers/{id}` includes `loyaltyPoints`; the loyalty endpoint
returns the append-only point ledger, newest first:

```json
[
  {
    "id": "…",
    "points": 104,
    "balanceAfter": 104,
    "reason": "ORD-1013",
    "orderId": "…",
    "createdAtUtc": "2026-12-04T09:57:05Z"
  }
]
```

### Gift cards

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/gift-cards` | Member |
| GET | `/api/v1/gift-cards/{id}` | Member |
| POST | `/api/v1/gift-cards` | Manager |
| PUT | `/api/v1/gift-cards/{id}/status` | Manager |

List filters: `search` (code or note), `status` (`Active`/`Disabled`/
`Exhausted`), `customerId`, `page`, `pageSize`.

Issue:

```json
{ "initialBalance": 100.0, "customerId": null, "expiresAtUtc": null, "note": "Promotion" }
```

The response carries the generated `GC-…` code. `GET …/{id}` includes the
movement ledger (`type` is `issue`, `redeem` or `adjust`; `amount` is signed
and `balanceAfter` is the running balance). Status body:
`{ "status": "Disabled" }` — `Exhausted` is derived from the balance and
cannot be set.

Cards are redeemed through `giftCardCode` on order creation (see Orders
above); redemption records a `method: "giftcard"` payment against the order.

### Orders

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/orders` | Member |
| GET | `/api/v1/orders/export` | Member |
| POST | `/api/v1/orders/bulk` | Staff |
| GET | `/api/v1/orders/{id}` | Member |
| POST | `/api/v1/orders` | Staff |
| POST | `/api/v1/orders/{id}/status` | Staff |
| GET | `/api/v1/orders/{id}/invoice` | Member |
| POST | `/api/v1/orders/{id}/returns` | Staff |
| POST | `/api/v1/orders/{id}/returns/{returnId}/process` | Manager |

List and export filters: `search`, `status`, `paymentStatus`, `customerId`,
`from`, `to`, `page`, `pageSize` (`page`/`pageSize` are ignored by the export).

Bulk body: `{ "ids": ["…"], "action": "confirm" }` where `action` is `confirm`
or `cancel` → `{ "affected": 1, "errors": ["Order is already shipped."] }`.
Ids that cannot transition are reported in `errors` while the rest are applied.

Create:

```json
{
  "customerId": "…",
  "customerName": null,
  "customerEmail": null,
  "customerPhone": null,
  "items": [{ "variantId": "…", "quantity": 2 }],
  "couponCode": "WELCOME10",
  "shippingTotal": 5.0,
  "notes": "Leave at reception",
  "source": "standalone",
  "externalOrderId": null,
  "giftCardCode": "GC-4F2A-9K1Z-7QWB",
  "loyaltyPointsToRedeem": 250
}
```

`giftCardCode` (optional) is validated server-side and applied as a `giftcard`
payment for `min(balance, outstanding)`; an invalid, disabled, expired or
customer-locked card rejects the whole request with `400`/`409`.
`loyaltyPointsToRedeem` (optional) requires `customerId`, is capped by the
customer's balance, and adds `points × LoyaltyPointValue` to `discountTotal`.
Both fields default to "not used" when omitted.

Status change:

```json
{ "status": "Confirmed", "note": "Paid and verified" }
```

Return:

```json
{ "reason": "Damaged in transit", "refundAmount": 59.0, "itemsJson": null }
```

Process return:

```json
{ "approve": true }
```

### Pricing

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/pricing/offers` | Member |
| POST | `/api/v1/pricing/offers` | Manager |
| PUT/DELETE | `/api/v1/pricing/offers/{id}` | Manager |
| POST | `/api/v1/pricing/coupons` | Manager |
| PUT/DELETE | `/api/v1/pricing/coupons/{id}` | Manager |
| POST | `/api/v1/pricing/quote` | Member |
| GET | `/api/v1/price-lists` | Member |
| POST | `/api/v1/price-lists` | Manager |
| PUT/DELETE | `/api/v1/price-lists/{id}` | Manager |

Quote (`customerId` optional):

```json
{ "variantId": "…", "quantity": 3, "couponCode": "WELCOME10", "customerId": "…" }
```

The `quote` object also carries `priceListName` (`"Customer price"`,
`"Customer price · 10+"`, `"Tag: vip"`, or `null`) when a price list supplies
the base price, together with `priceListMinQuantity` (the quantity break that
matched, `1` when none applies).

Price list filters: `customerId` (leave empty to list tag-based entries too).

Create/update price list entry:

```json
{
  "customerId": "…",
  "tag": null,
  "variantId": "…",
  "price": 48.0,
  "isActive": true,
  "note": "Wholesale",
  "minQuantity": 10
}
```

Exactly one of `customerId` or `tag` must be set, `minQuantity` defaults to 1
and must be ≥ 1, and only one entry may exist per target + variant + quantity
break (`409` on a duplicate).

### Purchasing

| Method | Path | Auth |
| --- | --- | --- |
| GET/POST | `/api/v1/suppliers` | Member / Manager |
| PUT/DELETE | `/api/v1/suppliers/{id}` | Manager |
| GET | `/api/v1/purchase-orders` | Member |
| GET | `/api/v1/purchase-orders/{id}` | Member |
| POST | `/api/v1/purchase-orders` | Manager |
| POST | `/api/v1/purchase-orders/reorder-draft` | Manager |
| POST | `/api/v1/purchase-orders/{id}/order` | Manager |
| POST | `/api/v1/purchase-orders/{id}/receive` | Manager |
| POST | `/api/v1/purchase-orders/{id}/cancel` | Manager |
| GET/POST | `/api/v1/supplier-payments` | Member / Manager |

PO list filters: `status`, `search`, `page`, `pageSize`.

Reorder draft body:

```json
{ "supplierId": "…", "warehouseId": null }
```

`warehouseId` may be `null` to consider every warehouse. The response is
`201 Created` with `{ "purchaseOrder": { … }, "lineCount": 3, "skipped": 1 }`
for the generated `Draft` purchase order. Variants that already appear on an
open (`Draft`/`Ordered`/`PartiallyReceived`) purchase order are skipped and
counted in `skipped`; if nothing remains the call returns `409`. A request with
no low-stock variants, or without an active supplier, returns `404`/`400`
accordingly.

Receive:

```json
{
  "warehouseId": "…",
  "lines": [{ "purchaseOrderItemId": "…", "quantity": 10 }],
  "notes": "Partial delivery"
}
```

### Finance

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/payments` | Member |
| GET | `/api/v1/payments/export` | Member |
| POST | `/api/v1/payments` | Staff |
| GET | `/api/v1/refunds` | Member |
| POST | `/api/v1/refunds` | Manager |
| GET | `/api/v1/expenses` | Member |
| POST | `/api/v1/expenses` | Manager |
| DELETE | `/api/v1/expenses/{id}` | Manager |
| GET | `/api/v1/finance/summary` | Member |

Payment list and export filters: `search`, `method`, `from`, `to`.

Payment:

```json
{
  "orderId": "…",
  "amount": 118.0,
  "method": "card",
  "reference": "TXN-1123",
  "notes": null,
  "paidAtUtc": "2026-11-14T09:00:00Z"
}
```

### Reports and dashboard

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/dashboard` | Member |
| GET | `/api/v1/reports/sales` | Member |
| GET | `/api/v1/reports/products` | Member |
| GET | `/api/v1/reports/stock` | Member |
| GET | `/api/v1/reports/customers` | Member |
| GET | `/api/v1/reports/purchasing` | Member |
| GET | `/api/v1/reports/purchasing/export` | Member |
| GET | `/api/v1/reports/export` | Member |
| GET | `/api/v1/payments/export` | Member |
| GET | `/api/v1/orders/export` | Member |
| GET | `/api/v1/customers/export` | Member |
| GET | `/api/v1/products/export` | Member |

Query parameters: `from`, `to`, `take` (products), `lowStock` (stock), and
`type=sales|products|stock|customers` (export). The dashboard accepts `from`
and `to` (ISO dates, at most 400 days apart) and returns the resolved range,
the previous period of equal length and per-period totals:

```json
{
  "rangeFrom": "2026-11-01T00:00:00Z",
  "rangeTo": "2026-12-01T00:00:00Z",
  "previousFrom": "2026-10-02T00:00:00Z",
  "previousTo": "2026-11-01T00:00:00Z",
  "revenueInRange": 12480.0,
  "revenuePreviousRange": 11030.0,
  "ordersInRange": 64,
  "ordersPreviousRange": 58,
  "averageOrderValueInRange": 195.0,
  "averageOrderValuePreviousRange": 190.17,
  "salesByCategory": [
    { "category": "Lighting", "revenue": 4200.0, "units": 88, "share": 0.336 }
  ]
}
```

An inverted or oversized range returns `400 VALIDATION_ERROR`.

`GET /api/v1/reports/purchasing?from=&to=` (same 400-day cap) returns supplier
performance and payables ageing for the range:

```json
{
  "from": "2026-11-04T00:00:00Z",
  "to": "2026-12-04T00:00:00Z",
  "summary": {
    "purchaseOrders": 6,
    "orderedTotal": 4820.0,
    "receivedValue": 3100.0,
    "paidTotal": 2600.0,
    "outstanding": 2220.0,
    "fillRatePct": 78.5,
    "averageLeadTimeDays": 12.4,
    "lateDeliveries": 1
  },
  "suppliers": [
    {
      "supplierId": "…",
      "supplierName": "Guangzhou Textiles",
      "purchaseOrders": 3,
      "orderedTotal": 2400.0,
      "receivedValue": 2400.0,
      "paidTotal": 1800.0,
      "outstanding": 600.0,
      "linesOrdered": 240,
      "linesReceived": 240,
      "fillRatePct": 100,
      "averageLeadTimeDays": 11.2,
      "lateDeliveries": 0
    }
  ],
  "ageing": [
    { "bucket": "Current", "count": 2, "amount": 900.0 },
    { "bucket": "31-60", "count": 1, "amount": 400.0 },
    { "bucket": "61-90", "count": 0, "amount": 0 },
    { "bucket": "90+", "count": 1, "amount": 920.0 }
  ]
}
```

`GET /api/v1/reports/purchasing/export` returns the `suppliers` rows as CSV.

### Notifications

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/notifications` | Member |
| GET | `/api/v1/notifications/unread-count` | Member |
| POST | `/api/v1/notifications/refresh` | Member |
| POST | `/api/v1/notifications/{id}/read` | Member |
| POST | `/api/v1/notifications/read-all` | Member |

List filters: `unreadOnly`, `take` (clamped to 100).

```json
{
  "unreadCount": 2,
  "items": [
    {
      "id": "…",
      "kind": "warning",
      "category": "low-stock",
      "title": "3 variant(s) at or below the reorder point",
      "body": "Create a draft purchase order from the low-stock list in Purchasing.",
      "link": "/purchasing",
      "isRead": false,
      "createdAtUtc": "2026-11-28T09:30:00Z",
      "readAtUtc": null
    }
  ]
}
```

`kind` is `info`, `warning` or `error` (severity); `category` is `order`,
`low-stock`, `unpaid`, `webhook` or `general` (what the alert is about) and
selects which email toggle applies. Workspace signals (low stock, pending
orders, unpaid orders, webhook failures) are regenerated by `refresh` and
deduplicated per user per day; business flows such as a new order fan out one
notification per workspace member.

`POST /refresh` returns `{ "created": 1 }` and is safe to poll: alerts are
deduplicated per user per day. `POST /read-all` returns `{ "updated": 2 }`.

### Settings

| Method | Path | Auth |
| --- | --- | --- |
| GET/PUT | `/api/v1/settings/company` | Member / Admin |
| GET | `/api/v1/settings/workspaces` | Member |
| POST | `/api/v1/settings/workspaces` | Admin |
| GET/POST | `/api/v1/settings/team` | Member / Admin |
| PUT | `/api/v1/settings/team/{userId}` | Admin |
| GET/POST | `/api/v1/settings/tax-rates` | Member / Admin |
| PUT/DELETE | `/api/v1/settings/tax-rates/{id}` | Admin |
| GET/PUT | `/api/v1/settings/automation` | Member / Admin |
| POST | `/api/v1/settings/email/test` | Admin |
| GET | `/api/v1/settings/audit` | Admin |

Audit query: `search`, `page`, `pageSize`.

`GET/PUT /api/v1/settings/automation` reads and writes the workspace's
scheduled-reorder, email and loyalty switches (defaults are returned until the
form is saved once):

```json
{
  "autoReorderEnabled": true,
  "autoReorderSupplierId": "…",
  "autoReorderIntervalMinutes": 60,
  "lastAutoReorderAtUtc": null,
  "emailNewOrders": true,
  "emailLowStock": true,
  "emailUnpaidOrders": true,
  "emailWebhookFailures": false,
  "loyaltyEnabled": true,
  "loyaltyEarnRate": 1,
  "loyaltyRedemptionEnabled": true,
  "loyaltyPointValue": 0.01,
  "emailConfigured": true,
  "emailHost": "smtp.example.com",
  "emailFrom": "no-reply@example.com"
}
```

`emailConfigured`, `emailHost` and `emailFrom` are read-only and reflect the
API host's `Email:*` configuration. The interval must be at least 5 minutes,
and an enabled auto-reorder requires a supplier (`400` otherwise).
`POST /api/v1/settings/email/test` queues a message to the signed-in user and
returns `{ "configured": true, "queued": true, "to": "…", "reason": null }`.

`POST /api/v1/settings/workspaces` creates a branch in the current tenant:

```json
{ "name": "Downtown Branch", "currencyCode": "EUR", "timeZone": "Europe/Berlin" }
```

The caller receives a membership in the new workspace, and a default
`MAIN` warehouse is created so stock can be tracked there immediately. The
response has the same shape as the workspace list.

### Integration settings (workspace admin)

| Method | Path | Auth |
| --- | --- | --- |
| GET | `/api/v1/integration/status` | Admin |
| POST | `/api/v1/integration/disable` | Admin |
| POST | `/api/v1/integration/reconnect` | Admin |
| POST | `/api/v1/integration/revoke` | Admin |
| GET/POST | `/api/v1/integration/api-keys` | Admin |
| DELETE | `/api/v1/integration/api-keys/{id}` | Admin |
| GET | `/api/v1/integration/events` | Admin |
| GET | `/api/v1/integration/deliveries` | Admin |
| POST | `/api/v1/integration/events/{id}/retry` | Admin |

### Host platform API

| Method | Path | Scope |
| --- | --- | --- |
| GET | `/api/v1/integrations/products/search` | `products.read` |
| GET | `/api/v1/integrations/products/{id}` | `products.read` |
| GET | `/api/v1/integrations/products/{id}/availability` | `products.read` |
| GET | `/api/v1/integrations/products/{id}/pricing` | `products.read` |
| GET | `/api/v1/integrations/offers/active` | `offers.read` |
| GET | `/api/v1/integrations/customers/search` | `customers.read` |
| GET | `/api/v1/integrations/customers/{id}` | `customers.read` |
| GET | `/api/v1/integrations/customers/{id}/orders` | `customers.read` |
| GET | `/api/v1/integrations/orders/{id}` | `orders.read` |
| GET | `/api/v1/integrations/orders/{id}/status` | `orders.read` |
| POST | `/api/v1/integrations/provision` | HMAC signature |
| POST | `/api/v1/integrations/sso/exchange` | returns 501 |

Example:

```http
GET /api/v1/integrations/products/search?q=lamp&page=1&pageSize=20
X-Api-Key: cmk_ab12cd34ef_…
```

See `GET_ASSIST_INTEGRATION.md` for payloads, scopes and lifecycle.

## Stable vs. internal

- **Stable external contract:** everything under `/api/v1/integrations/*`
  plus the provisioning request/response. Changes require a contract version
  discussion with Get Assist.
- **Dashboard contract:** `/api/v1/*` (non-integration). The Next.js client and
  API ship together; additive changes are expected. Breaking changes require a
  new path version.
