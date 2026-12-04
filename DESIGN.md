---
name: Commerce Workspace
description: Multi-tenant commerce ERP — midnight navy frame, trust-navy actions, gold value signal, cool neutral canvas.
colors:
  canvas: "#f4f6fa"
  surface: "#ffffff"
  surface-muted: "#fafbfd"
  surface-sunken: "#edf1f7"
  surface-hover: "#f6f9fc"
  ink: "#0f172a"
  ink-soft: "#334155"
  ink-hover: "#1e293b"
  muted: "#5f6e84"
  line: "#e3e8f0"
  line-faint: "#ebeff5"
  line-strong: "#cfd7e3"
  brand: "#1e3a8a"
  brand-hover: "#172e6b"
  brand-soft: "#e9eefb"
  gold: "#d4a72c"
  gold-deep: "#8f6b16"
  gold-soft: "#fbf3dc"
  lime: "#e9c46a"
  sidebar: "#0c1526"
  sidebar-soft: "#131e33"
  sidebar-fg: "#e8edf6"
  sidebar-muted: "#94a3b8"
  sidebar-icon: "#7c8ca6"
  sidebar-group: "#7487a1"
  sidebar-active: "#1b2a45"
  chart-1: "#1e3a8a"
  chart-2: "#a16207"
  chart-3: "#0f766e"
  chart-4: "#7c3aed"
  chart-5: "#be123c"
  chart-6: "#0369a1"
  danger: "#b42318"
  danger-hover: "#912018"
  lime-ink: "#0f172a"
typography:
  display:
    fontFamily: "Geist, ui-sans-serif, system-ui, sans-serif"
    fontSize: "30px"
    fontWeight: 600
    lineHeight: 1.15
    letterSpacing: "-0.02em"
  heading:
    fontFamily: "Geist, ui-sans-serif, system-ui, sans-serif"
    fontSize: "14px"
    fontWeight: 600
    lineHeight: 1.3
    letterSpacing: "0em"
  body:
    fontFamily: "Geist, ui-sans-serif, system-ui, sans-serif"
    fontSize: "13px"
    fontWeight: 400
    lineHeight: 1.6
    letterSpacing: "0em"
  label:
    fontFamily: "Geist, ui-sans-serif, system-ui, sans-serif"
    fontSize: "11px"
    fontWeight: 500
    lineHeight: 1.3
    letterSpacing: "0.08em"
  numeric:
    fontFamily: "Geist, ui-sans-serif, system-ui, sans-serif"
    fontSize: "26px"
    fontWeight: 600
    lineHeight: 1
    letterSpacing: "-0.02em"
rounded:
  sm: "6px"
  md: "8px"
  lg: "10px"
  xl: "12px"
  "2xl": "16px"
  full: "999px"
spacing:
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
  "2xl": "24px"
  "3xl": "32px"
components:
  button-primary:
    backgroundColor: "{colors.ink}"
    textColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  button-brand:
    backgroundColor: "{colors.brand}"
    textColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  button-secondary:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  button-ghost:
    backgroundColor: "transparent"
    textColor: "{colors.ink-soft}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  button-soft:
    backgroundColor: "{colors.brand-soft}"
    textColor: "{colors.brand}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  badge-brand:
    backgroundColor: "{colors.brand-soft}"
    textColor: "{colors.brand}"
    rounded: "{rounded.full}"
    padding: "0 8px"
  button-danger:
    backgroundColor: "{colors.danger}"
    textColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "0 16px"
    height: "40px"
  card:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink}"
    rounded: "{rounded.xl}"
  input:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink}"
    rounded: "{rounded.md}"
    height: "38px"
  sidebar:
    backgroundColor: "{colors.sidebar}"
    textColor: "{colors.sidebar-fg}"
  nav-active:
    backgroundColor: "{colors.sidebar-active}"
    textColor: "#ffffff"
    rounded: "{rounded.md}"
    height: "34px"
---

## Overview

Commerce Workspace is an operations surface, not a marketing site. The visual
world is **midnight navy under a gold signal**: a cool off-white canvas with a
hint of blue so the neutrals never read as dead gray, a deep navy frame that
anchors the page, trust navy as the working brand colour, and gold as the single
high-signal accent for the active item, the logo mark and stored value.

The target feeling is *calm density* — a desk an operator returns to for eight
hours. Surfaces are quiet, borders are faint, and colour is reserved for state:
money in, money out, warnings, and the one active navigation row. Nothing
decorative competes with a number. The palette follows a four-layer build —
neutral foundation, functional accent, semantic status, then theming — and every
text pair was checked against WCAG (body ≥ 4.5:1, chart strokes ≥ 3:1).

Four themes ship from the same token contract — `northwind` (Midnight Navy &
Gold, the default), `slate` (cool teal), `cobalt` (blue), and `host` (neutral
zinc for embedded host pages). Every component consumes semantic tokens, never
raw hex, so a theme swap restyles the whole product including the sidebar and
charts.

## Colors

**Neutral field.** `canvas` is the page, `surface` is any raised card or panel,
`surface-muted` / `surface-hover` are quiet fills and row hovers,
`surface-sunken` is the recessed well behind segmented controls, tabs, table
headers and input rails. `line` is the default border; `line-faint` is an
interior divider (table rows, list separators); `line-strong` is a control edge
that needs to read as interactive.

**Ink.** `ink` is primary text and the filled primary button. `ink-soft` is
secondary body and ghost-button text. `muted` is labels, hints, helper copy and
placeholder text. Do not use `muted` for anything a user must read to make a
decision.

**Brand.** Trust navy `brand` carries primary actions, focus rings, links and
selected states. `brand-soft` is the tinted fill for soft buttons, brand badges
and informational callouts. `gold` / `gold-deep` / `gold-soft` are the stored-value
material: gold is reserved for money that can be spent — gift-card faces and
balances — and `gold-deep` is the only gold allowed to be text on a light
surface (≥ 4.5:1). `lime` is the signal accent — active nav rail, logo tile, live
status dot, selection highlight — and is never used for body text or large
fills. `lime-ink` is the fixed dark ink that sits on a gold tile in every theme.
`danger` / `danger-hover` are the only theme-invariant action pair, used for
destructive buttons; error *copy* uses the rose status scale instead.

**Sidebar.** The sidebar has its own scale (`sidebar`, `sidebar-soft`,
`sidebar-fg`, `sidebar-muted`, `sidebar-icon`, `sidebar-group`,
`sidebar-active`) so dark-chrome contrast can be tuned per theme. Active nav
rows use `sidebar-active` plus a 2px inset `lime` (gold) rail; the label goes
white and the icon goes gold.

**Charts.** `chart-1` … `chart-6` are per-theme categorical colours. They are
the only sanctioned series palette; never hand-pick a hex for a series. Semantic
status colours stay fixed across themes: emerald = positive/received, amber =
warning/pending, rose = negative/rejected, zinc = neutral/draft.

Contrast floor: body text pairs with `surface` at ≥ 4.5:1 and large numerals at
≥ 3:1 in every theme. Status is always carried by a label or icon as well as
colour.

## Typography

One family — **Geist** — across the entire product, with **Geist Mono** for
keyboard hints and any code-shaped string. The scale is deliberately compact to
keep tables scannable.

- **Page title** — 26px mobile / 30px desktop, 600, tracking `-0.02em`. One per
  screen, in `PageHeader`.
- **Section title** — 14px, 600. Card headers and modal titles.
- **Body** — 13px, 400, line-height 1.6. Descriptions cap at ~68ch.
- **Label** — 11px, 500, uppercase, tracking `0.08em`, `muted`. Used for
  table headers, metric labels and field labels. Never use an eyebrow/kicker
  above a page title — the title alone carries the screen.
- **Numeric** — apply the `.num` class (tabular figures) to every currency,
  quantity and percentage so columns align. Metric values are 26px / 600;
  table numerals are 13px.

Numerals are the content. Give them space, align them right in tables, and
never set them in a decorative face.

**Minimums.** Functional text — labels, meta rows, table cells, controls — never
drops below 11px; prose and helper copy sit at 12px or above. The only exception
is non-interactive legal smallprint in a print document, which may use 10px.
Several legacy 9.5–10.5px values were raised to meet this floor.

**Deliberate exceptions.** The detector warnings that this system intentionally
keeps are recorded in `.impeccable/config.json`: Geist (the incumbent product
face — changing it would break the established identity). The canvas is a
deliberate surface, `#f4f6fa`, not a default white: it is tinted with the navy
hue so raised white cards read as raised. Both are identity decisions, not
accidents.

## Layout

- **Shell** — fixed 248px dark sidebar from `lg` up; below that a 270px slide-in
  drawer over a dismissible scrim. Sticky top bar with breadcrumb, command
  trigger (`⌘K`), notifications, theme/density, account menu. Content is capped
  at 1500px with responsive gutters (`16 / 24 / 32px`).
- **Page rhythm** — `space-y-5` between major blocks; page header, then summary
  metrics, then the working surface.
- **Metrics** — `grid gap-3` with 1 / 2 / 4 columns across breakpoints.
- **Cards** — `rounded-xl` (12px), 1px `line` border, white surface. Interior
  padding is 16–20px; card headers separate from body with a `line` border.
- **Tables** — full-bleed inside a card, 16px cell padding (`9px` vertical in
  compact density), `line-faint` row dividers, header in `surface-hover` with
  uppercase 11px labels. Horizontal scroll is contained, never page-level.
- **Forms** — label above control, 8px gap, controls full width; two-column
  grids collapse to one below `sm`.
- **Density** — `data-density="compact"` on `<html>` tightens table rows only;
  it must not shrink hit targets below 32px.

## Elevation & Depth

Depth is mostly drawn with borders, not shadows. The canvas is flat; cards are
separated by a 1px `line` and a barely-there `0 1px 2px rgba(23,25,20,0.04)`
shadow. Shadows escalate only with interaction:

- Resting card — hairline border + 1px ambient shadow.
- Hover card — `0 3px 14px rgba(23,25,20,0.07)`.
- Popover/menu — `shadow-lg` to `shadow-2xl` on `surface` with a `line` border.
- Modal — `ink/45` scrim with 2px blur, panel on `surface`, footer on
  `surface-muted`.
- Toast — `0 10px 30px rgba(23,25,20,0.14)`, bottom-right, `aria-live="polite"`.

The dark sidebar is the one intentionally deep plane; everything in the content
area stays close to the paper.

## Shapes

- 8px (`rounded-md`) — buttons, inputs, selects, nav rows, inline chips.
- 10px — icon tiles, small avatars.
- 12px (`rounded-xl`) — cards, tables' container, panels, tab groups.
- 16px (`rounded-2xl`) — modals and the auth capability card.
- Full pill — badges, status dots, count pills, the workspace switcher.

Geometry is rectangular and calm. No blob shapes, no skewed cards, no
asymmetric decorative borders. The only line accent is the 2px gold inset rail
on the active nav item.

## Components

**Buttons** — variants `primary` (ink), `brand` (navy), `secondary` (white +
border), `ghost` (transparent), `soft` (brand tint), `danger` (brick). Sizes
`sm` 32px, `md` 40px, `lg` 44px, `icon` 36px square. All share a 150ms
colour/shadow transition, a 2px `brand/40` focus ring offset from the canvas,
and a 1px press translate. Loading replaces the leading icon with a spinner and
disables the control.

**Cards & headers** — `Card` is the universal surface; `CardHeader` pairs a
14px title with an optional muted description and a right-aligned action or
`Badge`. Do not nest cards inside cards.

**StatCard** — label, 26px tabular value, optional delta chip, hint, icon tile
and an inline sparkline. Used for the top-of-page metrics; not for arbitrary
content.

**Badges** — pill, `{gray|brand|emerald|amber|blue|indigo|violet|rose}` tones,
11px medium text with a 6px dot. `StatusBadge` maps domain status to tone and
label; always render the label, never colour alone.

**Inputs** — 38px tall, 8px radius, 1px `line`, `muted` placeholder, brand
border + `brand/15` ring on focus, `surface-sunken` when disabled. Labels 12px
medium `ink-soft`; errors replace the hint in rose and add `aria-invalid`.
Below 640px fields render their text at 16px so iOS does not zoom on focus —
height, radius and colour are unchanged.

**Tables** — `Table` / `THead` / `TH` / `TD` / `TR` primitives. Left-align text,
right-align money and quantities with `.num`. Actions live in the last cell and
collapse into a menu below `sm`. Empty and loading states occupy the body, never
the whole page.

**Tabs** — segmented control on a `surface-sunken` rail; active tab is a white
chip with a ring. Counts render as a small pill. Arrow keys move selection.

**Modal** — bottom-sheet on mobile, centred dialog from `sm`; `Esc` closes,
body scroll locks, focus is trapped and restored, footer actions right-aligned.
Size `sm|md|lg|xl`. Destructive confirmation states the consequence in plain
language.

**Tables (interaction)** — a row with a click action is also a tab stop and
activates with Enter/Space; nested buttons stop propagation. Keep the row's
primary text as the readable label.

**Navigation** — grouped sidebar links in `sidebar-muted`, 12.5px medium, 16px
icons. Active row: `sidebar-active`, white label, gold icon, 2px inset gold
rail, `aria-current="page"`. Group labels are 11px uppercase `sidebar-group`.
Workspace switcher and account block sit at the top and bottom of the rail.

**Charts** — hand-built SVG: area, bar, donut, sparkline, progress. Series use
`chart-1…6`; grids use `line`; axis labels use `muted`; tooltips sit on
`surface` with a `line` border. No chart libraries, no gradients except the area
fill under its stroke.

## Do's and Don'ts

**Do**

- Reach for a semantic token (`bg-surface`, `text-muted`, `border-line`) before
  any hex value; if a colour is missing, add a token, don't inline it.
- Keep one primary action per view, in `PageHeader` actions or the card header.
- Use `.num` on every money, quantity and percentage; right-align in tables.
- Show status with text plus tone, and confirm irreversible actions with the
  consequence spelled out.
- Let tables scroll horizontally inside their card on narrow screens and keep
  the page itself from scrolling sideways.
- Respect `prefers-reduced-motion` — it is handled globally, so never rely on an
  animation to convey meaning.
- Test a screen in all four themes before calling it done.

**Don't**

- Don't add eyebrow/kicker labels above page titles, or decorative gradient
  blobs, or fabricated metrics and testimonials.
- Don't use `lime` for text, large fills, or anything that isn't a signal.
- Don't introduce a second accent hue, a new chart palette, or a gradient brand
  surface.
- Don't stack cards, or put a card inside a modal body just to get padding.
- Don't use `muted` for decision-critical text or rely on colour alone for
  state.
- Don't bypass `ui.tsx` primitives with one-off buttons, inputs or tables —
  extend the primitive instead.
- Don't hard-code Chinese yuan, dollar or percentage formatting in components;
  use the currency helpers.
