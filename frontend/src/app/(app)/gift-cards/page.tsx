"use client";

import { useEffect, useState } from "react";
import { api, query, type Paged } from "@/lib/api";
import { errorMessage, useApi, useDebounced } from "@/lib/hooks";
import type { CustomerListItem, GiftCard } from "@/lib/types";
import { currency, date, dateTime, number } from "@/lib/format";
import { Icon } from "@/components/icons";
import {
  Badge,
  Button,
  Card,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Modal,
  PageHeader,
  Pagination,
  SearchInput,
  Select,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  cn,
  useToast,
} from "@/components/ui";
import { ProgressBar } from "@/components/charts";

const statusTone = (status: string) =>
  status === "Active" ? "emerald" : status === "Exhausted" ? "amber" : "zinc";

/**
 * The stored-value face. Navy material with a gold foil edge — gold is the one
 * place the palette is allowed to be decorative, because it *means* money here.
 */
export function GiftCardFace({
  code,
  balance,
  initialBalance,
  status,
  customerName,
  expiresAtUtc,
  compact = false,
}: {
  code: string;
  balance: number;
  initialBalance: number;
  status: string;
  customerName?: string | null;
  expiresAtUtc?: string | null;
  compact?: boolean;
}) {
  const remaining = initialBalance > 0 ? Math.max(0, Math.min(100, (balance / initialBalance) * 100)) : 0;
  return (
    <div
      className="relative overflow-hidden rounded-2xl p-5 text-white shadow-[0_12px_32px_rgba(15,23,42,0.28)]"
      style={{
        backgroundImage:
          "linear-gradient(135deg, #16233d 0%, #1e3a8a 46%, #0c1526 100%)",
      }}
    >
      {/* gold foil sweep */}
      <div
        aria-hidden="true"
        className="pointer-events-none absolute -right-16 -top-20 h-52 w-52 rounded-full opacity-30 blur-2xl"
        style={{ background: "radial-gradient(circle, #e9c46a 0%, rgba(233,196,106,0) 70%)" }}
      />
      <div aria-hidden="true" className="pointer-events-none absolute inset-x-0 top-0 h-px bg-white/20" />

      <div className="relative flex items-start justify-between gap-3">
        <div>
          <p className="text-[10px] font-semibold uppercase tracking-[0.18em] text-white/60">
            Commerce gift card
          </p>
          <p className="mt-2 font-mono text-[15px] font-semibold tracking-[0.16em] text-gold">{code}</p>
        </div>
        <span
          className={cn(
            "rounded-full border px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wider",
            status === "Active"
              ? "border-emerald-300/40 bg-emerald-400/15 text-emerald-200"
              : status === "Exhausted"
                ? "border-amber-300/40 bg-amber-400/15 text-amber-200"
                : "border-white/25 bg-white/10 text-white/70",
          )}
        >
          {status}
        </span>
      </div>

      <div className="relative mt-5 flex items-end justify-between gap-4">
        <div className="min-w-0">
          <p className="text-[10px] uppercase tracking-[0.14em] text-white/50">Balance</p>
          <p className="num mt-1 text-[26px] font-semibold leading-none tracking-tight">
            {currency(balance)}
          </p>
          <p className="mt-1.5 text-[11px] text-white/55">
            of {currency(initialBalance)} issued
          </p>
        </div>
        {!compact && (
          <div className="min-w-0 text-right">
            <p className="truncate text-[11px] text-white/70">{customerName ?? "Any customer"}</p>
            <p className="mt-0.5 text-[11px] text-white/50">
              {expiresAtUtc ? `Expires ${date(expiresAtUtc)}` : "No expiry"}
            </p>
          </div>
        )}
      </div>

      <div className="relative mt-4">
        <div className="h-1.5 w-full overflow-hidden rounded-full bg-white/15">
          <div
            className="h-full rounded-full transition-[width] duration-500"
            style={{ width: `${remaining}%`, background: "linear-gradient(90deg,#e9c46a,#f5e0a3)" }}
          />
        </div>
        <p className="mt-1.5 text-[10px] uppercase tracking-wider text-white/45">
          {remaining.toFixed(0)}% remaining
        </p>
      </div>
    </div>
  );
}

export default function GiftCardsPage() {
  const { push } = useToast();
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  const [detailId, setDetailId] = useState<string | null>(null);
  const debouncedSearch = useDebounced(search);

  useEffect(() => setPage(1), [debouncedSearch, status]);

  const cards = useApi<Paged<GiftCard>>(
    `/api/v1/gift-cards${query({ search: debouncedSearch, status, page, pageSize: 12 })}`,
  );
  const detail = useApi<GiftCard>(detailId ? `/api/v1/gift-cards/${detailId}` : null);
  const customers = useApi<CustomerListItem[]>("/api/v1/customers?pageSize=200");

  const [issueOpen, setIssueOpen] = useState(false);
  const [form, setForm] = useState({
    initialBalance: "",
    customerId: "",
    expiresAt: "",
    note: "",
  });
  const [busy, setBusy] = useState(false);

  const items = cards.data?.items ?? [];
  const outstanding = items.reduce((sum, card) => sum + card.balance, 0);
  const issuedValue = items.reduce((sum, card) => sum + card.initialBalance, 0);
  const activeCount = items.filter((card) => card.status === "Active").length;
  const redeemedValue = issuedValue - outstanding;

  async function issue() {
    const initialBalance = Number(form.initialBalance);
    if (!Number.isFinite(initialBalance) || initialBalance <= 0) {
      push({ tone: "error", title: "Enter an opening balance greater than zero" });
      return;
    }
    if (form.expiresAt && new Date(form.expiresAt) <= new Date()) {
      push({ tone: "error", title: "Expiry must be in the future" });
      return;
    }
    setBusy(true);
    try {
      const created = await api<GiftCard>("/api/v1/gift-cards", {
        method: "POST",
        body: {
          initialBalance,
          customerId: form.customerId || null,
          expiresAtUtc: form.expiresAt ? new Date(form.expiresAt).toISOString() : null,
          note: form.note.trim() || null,
        },
      });
      await cards.reload();
      push({ title: "Gift card issued", description: `Code ${created.code}` });
      setIssueOpen(false);
      setForm({ initialBalance: "", customerId: "", expiresAt: "", note: "" });
      setDetailId(created.id);
    } catch (cause) {
      push({ tone: "error", title: "Could not issue gift card", description: errorMessage(cause) });
    } finally {
      setBusy(false);
    }
  }

  async function setStatusAction(card: GiftCard, next: "Active" | "Disabled") {
    try {
      await api(`/api/v1/gift-cards/${card.id}/status`, { method: "PUT", body: { status: next } });
      await Promise.all([cards.reload(), detailId === card.id ? detail.reload() : Promise.resolve()]);
      push({ title: next === "Active" ? "Gift card enabled" : "Gift card disabled" });
    } catch (cause) {
      push({ tone: "error", title: "Could not update gift card", description: errorMessage(cause) });
    }
  }

  const previewCustomer =
    customers.data?.find((customer) => customer.id === form.customerId)?.displayName ?? null;

  return (
    <div className="space-y-5">
      <PageHeader
        title="Gift cards"
        description="Stored-value cards are collected as a payment tender at checkout and draw down their own balance."
      >
        <Button variant="primary" icon="gift" onClick={() => setIssueOpen(true)}>
          Issue gift card
        </Button>
      </PageHeader>

      {/* Treasury strip — one panel, divided, so the balance reads as a ledger */}
      <Card className="overflow-hidden">
        <div className="grid divide-y divide-line sm:grid-cols-2 sm:divide-y-0 xl:grid-cols-4">
          <Metric
            label="Outstanding balance"
            value={currency(outstanding)}
            hint="Still redeemable across listed cards"
            accent="gold"
          />
          <Metric label="Issued value" value={currency(issuedValue)} hint={`${items.length} card(s) listed`} />
          <Metric
            label="Redeemed"
            value={currency(redeemedValue)}
            hint={issuedValue > 0 ? `${((redeemedValue / issuedValue) * 100).toFixed(0)}% of issued value` : "Nothing redeemed yet"}
          />
          <Metric label="Active cards" value={number(activeCount)} hint="Ready to spend" tone="text-emerald-700" />
        </div>
      </Card>

      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-3.5 lg:flex-row lg:items-center">
          <SearchInput
            value={search}
            onChange={setSearch}
            placeholder="Search code or note…"
            className="w-full lg:max-w-[280px]"
          />
          <div className="flex flex-1 items-center gap-2 lg:justify-end">
            <Select value={status} onChange={(event) => setStatus(event.target.value)} className="w-[160px]">
              <option value="">Any status</option>
              <option value="Active">Active</option>
              <option value="Disabled">Disabled</option>
              <option value="Exhausted">Exhausted</option>
            </Select>
          </div>
        </div>

        {cards.loading ? (
          <TableSkeleton rows={6} columns={6} />
        ) : cards.error ? (
          <ErrorState message={cards.error.message} onRetry={cards.reload} />
        ) : items.length === 0 ? (
          <EmptyState
            icon="gift"
            title="No gift cards yet"
            description="Issue a card to sell or gift stored value; it is redeemed automatically at checkout."
            action={
              <Button variant="primary" size="sm" icon="gift" onClick={() => setIssueOpen(true)}>
                Issue gift card
              </Button>
            }
          />
        ) : (
          <Table className="min-w-[860px]">
            <THead>
              <tr>
                <TH>Code</TH>
                <TH>Balance</TH>
                <TH align="right">Issued</TH>
                <TH>Customer</TH>
                <TH>Expires</TH>
                <TH>Status</TH>
                <TH align="right"></TH>
              </tr>
            </THead>
            <tbody>
              {items.map((card) => {
                const remaining = card.initialBalance > 0 ? (card.balance / card.initialBalance) * 100 : 0;
                return (
                  <TR key={card.id} onClick={() => setDetailId(card.id)}>
                    <TD>
                      <span className="inline-flex items-center rounded-md border border-gold/40 bg-gold-soft px-2 py-1 font-mono text-[11px] font-semibold tracking-wider text-ink">
                        {card.code}
                      </span>
                      {card.note && (
                        <p className="mt-1 max-w-[180px] truncate text-[12px] text-muted">{card.note}</p>
                      )}
                    </TD>
                    <TD>
                      <div className="w-[132px]">
                        <div className="flex items-baseline justify-between gap-2">
                          <span className="num text-[12.5px] font-semibold">{currency(card.balance)}</span>
                          <span className="num text-[11px] text-muted">of {currency(card.initialBalance)}</span>
                        </div>
                        <ProgressBar
                          value={remaining}
                          max={100}
                          tone={remaining > 50 ? "brand" : remaining > 0 ? "amber" : "zinc"}
                          className="mt-1.5"
                        />
                      </div>
                    </TD>
                    <TD align="right" className="num text-[12px]">
                      {date(card.createdAtUtc)}
                    </TD>
                    <TD className="max-w-[160px] truncate text-[12px] text-ink-soft">
                      {card.customerName ?? "Any customer"}
                    </TD>
                    <TD className="whitespace-nowrap text-[12px] text-muted">
                      {card.expiresAtUtc ? date(card.expiresAtUtc) : "Never"}
                    </TD>
                    <TD>
                      <Badge tone={statusTone(card.status)} dot>
                        {card.status}
                      </Badge>
                    </TD>
                    <TD align="right">
                      <div className="flex justify-end gap-1" onClick={(event) => event.stopPropagation()}>
                        <Button variant="ghost" size="sm" onClick={() => setDetailId(card.id)}>
                          View
                        </Button>
                        {card.status === "Active" ? (
                          <Button variant="ghost" size="sm" onClick={() => void setStatusAction(card, "Disabled")}>
                            Disable
                          </Button>
                        ) : card.status === "Disabled" ? (
                          <Button variant="ghost" size="sm" onClick={() => void setStatusAction(card, "Active")}>
                            Enable
                          </Button>
                        ) : null}
                      </div>
                    </TD>
                  </TR>
                );
              })}
            </tbody>
          </Table>
        )}

        {cards.data && !cards.loading && !cards.error && (
          <Pagination
            page={cards.data.page}
            totalPages={cards.data.totalPages}
            totalCount={cards.data.totalCount}
            pageSize={cards.data.pageSize}
            label="gift cards"
            onPage={setPage}
          />
        )}
      </Card>

      <Modal
        open={issueOpen}
        onClose={() => setIssueOpen(false)}
        title="Issue gift card"
        description="The code is generated for you and can be redeemed at checkout."
        size="lg"
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setIssueOpen(false)} disabled={busy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" icon="gift" loading={busy} onClick={() => void issue()}>
              Issue card
            </Button>
          </>
        }
      >
        <div className="grid gap-5 sm:grid-cols-[1fr_260px]">
          <div className="space-y-3">
            <div className="grid gap-3 sm:grid-cols-2">
              <Field label="Opening balance" required>
                <Input
                  type="number"
                  min="0.01"
                  step="0.01"
                  value={form.initialBalance}
                  onChange={(event) => setForm({ ...form, initialBalance: event.target.value })}
                  required
                />
              </Field>
              <Field label="Expires" hint="Leave blank for no expiry.">
                <Input
                  type="date"
                  value={form.expiresAt}
                  onChange={(event) => setForm({ ...form, expiresAt: event.target.value })}
                />
              </Field>
            </div>
            <Field label="Lock to a customer" hint="Optional — only this customer may redeem the card.">
              <Select
                value={form.customerId}
                onChange={(event) => setForm({ ...form, customerId: event.target.value })}
              >
                <option value="">Any customer</option>
                {(customers.data ?? []).map((customer) => (
                  <option key={customer.id} value={customer.id}>
                    {customer.displayName}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label="Note">
              <Input
                value={form.note}
                onChange={(event) => setForm({ ...form, note: event.target.value })}
                placeholder="Promotion, refund credit, staff benefit…"
              />
            </Field>
          </div>

          <div className="space-y-2">
            <p className="text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">Preview</p>
            <GiftCardFace
              code="GC-XXXX-XXXX-XXXX"
              balance={Number(form.initialBalance) || 0}
              initialBalance={Number(form.initialBalance) || 0}
              status="Active"
              customerName={previewCustomer}
              expiresAtUtc={form.expiresAt ? new Date(form.expiresAt).toISOString() : null}
              compact
            />
            <p className="text-[11px] leading-relaxed text-muted">
              The generated code replaces the placeholder once the card is issued.
            </p>
          </div>
        </div>
      </Modal>

      <Modal
        open={Boolean(detailId)}
        onClose={() => setDetailId(null)}
        title={detail.data?.code ?? "Gift card"}
        description={
          detail.data
            ? `${currency(detail.data.balance)} of ${currency(detail.data.initialBalance)} remaining`
            : undefined
        }
        size="lg"
        footer={
          detail.data ? (
            <>
              <Button variant="secondary" size="sm" onClick={() => setDetailId(null)}>
                Close
              </Button>
              {detail.data.status !== "Exhausted" && (
                <Button
                  variant={detail.data.status === "Active" ? "danger" : "primary"}
                  size="sm"
                  onClick={() =>
                    void setStatusAction(detail.data!, detail.data!.status === "Active" ? "Disabled" : "Active")
                  }
                >
                  {detail.data.status === "Active" ? "Disable card" : "Enable card"}
                </Button>
              )}
            </>
          ) : undefined
        }
      >
        {detail.loading || !detail.data ? (
          <div className="space-y-3">
            <div className="h-40 animate-pulse rounded-2xl bg-surface-sunken" />
            <div className="h-32 animate-pulse rounded-lg bg-surface-sunken" />
          </div>
        ) : (
          <div className="space-y-4">
            <GiftCardFace
              code={detail.data.code}
              balance={detail.data.balance}
              initialBalance={detail.data.initialBalance}
              status={detail.data.status}
              customerName={detail.data.customerName}
              expiresAtUtc={detail.data.expiresAtUtc}
            />

            <div>
              <p className="mb-2 text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">
                Movements
              </p>
              {detail.data.transactions.length === 0 ? (
                <p className="text-[12px] text-muted">No movements yet.</p>
              ) : (
                <Table className="min-w-[520px]">
                  <THead>
                    <tr>
                      <TH>When</TH>
                      <TH>Type</TH>
                      <TH>Reference</TH>
                      <TH align="right">Amount</TH>
                      <TH align="right">Balance</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {detail.data.transactions.map((tx) => (
                      <TR key={tx.id}>
                        <TD className="whitespace-nowrap text-[12px] text-muted">
                          {dateTime(tx.createdAtUtc)}
                        </TD>
                        <TD className="text-[12px] capitalize text-ink-soft">{tx.type}</TD>
                        <TD className="max-w-[180px] truncate text-[12px] text-muted">
                          {tx.note ?? tx.orderId?.slice(0, 8) ?? "—"}
                        </TD>
                        <TD
                          align="right"
                          className={cn(
                            "num text-[12.5px] font-medium",
                            tx.amount < 0 ? "text-rose-700" : "text-emerald-700",
                          )}
                        >
                          {tx.amount > 0 ? "+" : ""}
                          {currency(tx.amount)}
                        </TD>
                        <TD align="right" className="num text-[12px]">
                          {currency(tx.balanceAfter)}
                        </TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </div>
          </div>
        )}
      </Modal>

      <div className="flex items-center gap-2 text-[12px] text-muted">
        <Icon name="shield" size={11} />
        Gift cards are recorded as payments, so redeemed value shows up in finance and payment status.
      </div>
    </div>
  );
}

function Metric({
  label,
  value,
  hint,
  tone = "text-ink",
  accent = "plain",
}: {
  label: string;
  value: string;
  hint: string;
  tone?: string;
  accent?: "plain" | "gold";
}) {
  return (
    <div className="px-5 py-4 sm:border-l sm:border-line sm:first:border-l-0">
      <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{label}</p>
      <p
        className={cn(
          "num mt-1.5 text-[22px] font-semibold leading-none tracking-tight",
          accent === "gold" ? "text-gold-deep" : tone,
        )}
      >
        {value}
      </p>
      <p className="mt-1.5 truncate text-[12px] text-muted">{hint}</p>
    </div>
  );
}
