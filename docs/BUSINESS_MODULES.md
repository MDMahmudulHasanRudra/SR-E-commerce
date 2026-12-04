# Business Modules

This document describes the shipped business behaviour. Each module is backed
by persisted data and exposed through `/api/v1`. Unless stated otherwise, all
operations are tenant- and workspace-scoped.

## Catalog

**Purpose:** maintain the sellable product catalog.

- Products have a name, SKU, descriptions, category, brand, status
  (`Draft`/`Active`/`Archived`), cost price, base price, compare-at price, tax
  rate, tags, SEO fields and images (URLs).
- Every product has at least one variant. Variants carry SKU, attributes JSON,
  cost, price and an `IsDefault` flag. Variant prices drive order pricing.
- Categories support a parent, description, active flag and sort order.
- Brands carry a name and optional logo URL.
- Products can be exported to CSV (`GET /api/v1/products/export`) and imported
  from a CSV body (`POST /api/v1/products/import`, Manager+). Import creates or
  updates by SKU and reports created/updated counts.
- Product images can be uploaded to workspace storage with
  `POST /api/v1/media` (multipart form, Manager+). The API writes the file
  under `Media:RootPath`, stores a `MediaAsset` row (file name, URL, content
  type, size, alt text) and serves it from `/media/...`. Uploads are validated
  by extension (`png`, `jpg`, `jpeg`, `webp`, `gif`, `avif`) and size.
  `GET /api/v1/media` lists recent assets and `DELETE /api/v1/media/{id}`
  removes the file and the row. The product form uploads an image and appends
  the returned URL to the product's image list.
- Bulk actions (`POST /api/v1/products/bulk`, Manager+) accept `activate`,
  `archive` or `delete` for a list of ids and return the affected count plus
  any per-row errors. `delete` is a soft delete.
- Product deletion is a soft delete (`IsDeleted`); the product disappears from
  normal queries and stock views.
- Changing a variant price on update records a `PriceChange` row (old price, new
  price, reason). `GET /api/v1/products/{id}/price-history` returns the newest
  200 entries, shown on the product detail screen.
- Product create/update/archive emits integration events (see
  `EVENTS_AND_WEBHOOKS.md`).

Role rules: read = Member; create/update/delete/import = Manager or above.

## Inventory

**Purpose:** know what is on hand, reserved and available.

- Warehouses are workspace-scoped; exactly one is the default. Orders reserve
  and consume stock from the default warehouse.
- Stock is tracked per warehouse + variant with `QuantityOnHand` and
  `QuantityReserved`. Available = on hand − reserved.
- Stock movements are append-only and typed: `Adjustment`, `TransferIn`,
  `TransferOut`, `PurchaseReceipt`, `Sale`, `Return`, `Reservation`, `Release`.
- Adjustments (`POST /api/v1/inventory/adjust`) accept a positive or negative
  quantity delta and are rejected if on-hand would go negative.
- Transfers move quantity between warehouses with paired out/in movements and
  reject negative source balances.
- Low-stock rows are determined by the variant's `ReorderPoint` compared with
  available quantity. The `GET /api/v1/inventory/low-stock` endpoint and
  `?lowStock=true` filter use this rule.
- Reorder point/quantity are persisted on stock items and editable through
  `PUT /api/v1/inventory/reorder` (Manager+) and the Reorder action on the
  inventory screen. Setting thresholds for a variant with no stock record
  creates a zero-quantity record for that warehouse.

Role rules: read = Member; adjust = Staff+; warehouses/transfers = Manager+.

## Orders

**Purpose:** capture, confirm, fulfil and reverse sales.

### Creation

1. The default warehouse is selected.
2. Every line must reference an active variant of an active product.
3. Available stock is checked before the order is created.
4. The effective unit price is recalculated server-side from the variant price
   and the best live offer for the requested quantity.
5. Coupon discounts are validated against subtotal, dates, activity and
   redemption limits.
6. Subtotal, offer discount, coupon discount, tax per line, shipping and grand
   total are computed with `decimal`.
7. Stock is reserved and `Reservation` movements are written in a transaction.
8. `commerce.order.created` is queued in the outbox.

An order starts `Pending`, `Unpaid`, `Unfulfilled`.

### Status workflow

```text
Pending ──► Confirmed ──► Processing ──► Shipped ──► Delivered
   │            │              │            │            │
   └────────────┴──────────────┴──► Cancelled           └──► Returned
                                                             │
                                                    Refunded ◄┘
```

- **Confirm** requires `Pending`, re-checks stock, converts reservations into a
  `Sale` movement (on hand decreases), and creates an invoice if none exists.
- **Processing** requires `Confirmed`.
- **Ship** accepts `Confirmed` or `Processing`, sets shipped timestamp and
  partial fulfilment.
- **Deliver** requires `Shipped`, sets fulfilled.
- **Cancel** accepts `Pending`, `Confirmed` or `Processing`. If the order was
  confirmed, stock is returned; otherwise the reservation is released.
- **Return** accepts `Shipped` or `Delivered`.
- **Refund** is not allowed from `Cancelled`/`Pending`.

Invalid transitions return `409 INVALID_STATE`.

### Bulk actions and CSV export

- `POST /api/v1/orders/bulk` (Staff+) accepts `confirm` or `cancel` for a list
  of ids. Each id runs through the normal transition rules; ids that cannot move
  are reported in `errors` while the rest are applied, and the response is
  `{ affected, errors }`.
- `GET /api/v1/orders/export` (Member) streams a CSV for the active filters
  (search, status, payment status, customer and date range).
- The same export pattern exists for products, customers and payments
  (`/products/export`, `/customers/export`, `/payments/export`).
- The dashboard and customers screens select rows and apply bulk actions or a
  server-side export in one click.

### Invoices, returns and refunds

- An invoice is generated on confirmation with a sequential invoice number and
  the order's totals. `GET /api/v1/orders/{id}/invoice` returns it.
- Returns capture a reason, refund amount and optional items JSON. Managers
  approve or reject them.
- Approving a return records a refund, updates `RefundedTotal` and payment
  status, and may move the order to `Refunded`. A `commerce.refund.completed`
  event is queued.
- Payments recorded against an order update its payment status
  (`Unpaid`/`Partial`/`Paid`/`Refunded`).

Role rules: read = Member; create/status/returns = Staff+; approve/reject =
Manager+.

## Customers

**Purpose:** a lightweight CRM for B2C and B2B buyers.

- Customers store names, email, phone, company, notes, free-form tags and a
  business flag.
- Addresses are typed (`shipping`, `billing`, …), with a default per customer.
- Duplicate detection compares email and/or phone (`GET
  /api/v1/customers/duplicates`).
- A customer can be linked to one external system/id
  (`ExternalSource`/`ExternalId`) and unlinked later. This is the hook intended
  for future Get Assist mapping.
- Customer detail includes order count, total spent, last order and order
  history.
- Per-customer price lists: `POST /api/v1/price-lists` with a `customerId`
  stores a negotiated price for a variant. Quotes and order creation resolve
  the customer price first (then the customer tag price, then the list price).
  Entries are listed with `GET /api/v1/price-lists?customerId=…` and removed
  with `DELETE /api/v1/price-lists/{id}` (Manager+).
- Bulk delete (`POST /api/v1/customers/bulk`, Manager+) accepts `delete` for a
  list of ids and returns `{ affected, errors }`. Deleted customers are soft
  deleted and disappear from lists.
- CSV export: `GET /api/v1/customers/export` respects the active search, tag
  and account-type filters.
- Deletion is soft (`IsDeleted`); orders keep their denormalised customer name.

Role rules: read = Member; create/update/addresses = Staff+; delete/link =
Manager+.

## Gift cards and loyalty

**Purpose:** stored-value and repeat-purchase incentives.

### Gift cards

- A card has a generated `GC-XXXX-XXXX-XXXX` code (unique per workspace), an
  opening balance, an optional customer lock, an optional expiry, a note and a
  status (`Active`/`Disabled`/`Exhausted`; exhausted is derived from the
  balance).
- `POST /api/v1/gift-cards` (Manager+) issues a card and records an `issue`
  movement. `GET /api/v1/gift-cards` lists with search/status/customer filters;
  `GET /api/v1/gift-cards/{id}` includes the movement ledger;
  `PUT /api/v1/gift-cards/{id}/status` (Manager+) enables or disables it.
- Redemption happens at order creation with `giftCardCode`: the server
  validates the card (active, unexpired, sufficient balance, customer lock
  matches), applies `min(balance, outstanding)` as a `giftcard` payment against
  the order, decrements the balance, writes a `redeem` movement with the order
  id, sets the order's payment status and queues `commerce.payment.recorded`.
  Because it is a payment, redeemed value appears in finance, payment status
  and reports like any other collection.
- Invalid, disabled, expired or foreign cards reject the order
  (`400`/`409`) — nothing is written.

### Loyalty points

- `WorkspaceAutomation` decides whether loyalty is on, the earn rate (points
  per whole currency unit of grand total) and the redemption rate (value of one
  point).
- Points are awarded to the order's customer when the order is **confirmed**:
  `floor(grandTotal × earnRate)`.
- `loyaltyPointsToRedeem` on order creation deducts points and adds
  `points × pointValue` to the order discount (capped at the subtotal).
  Redeeming requires an existing customer and available points.
- `Customer.LoyaltyPoints` is the denormalised balance; every movement is an
  append-only `LoyaltyTransaction` reachable at
  `GET /api/v1/customers/{id}/loyalty`. The balance is shown on the customer
  profile with its recent ledger.

Role rules: read = Member; issue/disable cards = Manager+.

## Pricing, offers and coupons

**Purpose:** derive the price a customer should pay, without trusting clients.

- Offers are percentage or fixed-amount discounts, optionally limited to all
  products, one product or one category, with a minimum quantity and a live
  date window.
- Coupons are percentage or fixed-amount codes with a minimum subtotal,
  validity window, active flag and optional redemption cap.
- `POST /api/v1/pricing/quote` returns the effective unit price, list price,
  offer discount, applicable coupon discount and the price-list name (when one
  applies) for a variant/quantity, optionally for a `customerId`.
- Customer price lists override the list price: an entry for the exact
  customer wins, then an entry for any of the customer's tags, then the normal
  list price. Each entry carries a `MinQuantity` quantity break (1 = any
  quantity), so a customer or tag can have several tiers per variant. The
  deepest tier at or below the ordered quantity supplies the base price; only
  one entry may exist per target + variant + break (`409` on a duplicate).
- Offers still apply on top of the price-list base price; the order line stores
  the base price in `UnitPrice` and the offer discount in `DiscountAmount`.
- `GET /api/v1/price-lists` lists entries (optionally `?customerId=`) grouped
  by variant with the deepest break first. The UI is the **Price lists** tab on
  `/offers`; customer-specific prices also appear on the customer profile.
- Order creation recomputes all of this server-side.
- Redemptions increment on order creation; a capped coupon deactivates when the
  cap is reached.
- One currency per workspace; percentage values are 0–100.

Role rules: read/quote = Member; create/update/delete = Manager+.

## Purchasing

**Purpose:** replenish stock from suppliers.

- Suppliers store contact details, address, notes and active flag. Views include
  open purchase-order count and total purchased.
- Purchase orders contain variant lines with quantity ordered and unit cost.
  Totals are computed server-side.
- Lifecycle: `Draft` → `Ordered` → `PartiallyReceived`/`Received`, or
  `Cancelled`.
- Receiving records a goods receipt per warehouse, increments on-hand stock with
  `PurchaseReceipt` movements, updates received quantities, and queues
  `commerce.stock.changed`.
- Supplier payments can be recorded against a supplier and optionally a
  purchase order.
- Reorder drafts: `POST /api/v1/purchase-orders/reorder-draft` (Manager+)
  builds one draft purchase order from every active variant whose available
  quantity is at or below its reorder point. The caller chooses the supplier
  (there is no product→supplier link) and may restrict to one warehouse. Line
  quantity is the greater of the reorder quantity and the shortfall. Variants
  that already sit on an open (`Draft`/`Ordered`/`PartiallyReceived`) purchase
  order are skipped and counted in `skipped`; if no candidate remains the call
  returns `409`, and with no low-stock variants at all it returns `400`. The
  purchasing screen exposes this as **Reorder draft**.
- Analytics: `GET /api/v1/reports/purchasing?from=&to=` (Member) returns a
  summary (orders, ordered/received/paid/outstanding, fill rate, average lead
  time, late deliveries), a per-supplier breakdown and payables ageing buckets
  (`Current`, `31-60`, `61-90`, `90+`). `GET /api/v1/reports/purchasing/export`
  returns the same per-supplier rows as CSV. The **Analytics** tab on
  `/purchasing` renders it.
- **Scheduled auto-reorder:** when a workspace enables it in Settings →
  Automation, a background scheduler scans on `Automation:ScanSeconds` and, at
  least `AutoReorderIntervalMinutes` apart, builds a reorder draft for that
  workspace using the configured supplier (the first active supplier is
  adopted if none was chosen). Variants already on an open purchase order are
  skipped; a run with nothing to do is recorded but creates nothing. Each run
  also refreshes workspace signals every 15 minutes so alerts and their emails
  go out without anyone opening the dashboard.

Role rules: read = Member; write = Manager+.

## Finance

**Purpose:** record cash movements and receivables/payables.

- Incoming payments can be tied to an order or recorded as unallocated.
- Recording a payment updates the order's paid/refund total and payment status,
  and queues `commerce.payment.recorded`.
- Refunds are manager-only and update the related order.
- Expenses capture category, description, amount, paid date, method and
  reference; deletion is manager-only.
- `GET /api/v1/finance/summary` returns revenue, refunds, expenses, net
  revenue, receivables, payables, cash collected, totals by method and a daily
  series.
- `GET /api/v1/payments` supports search, method and date filters.

Role rules: read = Member; record payment = Staff+; refunds/expenses = Manager+.

## Reports and dashboard

- `GET /api/v1/dashboard` — headline metrics, sales trend, recent orders,
  low-stock items and top products for the current workspace. Optional
  `from`/`to` (ISO dates) select a range of up to 400 days; the response
  includes the resolved range, the previous period of equal length, revenue,
  orders and average order value for both, and `salesByCategory` (revenue,
  units and share per category). The dashboard UI offers 7/30/90-day presets
  with a period-comparison panel and a category donut.
- `GET /api/v1/reports/sales` — revenue/orders trend and totals.
- `GET /api/v1/reports/products` — units sold, revenue and profit per product.
- `GET /api/v1/reports/stock` — on-hand, reserved, available, reorder point,
  stock value and low-stock flag.
- `GET /api/v1/reports/customers` — new customers, orders and revenue by period.
- `GET /api/v1/reports/purchasing` — supplier spend, fill rate, lead time and
  payables ageing for a date range (see Purchasing above).
- `GET /api/v1/reports/export?type=sales|products|stock|customers` — CSV.
- `GET /api/v1/payments/export` — payments CSV with the same filters as
  `GET /api/v1/payments`.
- All report endpoints accept optional `from`/`to` dates where meaningful.

## Notifications

**Purpose:** a per-user in-app inbox for workspace events.

- Notifications are stored per user and workspace with a dedupe key, so
  polling never creates duplicates.
- Alerts are generated on demand (`POST /api/v1/notifications/refresh`)
  from workspace state — for example low stock and new orders — and new orders
  also fan out a notification to workspace members when they are created.
- `GET /api/v1/notifications` returns the feed and unread count; `take` is
  clamped to 100. `GET /api/v1/notifications/unread-count` returns the badge
  count alone.
- `POST /api/v1/notifications/{id}/read` and `POST /api/v1/notifications/read-all`
  mark items read; `POST /api/v1/notifications/refresh` returns how many new
  notifications were created.
- `kind` is `info`, `warning` or `error` (severity) and `category` is
  `order`, `low-stock`, `unpaid`, `webhook` or `general` (what it is about).
  The category drives the bell icon and the per-category email toggles.
- When SMTP is configured and the workspace has the matching toggle on, a fresh
  notification is mirrored into an `EmailMessage` in the same save, so the inbox
  and the mail queue never disagree. The mail queue is drained by a background
  dispatcher with exponential backoff; a mail server outage never affects the
  request that created the alert.
- The dashboard shell shows a bell with the live unread count (polled once a
  minute), a dropdown feed, per-item read and mark-all-read.

Role rules: all notification endpoints require an active membership.

## Workspace automation and email

**Purpose:** run routine work without anyone watching the screen.

- Settings → **Automation** (`GET/PUT /api/v1/settings/automation`) holds one
  row per workspace with:
  - **Scheduled reorder** — enabled flag, supplier and scan interval (minimum
    5 minutes), plus the last run timestamp.
  - **Email alerts** — per-category switches for new orders, low stock, unpaid
    orders and webhook failures.
  - **Loyalty** — earn rate, redemption switch and point value.
  Reads return entity defaults when the workspace has never saved the form, so
  nothing has to be seeded.
- SMTP is configured once per deployment under `Email` in `appsettings.json`
  (`Enabled`, `Host`, `Port`, `Username`, `Password`, `From`, `FromName`,
  `UseSsl`, `PublicBaseUrl`, `DispatchSeconds`, `MaxAttempts`). The panel shows
  whether it is ready; `POST /api/v1/settings/email/test` (Admin) queues a
  message to the caller's address.
- Two background services run with the API: `AutomationScheduler` (signal
  refresh + auto-reorder) and `EmailDispatcher` (the mail queue). Both do one
  explicit cycle when driven directly, which is how the integration tests
  exercise them. Setting `Automation:ScanSeconds` or `Email:DispatchSeconds`
  to `0` turns the corresponding job off.

Role rules: read automation = Member; change it or send test mail = Admin.

## Settings, team and audit

- Company settings: company name, workspace name, three-letter currency code
  and time zone.
- Team: list members, create a member with a password and role, change role or
  active flag. Owner-only rules protect the owner role and self-deactivation.
- Tax rates: name, percentage rate, default flag and inclusive flag.
- Audit log: paginated, searchable list of recorded actions with user and
  timestamp.
- Workspace list is also available through `/api/v1/auth/workspaces`.
- Branches: `POST /api/v1/settings/workspaces` adds a workspace to the tenant,
  grants the caller a membership there and creates a default `MAIN` warehouse.
  Switch into it with `POST /api/v1/auth/switch-workspace`.
- Password change: `POST /api/v1/auth/change-password` verifies the current
  password, stores a new PBKDF2 hash and revokes every refresh token for the
  account (other sessions end when their access token expires).

Role rules: read = Member; changes = Admin (and owner rules inside the
service).

## Integration settings

See `GET_ASSIST_INTEGRATION.md`. In short: status, disable, reconnect, revoke,
API-key management, outbox events and delivery logs are available to workspace
Admins. Provisioning is a separate HMAC-authenticated host endpoint.

## Deliberate gaps

- No recurring invoices, subscriptions or marketplace connectors. Gift cards
  and loyalty points are implemented (see above).
- Scheduled reorder exists but has no default supplier per product and no
  approval step before an automatic draft is ordered.
- Price lists are per customer or customer tag with quantity breaks; there is
  no standalone tier table and no FX conversion.
- Media uploads are stored on the API host's disk with no CDN or image
  transformation pipeline.
- Email is supported through the deployment's SMTP settings; there is no SMS
  or push channel and no template editor.
- Integration API keys are read-only and cannot mutate orders, stock or
  payments.
