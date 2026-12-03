"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useApi } from "@/lib/hooks";
import type { CompanySettings, Memo } from "@/lib/types";
import { currency, date } from "@/lib/format";
import { Icon } from "@/components/icons";
import { Badge, Button, Card, ErrorState, Skeleton } from "@/components/ui";

export default function MemoPrintPage() {
  const params = useParams<{ id: string }>();
  const memo = useApi<Memo>(`/api/v1/memos/${params.id}`);
  const company = useApi<CompanySettings>("/api/v1/settings/company");

  if (memo.loading) {
    return (
      <div className="mx-auto max-w-3xl space-y-4">
        <Skeleton className="h-8 w-44" />
        <Skeleton className="h-[640px] rounded-xl" />
      </div>
    );
  }

  if (memo.error || !memo.data) {
    return (
      <Card className="mx-auto max-w-3xl">
        <ErrorState message={memo.error?.message ?? "Memo not found."} onRetry={memo.reload} />
      </Card>
    );
  }

  const data = memo.data;
  const currencyCode = company.data?.currencyCode ?? "USD";

  return (
    <div className="mx-auto max-w-3xl space-y-5">
      <div className="no-print flex flex-wrap items-center justify-between gap-3">
        <Link
          href="/memos"
          className="inline-flex items-center gap-1 text-xs font-medium text-muted transition-colors hover:text-ink"
        >
          <Icon name="chevronLeft" size={14} /> Back to memos
        </Link>
        <div className="flex items-center gap-2">
          <Badge tone={data.status === "Confirmed" ? "blue" : data.status === "Cancelled" ? "rose" : "zinc"}>{data.status}</Badge>
          <Button variant="primary" icon="printer" onClick={() => window.print()}>
            Print / Save PDF
          </Button>
        </div>
      </div>

      <Card className="overflow-hidden border-line bg-white p-8 sm:p-10 print:border-0 print:shadow-none">
        <div className="flex flex-wrap items-start justify-between gap-6 border-b border-line pb-6">
          <div>
            <p className="text-[11px] font-semibold uppercase tracking-[0.14em] text-brand">Sales Memo</p>
            <h1 className="mt-1 font-mono text-2xl font-semibold tracking-tight text-ink">{data.memoNumber}</h1>
            <p className="mt-1 text-xs text-muted">Issued {date(data.dateUtc)}</p>
          </div>
          <div className="text-left sm:text-right">
            <p className="text-sm font-semibold text-ink">{company.data?.companyName ?? "Commerce Workspace"}</p>
            <p className="mt-0.5 text-xs text-muted">{company.data?.workspaceName ?? "Main Store"}</p>
            <div className="mt-2 inline-block">
              <Badge tone={data.status === "Confirmed" ? "blue" : data.status === "Cancelled" ? "rose" : "zinc"}>
                {data.status}
              </Badge>
            </div>
          </div>
        </div>

        <div className="mt-6 grid gap-6 sm:grid-cols-2">
          <div>
            <p className="text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">Prepared For</p>
            <p className="mt-1.5 text-sm font-medium text-ink">{data.customerName}</p>
            {data.customerPhone && <p className="text-xs text-muted">{data.customerPhone}</p>}
            {data.customerEmail && <p className="text-xs text-muted">{data.customerEmail}</p>}
          </div>
          <div className="space-y-1.5 text-xs sm:text-right">
            <div className="flex justify-between sm:justify-end sm:gap-6">
              <span className="text-muted">Memo date</span>
              <span className="font-medium text-ink">{date(data.dateUtc)}</span>
            </div>
            <div className="flex justify-between sm:justify-end sm:gap-6">
              <span className="text-muted">Currency</span>
              <span className="font-mono font-medium text-ink">{currencyCode}</span>
            </div>
            {data.generatedOrderNumber && (
              <div className="flex justify-between sm:justify-end sm:gap-6">
                <span className="text-muted">Sales order</span>
                <span className="font-mono font-medium text-ink">{data.generatedOrderNumber}</span>
              </div>
            )}
          </div>
        </div>

        <div className="mt-8 overflow-x-auto">
          <table className="w-full border-collapse text-left text-xs">
            <thead>
              <tr className="border-b border-line text-[11px] uppercase tracking-[0.08em] text-muted">
                <th className="py-2.5 pr-4 font-semibold">Item</th>
                <th className="py-2.5 px-3 text-right font-semibold">Qty</th>
                <th className="py-2.5 px-3 text-right font-semibold">Unit price</th>
                <th className="py-2.5 px-3 text-right font-semibold">Discount</th>
                <th className="py-2.5 pl-3 text-right font-semibold">Total</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-line-faint">
              {data.items.map((item) => (
                <tr key={item.id}>
                  <td className="py-3 pr-4">
                    <p className="font-medium text-ink">{item.productName}</p>
                    {item.sku && <p className="font-mono text-[11px] text-muted">{item.sku}</p>}
                  </td>
                  <td className="num py-3 px-3 text-right">{item.quantity}</td>
                  <td className="num py-3 px-3 text-right">{currency(item.unitPrice, currencyCode)}</td>
                  <td className="num py-3 px-3 text-right text-muted">
                    {item.discountAmount > 0 ? `−${currency(item.discountAmount, currencyCode)}` : "—"}
                  </td>
                  <td className="num py-3 pl-3 text-right font-medium text-ink">
                    {currency(item.lineTotal, currencyCode)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="mt-6 flex justify-end border-t border-line pt-5">
          <div className="w-full max-w-[280px] space-y-2 text-xs">
            <div className="flex justify-between">
              <span className="text-muted">Subtotal</span>
              <span className="num font-medium">{currency(data.subtotal, currencyCode)}</span>
            </div>
            {data.discountTotal > 0 && (
              <div className="flex justify-between">
                <span className="text-muted">Discount</span>
                <span className="num font-medium text-emerald-700">−{currency(data.discountTotal, currencyCode)}</span>
              </div>
            )}
            <div className="flex justify-between border-t border-line pt-2 text-sm">
              <span className="font-semibold text-ink">Total</span>
              <span className="num font-semibold text-ink">{currency(data.total, currencyCode)}</span>
            </div>
          </div>
        </div>

        {data.notes && (
          <div className="mt-8 border-t border-line pt-5">
            <p className="text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">Notes</p>
            <p className="mt-1.5 whitespace-pre-line text-xs leading-relaxed text-ink-soft">{data.notes}</p>
          </div>
        )}

        <p className="mt-8 border-t border-line pt-4 text-[12px] text-muted">
          This memo is a priced offer and is not a tax invoice. {data.status === "Confirmed"
            ? "A confirmed memo can be converted into a sales invoice."
            : data.status === "Cancelled"
              ? "This memo has been cancelled and is not valid for invoicing."
              : "Confirm this memo to generate a sales invoice."}
        </p>
      </Card>
    </div>
  );
}
