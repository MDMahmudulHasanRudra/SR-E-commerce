# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

Owners, managers, staff and accountants of a China-import → Bangladesh
retail/wholesale business. They work at a desk during trading hours, often with
one screen and a browser, moving between receiving shipments, selling at the
counter, collecting dues and reconciling cash. Some are not accounting experts;
the interface has to make the books legible without requiring ledger theory.

## Product Purpose

A multi-tenant commerce ERP that runs catalog, inventory, purchasing, orders,
finance and now the full business ledger in one place. Success means the owner
can answer "what did we make, what do we owe, what do customers owe us, and
where did the money go?" from one set of records that never disagree with each
other.

## Positioning

The import pipeline and the books are the same system. Ordered → shipped →
in-transit → received stays distinct, each received lot keeps its own landed
cost, and every sale, return, expense, salary and capital movement feeds the
same ledger that produces profit, receivables, supplier dues and the balance
statement.

## Operating Context

- Workspace-scoped, multi-tenant; every record is filtered by tenant/workspace.
- Currency is BDT for operations, with an RMB parallel ledger for China
  suppliers and a frozen FX rate per transaction.
- Landed cost is computed per batch from RMB cost, freight and customs.
- Sales happen through orders and memos; purchasing happens through purchase
  orders, shipments and receiving.
- Cash, bank, card and mobile-money movements must reconcile against physical
  counts and salary payments.
- Demo workspace: `admin@commerce.local` / `admin@123#`.

## Capabilities and Constraints

- Five fixed roles (Owner, Admin, Manager, Staff, Viewer) plus a configurable
  per-module permission matrix; profit and landed-cost views are owner-gated by
  default.
- FIFO lot selection at sale; returns restore the exact lots sold.
- Approvals are a shared queue for returns and stock-reconciliation
  discrepancies; a decision applies the real action.
- Reports: sales, products, customers, stock, profit & loss, all ledgers,
  receipts & payments and balance.
- No Projects module (spec §21). No FX gain/loss P&L in v1.
- Reads and writes are tenant-bound; export respects the same boundary.

## Brand Commitments

- Working name: Commerce Workspace / Get Assist host platform.
- Existing identity: warm paper canvas, deep forest-green brand, lime accent,
  dark sidebar. The redesign pass preserves this world and refines it rather
  than replacing it.

## Evidence on Hand

- Source specification: `docs/business_ledger_complete_requirements_v2.md`.
- Design and progress record:
  `docs/superpowers/specs/2026-11-28-business-ledger-accounting-design.md`.
- Seeded demo workspace with products, stock, orders, suppliers and expenses.
- No marketing claims, customer testimonials or fabricated metrics exist and
  none may be invented.

## Product Principles

1. One record, many views — every report reads the same money and stock data.
2. Legibility over decoration; a busy operator should never have to decode the
   screen.
3. State is explicit — drafts, pending approvals, receipts versus payments and
   lot costs are never implied.
4. Destructive or irreversible actions are confirmed and explained.
5. Density is a feature, but hierarchy keeps the next action obvious.

## Accessibility & Inclusion

Keyboard reachable controls, visible focus, sufficient text contrast, status
communicated with text as well as colour, and reduced-motion support.
