# Business Ledger & Accounting — Design

**Date:** 2026-11-28
**Status:** Phase 0 & Phase 1 shipped (see Progress)
**Source spec:** `docs/business_ledger_complete_requirements_v2.md` (22 sections)

## Intent & why

The product today is a solid multi-tenant e-commerce ERP (catalog, inventory,
orders, customers, pricing, purchasing, finance, reports, settings, integration).
The new spec turns it into a **full business ledger & accounting system** for a
China-import → Bangladesh retail/wholesale business. The defining traits of that
business, which the current system does not model, are:

- **Dual currency** — buy from China suppliers in **RMB**, run the business and
  report in **BDT**, with a transaction-specific exchange rate preserved forever.
- **Landed cost** — a product's true cost = RMB cost converted to BDT + allocated
  sea/air freight + customs/clearance, computed per **batch/lot**.
- **Batch/lot inventory** — every received lot keeps its own landed cost, and
  profit is computed from the lot that was actually sold (not a current price).
- **Import pipeline** — ordered ≠ shipped ≠ in-transit ≠ received, with partial
  shipments and partial receiving.
- **Ledger & due management** — customer market due, supplier/China ledger,
  ageing, capital, daily reconciliation, memos, employees/salary, approvals.

**Decision (confirmed):** build the missing modules first on the existing UI, then
do a single unified UI/UX redesign pass at the end. No screen is designed twice.

## Goals

- Implement every in-scope section of the spec (1–20, 22) as persisted, API-backed,
  tenant/workspace-scoped features that follow existing conventions.
- Preserve the invariants in spec §22 (distinct pipeline quantities, confirmed-receipt
  only adds stock, per-batch landed cost, per-transaction FX rate, one linked record set).
- Keep multi-tenancy, role security, audit log and outbox behaviour intact.
- Each phase is independently shippable, tested and verified before the next begins.

## Non-goals / anti-goals

- **No Projects module** (spec §21 is explicitly excluded). Do not add project entities.
- No payment gateway, shipping-carrier, email/SMS or tax engine (unchanged from today).
- No automated reorder → purchase order (unchanged).
- Anti-goal: a "pretty" redesign that leaves the accounting wrong. Correctness first.
- Anti-goal: rewriting working modules. Extend, don't replace, existing entities.

## Constraints

- Stack is fixed: ASP.NET Core 10 minimal APIs, EF Core 10 + PostgreSQL, Next.js 16
  App Router + React 19 + Tailwind 4. New code follows these.
- Every new entity is a `WorkspaceEntity` (auto tenant/workspace stamping + global
  query filters). Every new `DbSet` needs a query filter + index in `CommerceDbContext`.
- Money is `decimal` (18,2) — already enforced globally. **FX rates need more scale**
  (see Phase 0), so the global precision loophole is handled explicitly.
- Roles today: Viewer/Staff/Manager/Admin/Owner. Spec needs owner-only landed-cost &
  profit plus per-module view/add/edit/approve/export/delete control → extend, don't
  replace, the role model.
- Migrations are EF Core; a new migration per phase. Tests use SQLite via
  `WebApplicationFactory` — new entities must work on both providers.

## Approaches considered

1. **Modules first, redesign after (chosen).** Build all missing accounting on the
   current UI, then one redesign pass. *Trades off:* the new screens get restyled
   once at the end. *Why chosen:* avoids designing every screen twice and keeps the
   accounting correct before cosmetics; matches the user's explicit priority.
2. Redesign first, then modules. *Rejected:* the design system would be built against
   screens that don't exist yet, then reworked as modules land — double work.
3. Interleaved per module. *Rejected:* slowest; redesign is a cross-cutting concern
   (shell, tokens, primitives) that is more efficient as one focused pass.

## How it gets built (the "how" decisions)

- **New domain area** `Commerce.Domain.Ledger` (plus `Accounting`) for the new
  entities, mirroring the existing per-area folder pattern.
- **New services** in `Commerce.Infrastructure.Services` (e.g. `LedgerService`,
  `LandedCostService`, `ShipmentService`, `ReconciliationService`,
  `PayrollService`, `ApprovalService`), registered in `DependencyInjection.cs`.
- **New endpoint groups** in `Commerce.Api/Endpoints` mapped in `Program.cs`,
  each `.RequireAuthorization(...)` per existing role conventions.
- **Frontend**: new route folders under `src/app/(app)/…`, new types in
  `lib/types.ts`, new nav groups in `AppShell.tsx`. Reuse `components/ui.tsx`
  primitives. New charts via `components/charts.tsx`.
- **Money/FX**: `decimal` for money; `decimal(18,6)` for FX rates (explicit
  `HasPrecision` override so the global 18,2 loop doesn't truncate rates).
- **Landed cost** is computed at goods-receipt time and **frozen onto the batch**;
  later freight/cost corrections create an adjustment, never silently recompute a
  sold lot's cost.
- **Approvals** are a generic `ApprovalRequest` entity (polymorphic target) so
  vouchers, reconciliation discrepancies, returns, etc. share one queue.

## Data model (new entities, by phase)

### Phase 0 — Foundation
- `ExchangeRate` (workspace, currency pair, rate `decimal(18,6)`, effective date,
  isDefault). `CommerceWorkspace` gains `BaseCurrencyCode` (default `BDT`) and
  `SecondaryCurrencyCode` (default `RMB`); existing `CurrencyCode` kept as the
  base for back-compat.
- `AccountHead` (income/expense/cash/bank/other, name, isSystem).
- `PaymentMethod` config (Cash/Bank/Mobile Financial Services) — seed defaults.
- `ApprovalRequest` (type, targetId, status Pending/Approved/Rejected, requestedBy,
  decidedBy, note, timestamps).
- Role/permission extension: `RolePermission` (role, module, view/add/edit/approve/
  export/delete booleans) + owner-only flags on landed-cost & profit modules.

### Phase 1 — Landed cost & batch inventory
- `Shipment` (purchaseOrderId, mode Sea/Air, reference, vessel/flight, etd/eta,
  status, remarks) — also serves Phase 2 tracking.
- `ShipmentCost` (shipmentId, category Freight/Customs/Clearance/Other, amount,
  currency, fxRate, bdtAmount, allocationBasis).
- `Batch` / `Lot` (variantId, warehouseId, goodsReceiptId, shipmentId, quantityReceived/
  sold/remaining/adjusted, landedCostPerUnit, rmbCostPerUnit, fxRate, costComponentsJson).
- `StockItem` gains nothing structural; batch is the cost source. `StockMovement`
  gains optional `BatchId`. Stock value reports sum `Batch.landedCost * remaining`.

### Phase 2 — Import order & shipment tracking
- Extend `PurchaseOrder`/new `ShipmentStage` rows: ordered/shipped/inTransit/received
  quantities per line (distinct, per §22). Partial shipment & partial receiving.
- Single dashboard aggregating all stages.

### Phase 3 — Ledgers & dues
- `CustomerLedgerEntry` (or derive from invoices+payments), `MarketDue` view.
- `SupplierLedgerEntry`, China ledger in RMB (paid/outstanding RMB + BDT equiv).
- `DueAgeing` buckets (0–30/31–60/61–90/90+).
- `AccountStatement` (date-wise), `FundTransfer` (from/to account head).

### Phase 4 — Reconciliation, expenses, capital
- `DailyReconciliation` (date, opening, received, sold, damage, returns, adjustments,
  expectedClosing, physicalCount, difference, reason, userId, approvalId).
- `Expense` extended with category config + attachment ref (reuse MediaAsset).
- `CapitalAccount` / `CapitalMovement` (introduced/withdrawn), capital-in-stock,
  capital-in-receivables, live cash/bank.

### Phase 5 — Profit & Loss
- COGS from `Batch.landedCostPerUnit` of the sold lot. P&L: Sales, COGS, Gross,
  Expenses, Net. Per-product, per-unit, daily/monthly/yearly. Owner-only.

### Phase 6 — Memo & payroll
- `Memo` (number, date, customer, lines, discount, total, status Draft/Confirmed/
  Cancelled) + convert-to-invoice. PDF export.
- `Employee`, `SalaryRecord` (pay/advance/generate), employee top ledger.

### Phase 7 — Approvals & consolidated reports
- Wire `ApprovalRequest` into vouchers/reconciliation/returns. Activity log already
  exists (AuditLog) — surface pending approvals + rejected vouchers.
- All-ledgers & management report aggregation endpoints/screens.

### Phase 8 — UI/UX redesign
- Single cross-cutting pass: design tokens, AppShell, ui.tsx primitives, charts,
  density/theme, responsive, then restyle every screen (existing + new) to the new
  system. Verify with the design-review skills.

## Phasing & verification

Each phase ships as: domain → DbContext (DbSet+filter+index) → migration →
service → endpoints → frontend types/api/page → tests. A phase is "done" only when
`dotnet test` passes and the new screens render against seeded data. Phases are
independent; later phases assume earlier ones.

## Left to the builder

- Exact allocation basis for freight (by value / by quantity / by weight) — default
  to **by landed value**, configurable per shipment.
- Whether China ledger is a separate entity or a filtered view of supplier payments
  in RMB — default to a **filtered view + cached balance** to avoid duplication.
- PDF generation approach for memos/invoices (server-side vs client print) — default
  to **client print via existing print CSS**, server PDF only if needed.

## Progress

### Phase 0 — Foundation ✅ shipped
- `ExchangeRate`, `AccountHead`, `ApprovalRequest`, `RolePermission` entities.
- `CommerceWorkspace` gains `BaseCurrencyCode` (BDT) + `SecondaryCurrencyCode` (RMB).
- FX fields use `decimal(18,6)` via explicit precision override.
- `LedgerService` + `/api/v1/exchange-rates`, `/account-heads`, `/approvals`,
  `/role-permissions` endpoints.
- Migration `20261128174441_AddLedgerLandedCostBatches`.

### Phase 1 — Landed cost & batch inventory ✅ shipped
- `Shipment`, `ShipmentCost`, `Batch` entities; `StockMovement.BatchId`.
- `LandedCostService`: shipments + status, cost lines, batch receipt with frozen
  landed cost, **FIFO** lot consumption, late-cost true-up revaluing **unsold
  remainder only**, returns to original lots.
- `/api/v1/shipments` (CRUD + status + costs), `/api/v1/batches`.
- Frontend: `/ledger` page with 6 tabs (Shipments, Batches & landed cost, Exchange
  rates, Account heads, Approvals, Role permissions); nav entry in Operations.
- Verification: **45/45 tests pass** (37 existing + 8 new `LedgerTests`); tsc,
  eslint and `next build` all clean.

### Phase 2 — Import order & shipment tracking ✅ shipped
- `ShipmentItem` entity; `PurchaseOrderItem.QuantityShipped` added.
- `LandedCostService.AddShipmentLinesAsync` (partial shipment, capped at ordered qty),
  `GetImportPipelineAsync` (single dashboard with ordered / shipped / in-transit /
  received kept distinct), `ListShipmentItemsAsync`.
- Endpoints: `POST /api/v1/shipments/{id}/lines`, `GET /api/v1/import/pipeline`.
- Frontend: **Import tracking** tab with 4 stage totals + per-line progress bars;
  "Ship" action on shipments opens a partial-shipment line dialog.
- Verification: **50/50 tests pass** (+5 `ImportPipelineTests`); tsc, eslint and
  `next build` clean.

### Phase 3 — Ledgers & dues ✅ shipped
- `PurchaseOrder.FxRate`; `SupplierPayment.CurrencyCode`, `FxRate`, `BdtAmount`
  (per-transaction frozen rate, spec §8). Migration `AddSupplierPaymentFx`.
- `DueService`: customer **Market Due** + 0-30/31-60/61-90/90+ ageing, customer
  ledger with running balance, **China/supplier RMB ledger** (billed/paid/
  outstanding + BDT equivalent at each bill's frozen rate), supplier ledger,
  account statement (payments + expenses, chronological with running balance).
- `PurchasingService.PaySupplierAsync` now resolves currency (explicit → PO →
  workspace base) and FX rate (explicit → default rate → 1 for base), stores
  `BdtAmount`, and converts back to PO currency when crediting `AmountPaid`.
- Endpoints: `GET /api/v1/market-due`, `/api/v1/customer-ledgers[/{id}]`,
  `/api/v1/china-ledger`, `/api/v1/suppliers/{id}/ledger`,
  `/api/v1/account-statement`.
- Frontend: **Market due** tab (totals + ageing buckets + per-customer rows)
  and **China ledger** tab (RMB totals + BDT equivalent at default rate);
  both open a running-balance ledger modal per party.
- Verification: **56/56 tests pass** (+6 `DueLedgerTests`); tsc, eslint and
  `next build` clean.

### Phase 4 — Reconciliation, expenses, capital ✅ shipped
- Backend: new enums `CapitalEntryType`, `ReconciliationStatus`; entities
  `ExpenseCategory`, `CapitalEntry`, `FundTransfer`, `StockReconciliation`,
  `StockReconciliationLine`; services `ReconciliationService` (count-sheet
  compute, create, decide) and `FundService` (capital CRUD, transfers,
  capital & cash/bank summary); expense-category CRUD + day/month/year
  summaries in `PaymentService`.
- Rules honored: Reservation/Release excluded from on-hand math; clean count
  (diff = 0) auto-approves; discrepancy raises a shared `ApprovalRequest`
  (type `stock.reconciliation`) for a Manager; one reconciliation per
  warehouse+day (unique); fund transfers only between Cash/Bank account
  heads; cash/bank balances derived from all money movements (capital,
  receipts, payments, expenses, supplier payments, transfers — card/MFS
  settle into bank).
- Endpoints: `/api/v1/capital-entries`, `/api/v1/capital/summary`,
  `/api/v1/fund-transfers`, `/api/v1/reconciliations[+ /compute,
  /{id}/decide]`, `/api/v1/expense-categories`, `/api/v1/expenses/summary`.
- Frontend: Ledger gains **Reconciliation** (count sheet with
  expected/physical/diff + history with Approve/Reject) and **Capital &
  fund** (6 summary cards + capital entries + transfers) tabs with 3 modals;
  Finance expenses tab gains a summary strip (total, by-category chips,
  by-period bars), a period selector and category management modal.
- Seed: demo workspace seeds 6 default expense categories
  (Rent, Salary, Electricity, Internet, Transport, Other).
- Migration: `AddReconciliationCapitalExpenses`.
- Verification: **64/64 tests pass** (+8 `FundReconciliationTests`); tsc,
  eslint and `next build` clean.

### Phase 5 — Profit & loss with batch COGS ✅ shipped
- Backend: `ProfitAndLossService` — daily/monthly/yearly P&L (sales ex tax,
  COGS, gross profit, expenses, net profit, margins) and profit per product
  and per sold unit; `LandedCostService.AllocateFifoAsync` (read-only FIFO
  preview); order confirmation now stamps the **FIFO weighted landed cost**
  onto `OrderItem.UnitCost` and writes one batch-tagged `Sale` movement per
  lot (short lots top up at standard cost so confirmation never blocks);
  cancelling a confirmed order or approving a return restores units to the
  exact lots they came from.
- Owner-only: `GET /api/v1/reports/profit-loss` and
  `/api/v1/reports/product-profit` allow Owner/Admin always; every other
  role needs a `CanView` grant on the seeded **“Profit & loss”** module row
  (Ledger → Role permissions).
- Frontend: Finance gains a **Profit & loss** tab — six summary cards
  (sales, COGS, gross profit, expenses, net profit, range), daily/monthly/
  yearly breakdown table and a profit-per-product/per-unit table; a 403
  shows a lock state explaining how to grant access.
- Verification: **69/69 tests pass** (+5 `ProfitLossTests`); tsc, eslint
  and `next build` clean.

### Phase 6 — Memo entry, employees & salary ✅ shipped
- Backend: `SalesMemo`/`SalesMemoItem` with a unique `MEMO-` number,
  Draft → Confirmed → Cancelled states, customer details, per-line quantity,
  unit price and discount. Drafts never touch stock or money; a confirmed
  memo can generate a sales invoice, which creates a real order at the memo's
  prices and confirms it through `OrderService` (stock, FIFO cost and invoice
  all come from the normal flow). Invoiced memos are frozen.
- Employees: `Employee` records with monthly salary and active flag;
  `SalaryPayment` rows for Salary / Advance / Bonus. **Salary Generate**
  creates one Pending row per active employee for a `yyyy-MM` month and skips
  existing months. **Paying** a row books a real `Expense` (category Salary,
  Salary advance or Bonus) so cash/bank, expense summaries and P&L read one
  money movement; the employee ledger shows history and totals. Removing an
  employee with salary history deactivates them instead of deleting history.
- Endpoints: `/api/v1/memos` CRUD + `/{id}/status` + `/{id}/invoice`;
  `/api/v1/employees` CRUD + `/{id}/ledger`; `/api/v1/salaries` list/create,
  `/generate`, `/{id}/pay` and cancel.
- Frontend: new **Memos** page (filters, stats, create/edit line editor,
  confirm/cancel/delete, generate invoice, print) with a printable
  `/memos/[id]/print` document; new **Employees** page with Employees and
  Salaries tabs, employee form, employee ledger modal, payroll generation,
  salary/advance/bonus entry, pay and cancel flows. Navigation and command
  palette entries added.
- Verification: **76/76 tests pass** (+7 `MemoHrTests`); tsc, eslint and
  `next build` clean.

### Phase 7 — Approvals wiring & consolidated reports ✅ shipped
- **Returns** now enter the shared `ApprovalRequest` queue (type `order.return`,
  target = return id). A decision — from the order screen or the Ledger
  Approvals tab — applies the real action: an approved return restocks the
  exact lots sold, records the `Refund` and updates the order; a rejected one
  leaves stock and money untouched. `OrderReturn.ApprovalRequestId` links the
  two records, and both paths sync the same approval row.
- **Reconciliation** decisions made from the shared queue now call
  `ReconciliationService.DecideAsync`, so the count status changes instead of
  only the approval badge.
- **Management reports** (`ManagementReportService`, spec §18):
  `/api/v1/reports/all-ledgers` (client, supplier RMB/BDT and employee top
  ledgers with totals), `/api/v1/reports/receipts-payments` (receipts,
  payments, net and every money movement in a date range) and
  `/api/v1/reports/balance` (stock at landed cost, cash/bank, receivables,
  supplier payable, pending salary, capital and net position). Every figure is
  aggregated from the same payment, expense, order, batch and ledger records
  the rest of the app reads.
- **DI:** `LandedCostService` resolves exchange rates through a static
  `LedgerService.LookupRateAsync` helper, removing the
  `LedgerService → OrderService → LandedCostService → LedgerService` cycle.
- Frontend: Reports page gains **All ledgers**, **Receipts & payments** and
  **Balance** tabs; deciding an approval on the Ledger page now refreshes both
  the approval queue and the reconciliation list.
- Verification: **83/83 tests pass** (+7 `ApprovalReportingTests`); tsc, eslint
  and `next build` clean.

### Phase 8 — Unified UI/UX redesign ✅ shipped
- **Token layer (`globals.css`):** added semantic tokens on top of the existing
  theme presets — `surface-sunken`, `surface-hover`, `line-faint`, `ink-hover`,
  the full `sidebar-*` chrome scale, `chart-1…6`, plus theme-invariant `danger`,
  `danger-hover` and `lime-ink`. `northwind`, `slate`, `cobalt` and `host` all
  define the same contract, so a theme swap restyles chrome, tables and charts
  together. Scrollbars, selection and skeletons now read from tokens; a global
  `prefers-reduced-motion` block stops animation and shimmer.
- **Primitives (`ui.tsx`):** Buttons gain ring/active states and token hovers;
  badges, cards, inputs, switch, table, tabs, modal (`70dvh`), empty state,
  avatar and toasts all tokenised. `Tabs` expose `aria-pressed`; toasts live in
  an `aria-live="polite"` region. `PageHeader` no longer renders a section
  kicker — the eyebrow API was removed and all call sites stripped, so the page
  title carries the screen alone.
- **Charts (`charts.tsx`):** series, grid, axis labels, tooltips, donuts,
  sparklines and progress bars read `var(--chart-*)` / theme tokens instead of
  hard-coded hex.
- **AppShell:** sidebar fully tokenised (active row = `sidebar-active` + 2px
  inset lime rail, `aria-current`), Escape closes the mobile drawer, workspace
  and create menus, the mobile backdrop is a labelled button, and a
  skip-to-content link targets `<main id="main">`.
- **Accessibility mechanics:** `Modal` traps Tab, focuses the first field,
  restores focus on close and keeps `role="dialog"` / `aria-modal`; clickable
  table rows are keyboard-activatable (Enter/Space) with a visible ring and
  `th scope="col"`; tab groups expose `aria-pressed`.
- **Screens:** dashboard, reports, ledger, finance, products, inventory,
  settings, integration, command palette, employees, memos, orders, auth all
  swept to the same tokens; raw hex replaced with semantic classes. The login
  hero's fabricated revenue card was replaced with truthful product capabilities
  and the decorative gradient blobs and grid overlay were removed.
- **Typography & contrast:** every function-bearing size below 11px was raised
  (labels stay at 11px, prose/meta at 12px), the avatar floor is 11px, and the
  detector's `tiny-text` / `undersized-ui-text` rules return nothing. `--muted`
  was darkened in all four themes until it clears 4.5:1 on canvas, surface,
  surface-hover and surface-sunken; `--sidebar-group` clears 4.5:1 on the
  sidebar. Semantic money/status text moved to the 700 steps so it reads on
  card and row surfaces.
- **Structural cleanup:** nested card-in-card tiles were flattened to tinted
  surfaces, empty-state icon tiles became plain icons beside the heading (the
  icon-tile-above-heading pattern), heading order now starts at `h2` inside
  empty/error states, and long integration/help paragraphs are measure-capped.
- **Documentation:** `PRODUCT.md` records product truth; root `DESIGN.md`
  carries the token contract, type/spacing/radius scales, the 11px/12px
  minimums, component rules and do/don't list for future screens. Deliberate
  detector exceptions (the incumbent Geist face and the warm-paper canvas) are
  recorded with reasons in `.impeccable/config.json`.
- **Rendered verification:** Impeccable browser audits returned **0 findings**
  on all 16 authenticated app routes, the product, order and customer detail
  pages, the invoice print page, and all 35 tab states across ledger, reports,
  settings, integration, offers and inventory; mobile viewports (390×844)
  returned **0 findings** for `/login`, `/register`, `/dashboard`, `/ledger`
  and `/reports`. A CDP console capture confirmed **no hydration errors** on
  `/login` or `/register`.
- **Verification:** backend **83/83 tests pass** (unchanged); `npx tsc --noEmit`,
  `npm run lint`, `npm run build` all clean; Impeccable detector over
  `frontend/src` returns **0 findings**. No commits were made — all changes
  remain working-tree edits.

## Decisions (human partner granted free hand — builder's calls)

1. **Roles:** fixed 5-role enum + configurable per-module `RolePermission` matrix
   (view/add/edit/approve/export/delete). "Add Role" = clone/assign a matrix.
   Owner-only flags gate landed-cost & profit. No dynamic Role entity in v1.
2. **FX:** RMB is a parallel ledger. No FX gain/loss P&L in v1. Each RMB bill/payment
   keeps its frozen rate; outstanding shown at original rate. (FX gain/loss account
   and settlement-rate field are a documented future extension, not built now.)
3. **Lot selection at sale:** automatic **FIFO** across a variant's batches with
   remaining qty; the chosen lot(s) and their landed cost are written to the order
   line / invoice line. Returns restock the original lot at original landed cost.
4. **Late landed-cost true-up:** a late freight/customs cost **revalues the unsold
   remainder** of the batch (go-forward COGS & stock value update); **sold units are
   never recomputed**. Posted as a batch cost adjustment with audit trail.