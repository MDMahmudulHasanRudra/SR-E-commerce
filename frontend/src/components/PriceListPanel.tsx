"use client";

import { useState } from "react";
import { api, type Paged } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type { CustomerListItem, PriceListEntry, StockRow } from "@/lib/types";
import { currency } from "@/lib/format";
import { Icon } from "./icons";
import {
  Badge,
  Button,
  ConfirmModal,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Modal,
  SearchInput,
  Select,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  useToast,
} from "./ui";

type PriceForm = {
  mode: "customer" | "tag";
  customerId: string;
  tag: string;
  variantId: string;
  minQuantity: string;
  price: string;
  note: string;
};

const emptyPriceForm = (): PriceForm => ({
  mode: "customer",
  customerId: "",
  tag: "",
  variantId: "",
  minQuantity: "1",
  price: "",
  note: "",
});

/**
 * Customer and tag price lists, including volume tiers. The server picks the
 * deepest tier at or below the ordered quantity, so this panel only edits data.
 */
export function PriceListPanel() {
  const { push } = useToast();
  const entries = useApi<PriceListEntry[]>("/api/v1/price-lists");
  const customers = useApi<CustomerListItem[]>("/api/v1/customers?pageSize=200");
  const stock = useApi<Paged<StockRow>>("/api/v1/inventory/stock?pageSize=300");
  const [search, setSearch] = useState("");

  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<string | null>(null);
  const [form, setForm] = useState<PriceForm>(emptyPriceForm);
  const [busy, setBusy] = useState(false);
  const [deleting, setDeleting] = useState<PriceListEntry | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);

  const term = search.trim().toLowerCase();
  const visible = (entries.data ?? []).filter(
    (entry) =>
      !term ||
      entry.productName.toLowerCase().includes(term) ||
      entry.sku.toLowerCase().includes(term) ||
      (entry.customerName ?? "").toLowerCase().includes(term) ||
      (entry.tag ?? "").toLowerCase().includes(term),
  );

  const variants = stock.data?.items ?? [];

  function openForm(entry?: PriceListEntry) {
    if (entry) {
      setEditing(entry.id);
      setForm({
        mode: entry.customerId ? "customer" : "tag",
        customerId: entry.customerId ?? "",
        tag: entry.tag ?? "",
        variantId: entry.variantId,
        minQuantity: String(entry.minQuantity),
        price: String(entry.price),
        note: entry.note ?? "",
      });
    } else {
      setEditing(null);
      setForm(emptyPriceForm());
    }
    setOpen(true);
  }

  async function save() {
    const price = Number(form.price);
    const minQuantity = Math.max(1, Math.floor(Number(form.minQuantity) || 1));
    if (!form.variantId) {
      push({ tone: "error", title: "Choose a variant" });
      return;
    }
    if (form.mode === "customer" && !form.customerId) {
      push({ tone: "error", title: "Choose a customer" });
      return;
    }
    if (form.mode === "tag" && !form.tag.trim()) {
      push({ tone: "error", title: "Enter a customer tag" });
      return;
    }
    if (!Number.isFinite(price) || price < 0) {
      push({ tone: "error", title: "Enter a valid price" });
      return;
    }

    setBusy(true);
    try {
      await api(editing ? `/api/v1/price-lists/${editing}` : "/api/v1/price-lists", {
        method: editing ? "PUT" : "POST",
        body: {
          customerId: form.mode === "customer" ? form.customerId : null,
          tag: form.mode === "tag" ? form.tag.trim() : null,
          variantId: form.variantId,
          price,
          isActive: true,
          note: form.note.trim() || null,
          minQuantity,
        },
      });
      await entries.reload();
      push({ title: editing ? "Price updated" : "Price added" });
      setOpen(false);
    } catch (cause) {
      push({ tone: "error", title: "Could not save price", description: errorMessage(cause) });
    } finally {
      setBusy(false);
    }
  }

  async function remove() {
    if (!deleting) return;
    setDeleteBusy(true);
    try {
      await api(`/api/v1/price-lists/${deleting.id}`, { method: "DELETE" });
      await entries.reload();
      push({ title: "Price removed" });
      setDeleting(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not remove price", description: errorMessage(cause) });
    } finally {
      setDeleteBusy(false);
    }
  }

  return (
    <div>
      <div className="flex flex-col gap-3 border-b border-line p-3.5 lg:flex-row lg:items-center">
        <SearchInput
          value={search}
          onChange={setSearch}
          placeholder="Search product, SKU, customer or tag…"
          className="w-full lg:max-w-[300px]"
        />
        <div className="flex flex-1 items-center justify-between gap-2 lg:justify-end">
          <p className="text-[12px] text-muted">
            Deepest tier at or below the ordered quantity wins.
          </p>
          <Button variant="primary" size="sm" icon="plus" onClick={() => openForm()}>
            New price
          </Button>
        </div>
      </div>

      {entries.loading ? (
        <TableSkeleton rows={6} columns={6} />
      ) : entries.error ? (
        <ErrorState message={entries.error.message} onRetry={entries.reload} />
      ) : visible.length === 0 ? (
        <EmptyState
          icon="tag"
          title="No price list entries yet"
          description="Set a negotiated price for a customer or a customer tag, then add quantity breaks for wholesale."
          action={
            <Button variant="primary" size="sm" icon="plus" onClick={() => openForm()}>
              New price
            </Button>
          }
        />
      ) : (
        <Table className="min-w-[860px]">
          <THead>
            <tr>
              <TH>Variant</TH>
              <TH>Applies to</TH>
              <TH align="right">From qty</TH>
              <TH align="right">Price</TH>
              <TH align="right">List</TH>
              <TH>Note</TH>
              <TH align="right"></TH>
            </tr>
          </THead>
          <tbody>
            {visible.map((entry) => (
              <TR key={entry.id}>
                <TD>
                  <p className="truncate text-[12.5px] font-medium text-ink">{entry.productName}</p>
                  <p className="mt-0.5 font-mono text-[11px] text-muted">
                    {entry.sku} · {entry.variantName}
                  </p>
                </TD>
                <TD>
                  {entry.customerId ? (
                    <Badge tone="brand">{entry.customerName ?? "Customer"}</Badge>
                  ) : (
                    <Badge tone="violet">Tag: {entry.tag}</Badge>
                  )}
                </TD>
                <TD align="right" className="num text-[12px]">
                  {entry.minQuantity > 1 ? `${entry.minQuantity}+` : "Any"}
                </TD>
                <TD align="right" className="num text-[12.5px] font-medium">
                  {currency(entry.price)}
                  {!entry.isActive && <span className="ml-1 text-[11px] text-muted">inactive</span>}
                </TD>
                <TD align="right" className="num text-[12px] text-muted">
                  {currency(entry.listPrice)}
                </TD>
                <TD className="max-w-[160px] truncate text-[12px] text-muted">
                  {entry.note ?? "—"}
                </TD>
                <TD align="right">
                  <div className="flex justify-end gap-1">
                    <Button variant="ghost" size="sm" icon="edit" onClick={() => openForm(entry)}>
                      Edit
                    </Button>
                    <button
                      type="button"
                      aria-label="Delete price"
                      onClick={() => setDeleting(entry)}
                      className="flex h-8 w-8 items-center justify-center rounded-lg text-muted transition-colors hover:bg-rose-50 hover:text-rose-700"
                    >
                      <Icon name="trash" size={14} />
                    </button>
                  </div>
                </TD>
              </TR>
            ))}
          </tbody>
        </Table>
      )}

      <Modal
        open={open}
        onClose={() => setOpen(false)}
        title={editing ? "Edit price" : "New price list entry"}
        description="A customer-specific price beats a tag price; the deepest qualifying quantity break wins."
        size="lg"
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setOpen(false)} disabled={busy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" loading={busy} onClick={() => void save()}>
              {editing ? "Save changes" : "Add price"}
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Applies to">
              <Select
                value={form.mode}
                onChange={(event) => setForm({ ...form, mode: event.target.value as PriceForm["mode"] })}
                disabled={Boolean(editing)}
              >
                <option value="customer">One customer</option>
                <option value="tag">A customer tag</option>
              </Select>
            </Field>
            <Field label={form.mode === "customer" ? "Customer" : "Tag"} required>
              {form.mode === "customer" ? (
                <Select
                  value={form.customerId}
                  onChange={(event) => setForm({ ...form, customerId: event.target.value })}
                >
                  <option value="">Choose a customer…</option>
                  {(customers.data ?? []).map((customer) => (
                    <option key={customer.id} value={customer.id}>
                      {customer.displayName}
                    </option>
                  ))}
                </Select>
              ) : (
                <Input
                  value={form.tag}
                  onChange={(event) => setForm({ ...form, tag: event.target.value })}
                  placeholder="vip"
                  disabled={Boolean(editing)}
                />
              )}
            </Field>
          </div>

          <Field label="Variant" required>
            <Select
              value={form.variantId}
              onChange={(event) => setForm({ ...form, variantId: event.target.value })}
              disabled={Boolean(editing)}
            >
              <option value="">Choose a variant…</option>
              {variants.map((row) => (
                <option key={`${row.variantId}-${row.warehouseId}`} value={row.variantId}>
                  {row.productName} · {row.variantName} ({row.sku})
                </option>
              ))}
            </Select>
          </Field>

          <div className="grid gap-3 sm:grid-cols-2">
            <Field
              label="Minimum quantity"
              hint="1 applies to any quantity; 10 applies from 10 units up."
            >
              <Input
                type="number"
                min="1"
                value={form.minQuantity}
                onChange={(event) => setForm({ ...form, minQuantity: event.target.value })}
              />
            </Field>
            <Field label="Price" required>
              <Input
                type="number"
                min="0"
                step="0.01"
                value={form.price}
                onChange={(event) => setForm({ ...form, price: event.target.value })}
              />
            </Field>
          </div>

          <Field label="Note">
            <Input
              value={form.note}
              onChange={(event) => setForm({ ...form, note: event.target.value })}
              placeholder="Wholesale rate for this customer"
            />
          </Field>
        </div>
      </Modal>

      <ConfirmModal
        open={Boolean(deleting)}
        onClose={() => setDeleting(null)}
        onConfirm={() => void remove()}
        title="Remove this price?"
        description="Quotes and new orders fall back to the next applicable price (tag, then list price)."
        confirmLabel="Remove price"
        loading={deleteBusy}
      />
    </div>
  );
}
