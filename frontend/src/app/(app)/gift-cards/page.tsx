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

const statusTone = (status: string) =>
  status === "Active" ? "emerald" : status === "Exhausted" ? "amber" : "zinc";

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

      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Cards on this page</p>
          <p className="num mt-1 text-xl font-semibold leading-none">{number(cards.data?.totalCount ?? 0)}</p>
          <p className="mt-1 text-[12px] text-muted">Matching the current filter</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Outstanding balance</p>
          <p className="num mt-1 text-xl font-semibold leading-none text-brand">
            {currency(outstanding)}
          </p>
          <p className="mt-1 text-[12px] text-muted">Still redeemable</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Issued value</p>
          <p className="num mt-1 text-xl font-semibold leading-none">{currency(issuedValue)}</p>
          <p className="mt-1 text-[12px] text-muted">Original balances</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Active</p>
          <p className="num mt-1 text-xl font-semibold leading-none text-emerald-700">{number(activeCount)}</p>
          <p className="mt-1 text-[12px] text-muted">Ready to spend</p>
        </Card>
      </div>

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
          <Table className="min-w-[820px]">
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
              {items.map((card) => (
                <TR key={card.id} onClick={() => setDetailId(card.id)}>
                  <TD>
                    <span className="rounded-md border border-line bg-surface-hover px-2 py-1 font-mono text-[11px] font-medium text-ink">
                      {card.code}
                    </span>
                    {card.note && (
                      <p className="mt-1 max-w-[180px] truncate text-[12px] text-muted">{card.note}</p>
                    )}
                  </TD>
                  <TD>
                    <p className="num text-[12.5px] font-medium">{currency(card.balance)}</p>
                    <p className="num mt-0.5 text-[12px] text-muted">of {currency(card.initialBalance)}</p>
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
              ))}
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
            <div className="h-16 animate-pulse rounded-lg bg-surface-sunken" />
            <div className="h-40 animate-pulse rounded-lg bg-surface-sunken" />
          </div>
        ) : (
          <div className="space-y-4">
            <div className="grid gap-3 sm:grid-cols-3">
              <div className="rounded-lg border border-line bg-surface-hover p-3">
                <p className="text-[11px] uppercase tracking-[0.08em] text-muted">Status</p>
                <div className="mt-1.5">
                  <Badge tone={statusTone(detail.data.status)} dot>
                    {detail.data.status}
                  </Badge>
                </div>
              </div>
              <div className="rounded-lg border border-line bg-surface-hover p-3">
                <p className="text-[11px] uppercase tracking-[0.08em] text-muted">Customer</p>
                <p className="mt-1.5 truncate text-[12.5px] font-medium text-ink">
                  {detail.data.customerName ?? "Any customer"}
                </p>
              </div>
              <div className="rounded-lg border border-line bg-surface-hover p-3">
                <p className="text-[11px] uppercase tracking-[0.08em] text-muted">Expires</p>
                <p className="mt-1.5 text-[12.5px] font-medium text-ink">
                  {detail.data.expiresAtUtc ? date(detail.data.expiresAtUtc) : "Never"}
                </p>
              </div>
            </div>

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
