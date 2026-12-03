"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { api, query } from "@/lib/api";
import { errorMessage, useApi, useDebounced } from "@/lib/hooks";
import type { Memo } from "@/lib/types";
import { currency, date } from "@/lib/format";
import { MemoModal } from "@/components/MemoModal";
import { Icon } from "@/components/icons";
import { useAuth } from "@/components/AuthProvider";
import {
  Badge,
  Button,
  Card,
  ConfirmModal,
  EmptyState,
  ErrorState,
  Input,
  PageHeader,
  SearchInput,
  Select,
  StatusBadge,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  cn,
  useToast,
} from "@/components/ui";

type PendingAction = { type: "confirm" | "cancel" | "delete" | "invoice"; memo: Memo };

const actionCopy: Record<
  PendingAction["type"],
  { title: string; description: (memo: Memo) => string; label: string; tone: "danger" | "primary" }
> = {
  confirm: {
    title: "Confirm this memo?",
    description: (memo) =>
      `${memo.memoNumber} becomes confirmed and can generate a sales invoice. Confirming alone does not move stock.`,
    label: "Confirm memo",
    tone: "primary",
  },
  cancel: {
    title: "Cancel this memo?",
    description: (memo) => `${memo.memoNumber} will be marked cancelled. A cancelled memo cannot be invoiced.`,
    label: "Cancel memo",
    tone: "danger",
  },
  delete: {
    title: "Delete this memo?",
    description: (memo) => `${memo.memoNumber} is a draft and will be removed permanently.`,
    label: "Delete memo",
    tone: "danger",
  },
  invoice: {
    title: "Generate a sales invoice?",
    description: (memo) =>
      `This creates a confirmed order at ${memo.memoNumber}'s prices. Stock, FIFO cost and the invoice all come from the normal order flow.`,
    label: "Generate invoice",
    tone: "primary",
  },
};

export default function MemosPage() {
  const { push } = useToast();
  const { session } = useAuth();
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [formOpen, setFormOpen] = useState(false);
  const [editing, setEditing] = useState<Memo | null>(null);
  const [action, setAction] = useState<PendingAction | null>(null);
  const [actionBusy, setActionBusy] = useState(false);
  const debouncedSearch = useDebounced(search);
  const currencyCode = session?.user.currencyCode ?? "USD";

  const memos = useApi<Memo[]>(
    `/api/v1/memos${query({ search: debouncedSearch, status, from, to })}`,
  );

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    if (params.get("status")) setStatus(params.get("status") ?? "");
    if (params.get("new") === "1") setFormOpen(true);
  }, []);

  const rows = memos.data ?? [];
  const stats = [
    { label: "All memos", value: rows.length, hint: "In the current filter" },
    { label: "Draft", value: rows.filter((m) => m.status === "Draft").length, hint: "Editable offers" },
    { label: "Confirmed", value: rows.filter((m) => m.status === "Confirmed").length, hint: "Ready to invoice" },
    { label: "Invoiced", value: rows.filter((m) => m.generatedOrderId).length, hint: "Generated orders" },
  ];

  async function runAction() {
    if (!action) return;
    setActionBusy(true);
    try {
      if (action.type === "confirm" || action.type === "cancel") {
        await api(`/api/v1/memos/${action.memo.id}/status`, {
          method: "POST",
          body: { status: action.type === "confirm" ? "Confirmed" : "Cancelled" },
        });
        push({ title: action.type === "confirm" ? "Memo confirmed" : "Memo cancelled" });
      } else if (action.type === "delete") {
        await api(`/api/v1/memos/${action.memo.id}`, { method: "DELETE" });
        push({ title: "Memo deleted" });
      } else {
        const invoiced = await api<Memo>(`/api/v1/memos/${action.memo.id}/invoice`, { method: "POST" });
        push({
          title: "Sales invoice generated",
          description: invoiced.generatedOrderNumber
            ? `${invoiced.generatedOrderNumber} is confirmed with stock and an invoice.`
            : undefined,
        });
      }
      await memos.reload();
      setAction(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not update the memo", description: errorMessage(cause) });
    } finally {
      setActionBusy(false);
    }
  }

  return (
    <div className="space-y-5">
      <PageHeader
        title="Memos"
        description="Priced offers with a unique memo number. Confirm one to generate a real sales invoice, or print it as a PDF."
      >
        <Button
          variant="primary"
          icon="plus"
          onClick={() => {
            setEditing(null);
            setFormOpen(true);
          }}
        >
          New memo
        </Button>
      </PageHeader>

      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        {stats.map((stat) => (
          <Card key={stat.label} className="px-4 py-3.5">
            <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{stat.label}</p>
            <p className="num mt-1 text-xl font-semibold leading-none">{stat.value}</p>
            <p className="mt-1 text-[12px] text-muted">{stat.hint}</p>
          </Card>
        ))}
      </div>

      <Card>
        <div className="flex flex-col gap-3 border-b border-line p-3.5 lg:flex-row lg:items-center">
          <SearchInput
            value={search}
            onChange={setSearch}
            placeholder="Search memo number, customer or phone…"
            className="w-full lg:max-w-[320px]"
          />
          <div className="flex flex-1 flex-wrap items-center gap-2 lg:justify-end">
            <Select value={status} onChange={(event) => setStatus(event.target.value)} className="w-[150px]">
              <option value="">Any status</option>
              {["Draft", "Confirmed", "Cancelled"].map((value) => (
                <option key={value} value={value}>
                  {value}
                </option>
              ))}
            </Select>
            {(status || from || to) && (
              <Button
                variant="ghost"
                size="sm"
                icon="close"
                onClick={() => {
                  setStatus("");
                  setFrom("");
                  setTo("");
                }}
              >
                Clear
              </Button>
            )}
          </div>
        </div>
        <div className="flex flex-wrap items-center gap-2 border-b border-line bg-surface-hover px-3.5 py-2.5 text-[12px] text-muted">
          <span>Date range:</span>
          <Input
            type="date"
            value={from}
            onChange={(event) => setFrom(event.target.value)}
            className="h-8 w-[140px] text-xs"
            aria-label="From date"
          />
          <span>to</span>
          <Input
            type="date"
            value={to}
            onChange={(event) => setTo(event.target.value)}
            className="h-8 w-[140px] text-xs"
            aria-label="To date"
          />
        </div>

        {memos.loading ? (
          <TableSkeleton rows={7} columns={7} />
        ) : memos.error ? (
          <ErrorState message={memos.error.message} onRetry={memos.reload} />
        ) : rows.length === 0 ? (
          <EmptyState
            icon="receipt"
            title={search || status ? "No memos match your filters" : "No memos yet"}
            description="Create a memo to price an offer for a customer before turning it into an invoice."
            action={
              !search && !status ? (
                <Button
                  variant="primary"
                  size="sm"
                  icon="plus"
                  onClick={() => {
                    setEditing(null);
                    setFormOpen(true);
                  }}
                >
                  New memo
                </Button>
              ) : undefined
            }
          />
        ) : (
          <Table className="min-w-[900px]">
            <THead>
              <tr>
                <TH>Memo</TH>
                <TH>Customer</TH>
                <TH>Date</TH>
                <TH align="right">Items</TH>
                <TH align="right">Total</TH>
                <TH>Status</TH>
                <TH align="right">Actions</TH>
              </tr>
            </THead>
            <tbody>
              {rows.map((memo) => (
                <TR key={memo.id} className={cn(memo.status === "Cancelled" && "opacity-70")}>
                  <TD>
                    <p className="font-mono text-[12px] font-medium text-ink">{memo.memoNumber}</p>
                    {memo.generatedOrderId ? (
                      <Link
                        href={`/orders/${memo.generatedOrderId}`}
                        className="mt-0.5 inline-flex items-center gap-1 text-[12px] font-medium text-brand hover:underline"
                      >
                        {memo.generatedOrderNumber ?? "Order"} <Icon name="external" size={9} />
                      </Link>
                    ) : (
                      <p className="mt-0.5 text-[12px] text-muted">No order generated</p>
                    )}
                  </TD>
                  <TD>
                    <p className="max-w-[190px] truncate text-[12px] font-medium text-ink">{memo.customerName}</p>
                    <p className="max-w-[190px] truncate text-[12px] text-muted">
                      {memo.customerPhone ?? memo.customerEmail ?? "—"}
                    </p>
                  </TD>
                  <TD className="whitespace-nowrap text-[12px] text-muted">{date(memo.dateUtc)}</TD>
                  <TD align="right" className="num text-[12px] text-ink-soft">
                    {memo.items.reduce((sum, item) => sum + item.quantity, 0)}
                  </TD>
                  <TD align="right" className="num text-[12.5px] font-medium">
                    {currency(memo.total, currencyCode)}
                  </TD>
                  <TD>
                    <StatusBadge status={memo.status} />
                  </TD>
                  <TD align="right">
                    <div className="flex justify-end gap-0.5">
                      {memo.status === "Draft" && (
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="edit"
                          aria-label={`Edit ${memo.memoNumber}`}
                          title="Edit draft"
                          onClick={() => {
                            setEditing(memo);
                            setFormOpen(true);
                          }}
                        />
                      )}
                      {memo.status === "Draft" && (
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="check"
                          aria-label={`Confirm ${memo.memoNumber}`}
                          title="Confirm memo"
                          onClick={() => setAction({ type: "confirm", memo })}
                        />
                      )}
                      {memo.status === "Confirmed" && !memo.generatedOrderId && (
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="receipt"
                          aria-label={`Generate invoice for ${memo.memoNumber}`}
                          title="Generate sales invoice"
                          onClick={() => setAction({ type: "invoice", memo })}
                        />
                      )}
                      {memo.status !== "Cancelled" && !memo.generatedOrderId && (
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="close"
                          aria-label={`Cancel ${memo.memoNumber}`}
                          title="Cancel memo"
                          onClick={() => setAction({ type: "cancel", memo })}
                        />
                      )}
                      <Link href={`/memos/${memo.id}/print`} aria-label={`Print ${memo.memoNumber}`} title="Print / PDF">
                        <Button variant="ghost" size="icon" icon="printer" />
                      </Link>
                      {memo.status === "Draft" && (
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="trash"
                          aria-label={`Delete ${memo.memoNumber}`}
                          title="Delete draft"
                          className="hover:bg-rose-50 hover:text-rose-700"
                          onClick={() => setAction({ type: "delete", memo })}
                        />
                      )}
                    </div>
                  </TD>
                </TR>
              ))}
            </tbody>
          </Table>
        )}
      </Card>

      <div className="flex flex-wrap items-center gap-4 text-[12px] text-muted">
        <Badge tone="zinc">Drafts and cancelled memos never move stock</Badge>
        <span className="flex items-center gap-1.5">
          <Icon name="shield" size={11} /> Generating an invoice creates a confirmed order and issues the invoice
        </span>
      </div>

      <MemoModal
        open={formOpen}
        memo={editing}
        onClose={() => setFormOpen(false)}
        onSaved={() => {
          setFormOpen(false);
          void memos.reload();
        }}
      />

      <ConfirmModal
        open={Boolean(action)}
        onClose={() => setAction(null)}
        onConfirm={runAction}
        title={action ? actionCopy[action.type].title : ""}
        description={action ? actionCopy[action.type].description(action.memo) : undefined}
        confirmLabel={action ? actionCopy[action.type].label : "Confirm"}
        tone={action ? actionCopy[action.type].tone : "primary"}
        loading={actionBusy}
      />
    </div>
  );
}
