"use client";

import { useEffect, useMemo, useState } from "react";
import { api, type Paged } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type { CustomerListItem, Memo, MemoInput, StockRow } from "@/lib/types";
import { currency } from "@/lib/format";
import { Icon } from "@/components/icons";
import { useAuth } from "@/components/AuthProvider";
import { Button, Field, Input, Modal, Select, Textarea, useToast } from "@/components/ui";

type Line = {
  key: number;
  variantId: string;
  productName: string;
  sku: string;
  quantity: string;
  unitPrice: string;
  discount: string;
};

let lineKey = 1;

function emptyLine(): Line {
  return {
    key: (lineKey += 1),
    variantId: "",
    productName: "",
    sku: "",
    quantity: "1",
    unitPrice: "0",
    discount: "0",
  };
}

export function MemoModal({
  open,
  memo,
  onClose,
  onSaved,
}: {
  open: boolean;
  memo: Memo | null;
  onClose: () => void;
  onSaved: (memo: Memo) => void;
}) {
  const { push } = useToast();
  const { session } = useAuth();
  const [mode, setMode] = useState<"existing" | "walkin">("walkin");
  const [customerId, setCustomerId] = useState("");
  const [customerName, setCustomerName] = useState("");
  const [customerPhone, setCustomerPhone] = useState("");
  const [customerEmail, setCustomerEmail] = useState("");
  const [memoDate, setMemoDate] = useState("");
  const [notes, setNotes] = useState("");
  const [lines, setLines] = useState<Line[]>([emptyLine()]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const customers = useApi<Paged<CustomerListItem>>(open ? "/api/v1/customers?pageSize=200" : null);
  const stock = useApi<Paged<StockRow>>(open ? "/api/v1/inventory/stock?pageSize=200" : null);

  const variants = useMemo(() => {
    const map = new Map<string, StockRow>();
    (stock.data?.items ?? []).forEach((row) => {
      if (!map.has(row.variantId)) map.set(row.variantId, row);
    });
    return [...map.values()];
  }, [stock.data]);

  useEffect(() => {
    if (!open) return;
    setError(null);
    if (memo) {
      setMode(memo.customerId ? "existing" : "walkin");
      setCustomerId(memo.customerId ?? "");
      setCustomerName(memo.customerName);
      setCustomerPhone(memo.customerPhone ?? "");
      setCustomerEmail(memo.customerEmail ?? "");
      setMemoDate(memo.dateUtc.slice(0, 10));
      setNotes(memo.notes ?? "");
      setLines(
        memo.items.length > 0
          ? memo.items.map((item) => ({
              key: (lineKey += 1),
              variantId: item.variantId ?? "",
              productName: item.productName,
              sku: item.sku,
              quantity: String(item.quantity),
              unitPrice: String(item.unitPrice),
              discount: String(item.discountAmount),
            }))
          : [emptyLine()],
      );
    } else {
      setMode("walkin");
      setCustomerId("");
      setCustomerName("");
      setCustomerPhone("");
      setCustomerEmail("");
      setMemoDate(new Date().toISOString().slice(0, 10));
      setNotes("");
      setLines([emptyLine()]);
    }
  }, [open, memo]);

  const currencyCode = session?.user.currencyCode ?? "USD";

  const subtotal = lines.reduce((sum, line) => sum + (Number(line.quantity) || 0) * (Number(line.unitPrice) || 0), 0);
  const discountTotal = lines.reduce((sum, line) => {
    const gross = (Number(line.quantity) || 0) * (Number(line.unitPrice) || 0);
    return sum + Math.max(0, Math.min(Number(line.discount) || 0, gross));
  }, 0);
  const total = Math.max(0, subtotal - discountTotal);

  function updateLine(key: number, patch: Partial<Line>) {
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)));
  }

  function pickVariant(key: number, variantId: string) {
    if (!variantId) {
      updateLine(key, { variantId: "", productName: "", sku: "" });
      return;
    }
    const variant = variants.find((item) => item.variantId === variantId);
    updateLine(key, {
      variantId,
      productName: variant ? `${variant.productName} · ${variant.variantName}` : "",
      sku: variant?.sku ?? "",
      unitPrice: String(variant?.price ?? 0),
    });
  }

  function pickCustomer(id: string) {
    setCustomerId(id);
    const customer = (customers.data?.items ?? []).find((item) => item.id === id);
    if (customer) {
      setCustomerName(customer.displayName);
      setCustomerPhone(customer.phone ?? "");
      setCustomerEmail(customer.email ?? "");
    }
  }

  async function save() {
    setError(null);
    if (!customerName.trim()) {
      setError("Choose a customer or enter a walk-in customer name.");
      return;
    }
    const payloadLines = lines
      .filter((line) => Number(line.quantity) > 0 && (line.variantId || line.productName.trim()))
      .map((line) => ({
        variantId: line.variantId || null,
        productName: line.productName.trim(),
        sku: line.sku.trim() || null,
        quantity: Math.max(1, Math.floor(Number(line.quantity) || 1)),
        unitPrice: Math.max(0, Number(line.unitPrice) || 0),
        discountAmount: Math.max(0, Number(line.discount) || 0),
      }));
    if (payloadLines.length === 0) {
      setError("Add at least one product line with a quantity and a product name.");
      return;
    }

    const body: MemoInput = {
      customerId: mode === "existing" && customerId ? customerId : null,
      customerName: customerName.trim(),
      customerPhone: customerPhone.trim() || null,
      customerEmail: customerEmail.trim() || null,
      dateUtc: memoDate ? new Date(`${memoDate}T12:00:00`).toISOString() : null,
      notes: notes.trim() || null,
      lines: payloadLines,
    };

    setBusy(true);
    try {
      const saved = await api<Memo>(memo ? `/api/v1/memos/${memo.id}` : "/api/v1/memos", {
        method: memo ? "PUT" : "POST",
        body,
      });
      push({ title: memo ? "Memo updated" : "Memo created", description: `${saved.memoNumber} · ${currency(saved.total, currencyCode)}` });
      onSaved(saved);
    } catch (cause) {
      setError(errorMessage(cause));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={memo ? `Edit ${memo.memoNumber}` : "New memo"}
      description="A memo is a priced offer. Confirming it lets you generate a real sales invoice; drafts never move stock."
      size="xl"
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="primary" size="sm" onClick={save} loading={busy}>
            {memo ? "Save memo" : `Create memo · ${currency(total, currencyCode)}`}
          </Button>
        </>
      }
    >
      <div className="space-y-5">
        {error && (
          <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-[12px] text-rose-700">{error}</p>
        )}

        <div>
          <div className="mb-2 flex items-center justify-between">
            <p className="text-xs font-semibold text-ink">Customer</p>
            <div className="flex rounded-lg border border-line bg-surface-sunken p-0.5">
              {(["existing", "walkin"] as const).map((value) => (
                <button
                  key={value}
                  type="button"
                  onClick={() => {
                    setMode(value);
                    if (value === "walkin") {
                      setCustomerId("");
                      setCustomerName("");
                      setCustomerPhone("");
                      setCustomerEmail("");
                    }
                  }}
                  aria-pressed={mode === value}
                  className={
                    mode === value
                      ? "rounded-md bg-surface px-2.5 py-1 text-[12px] font-medium text-ink shadow-sm"
                      : "rounded-md px-2.5 py-1 text-[12px] font-medium text-muted hover:text-ink-soft"
                  }
                >
                  {value === "existing" ? "Customer" : "Walk-in"}
                </button>
              ))}
            </div>
          </div>
          {mode === "existing" ? (
            <Select value={customerId} onChange={(event) => pickCustomer(event.target.value)}>
              <option value="">Select a customer…</option>
              {(customers.data?.items ?? []).map((customer) => (
                <option key={customer.id} value={customer.id}>
                  {customer.displayName}
                  {customer.phone ? ` · ${customer.phone}` : ""}
                </option>
              ))}
            </Select>
          ) : (
            <div className="grid gap-3 sm:grid-cols-3">
              <Field label="Name" required>
                <Input value={customerName} onChange={(event) => setCustomerName(event.target.value)} placeholder="Jane Cooper" />
              </Field>
              <Field label="Phone">
                <Input value={customerPhone} onChange={(event) => setCustomerPhone(event.target.value)} placeholder="+880…" />
              </Field>
              <Field label="Email">
                <Input type="email" value={customerEmail} onChange={(event) => setCustomerEmail(event.target.value)} placeholder="jane@example.com" />
              </Field>
            </div>
          )}
          {mode === "existing" && customerName && (
            <p className="mt-1.5 text-[12px] text-muted">
              {customerName}
              {customerPhone ? ` · ${customerPhone}` : ""}
            </p>
          )}
        </div>

        <div>
          <div className="mb-2 flex items-center justify-between">
            <p className="text-xs font-semibold text-ink">Products</p>
            <button
              type="button"
              onClick={() => setLines((current) => [...current, emptyLine()])}
              className="inline-flex items-center gap-1 text-[12px] font-medium text-brand hover:underline"
            >
              <Icon name="plus" size={12} /> Add line
            </button>
          </div>
          <div className="space-y-2">
            {lines.map((line) => {
              const gross = (Number(line.quantity) || 0) * (Number(line.unitPrice) || 0);
              const net = Math.max(0, gross - Math.max(0, Math.min(Number(line.discount) || 0, gross)));
              return (
                <div key={line.key} className="rounded-lg border border-line bg-surface-hover p-2.5">
                  <div className="flex flex-wrap items-end gap-2">
                    <div className="min-w-0 flex-1">
                      <label className="mb-1 block text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                        Product {line.variantId ? "" : "· custom"}
                      </label>
                      <Select value={line.variantId} onChange={(event) => pickVariant(line.key, event.target.value)}>
                        <option value="">Custom item…</option>
                        {variants.map((variant) => (
                          <option key={variant.variantId} value={variant.variantId}>
                            {variant.productName} · {variant.variantName} ({variant.sku})
                          </option>
                        ))}
                      </Select>
                    </div>
                    <div className="w-[88px]">
                      <label className="mb-1 block text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Qty</label>
                      <Input
                        type="number"
                        min="1"
                        step="1"
                        value={line.quantity}
                        onChange={(event) => updateLine(line.key, { quantity: event.target.value })}
                      />
                    </div>
                    <div className="w-[110px]">
                      <label className="mb-1 block text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Unit price</label>
                      <Input
                        type="number"
                        min="0"
                        step="0.01"
                        value={line.unitPrice}
                        onChange={(event) => updateLine(line.key, { unitPrice: event.target.value })}
                      />
                    </div>
                    <div className="w-[110px]">
                      <label className="mb-1 block text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Discount</label>
                      <Input
                        type="number"
                        min="0"
                        step="0.01"
                        value={line.discount}
                        onChange={(event) => updateLine(line.key, { discount: event.target.value })}
                      />
                    </div>
                    <div className="w-[110px] pb-2 text-right">
                      <p className="text-[11px] uppercase tracking-wide text-muted">Line total</p>
                      <p className="num text-[12px] font-medium">{currency(net, currencyCode)}</p>
                    </div>
                    <button
                      type="button"
                      aria-label="Remove line"
                      disabled={lines.length === 1}
                      onClick={() => setLines((current) => current.filter((item) => item.key !== line.key))}
                      className="mb-1 flex h-8 w-8 items-center justify-center rounded-md text-muted transition-colors hover:bg-rose-50 hover:text-rose-700 disabled:opacity-30"
                    >
                      <Icon name="trash" size={14} />
                    </button>
                  </div>
                  {!line.variantId && (
                    <div className="mt-2 grid gap-2 sm:grid-cols-[1fr_160px]">
                      <Input
                        value={line.productName}
                        onChange={(event) => updateLine(line.key, { productName: event.target.value })}
                        placeholder="Item description"
                      />
                      <Input
                        value={line.sku}
                        onChange={(event) => updateLine(line.key, { sku: event.target.value })}
                        placeholder="SKU (optional)"
                        className="font-mono text-xs"
                      />
                    </div>
                  )}
                </div>
              );
            })}
          </div>
          {variants.length === 0 && !stock.loading && (
            <p className="mt-2 text-[12px] text-muted">
              No catalog stock found — custom item lines still work.
            </p>
          )}
        </div>

        <div className="grid gap-3 sm:grid-cols-[1fr_190px]">
          <Field label="Memo date">
            <Input type="date" value={memoDate} onChange={(event) => setMemoDate(event.target.value)} />
          </Field>
          <div className="rounded-lg border border-line bg-surface-hover px-3 py-2 text-[12px]">
            <div className="flex justify-between text-muted">
              <span>Subtotal</span>
              <span className="num">{currency(subtotal, currencyCode)}</span>
            </div>
            <div className="mt-1 flex justify-between text-muted">
              <span>Discount</span>
              <span className="num">−{currency(discountTotal, currencyCode)}</span>
            </div>
            <div className="mt-1.5 flex justify-between border-t border-line pt-1.5 font-semibold text-ink">
              <span>Total</span>
              <span className="num">{currency(total, currencyCode)}</span>
            </div>
          </div>
        </div>

        <Field label="Notes">
          <Textarea
            value={notes}
            onChange={(event) => setNotes(event.target.value)}
            placeholder="Terms, delivery notes, validity…"
            className="min-h-[64px]"
          />
        </Field>
      </div>
    </Modal>
  );
}
