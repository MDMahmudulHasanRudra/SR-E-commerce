"use client";

import { useMemo, useState } from "react";
import { download } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type { PurchasingAnalytics } from "@/lib/types";
import { currency, number, percent } from "@/lib/format";
import { Icon } from "./icons";
import {
  Badge,
  Button,
  EmptyState,
  ErrorState,
  Field,
  Input,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  useToast,
} from "./ui";
import { ProgressBar } from "./charts";

const ageingTone = (index: number): "brand" | "amber" | "rose" =>
  index === 0 ? "brand" : index === 1 ? "amber" : "rose";

const isoDay = (offsetDays: number) => {
  const value = new Date();
  value.setDate(value.getDate() + offsetDays);
  return `${value.getFullYear()}-${String(value.getMonth() + 1).padStart(2, "0")}-${String(value.getDate()).padStart(2, "0")}`;
};

/** Supplier spend, delivery performance and payables ageing for a date range. */
export function PurchasingAnalyticsPanel() {
  const { push } = useToast();
  const [from, setFrom] = useState(isoDay(-30));
  const [to, setTo] = useState(isoDay(0));
  const [range, setRange] = useState({ from, to });

  const report = useApi<PurchasingAnalytics>(
    `/api/v1/reports/purchasing?from=${range.from}&to=${range.to}`,
  );

  const maxOutstanding = useMemo(
    () => Math.max(1, ...(report.data?.suppliers ?? []).map((row) => row.outstanding)),
    [report.data],
  );
  const maxAgeing = useMemo(
    () => Math.max(1, ...(report.data?.ageing ?? []).map((bucket) => bucket.amount)),
    [report.data],
  );

  function apply() {
    if (new Date(from) > new Date(to)) {
      push({ tone: "error", title: "The start date must be before the end date" });
      return;
    }
    setRange({ from, to });
  }

  function exportCsv() {
    download(`/api/v1/reports/purchasing/export?from=${range.from}&to=${range.to}`, "purchasing.csv").catch(
      (cause) => push({ tone: "error", title: "Export failed", description: errorMessage(cause) }),
    );
  }

  const summary = report.data?.summary;

  return (
    <div>
      <div className="flex flex-col gap-3 border-b border-line p-3.5 lg:flex-row lg:items-end">
        <Field label="From">
          <Input type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
        </Field>
        <Field label="To">
          <Input type="date" value={to} onChange={(event) => setTo(event.target.value)} />
        </Field>
        <div className="flex flex-wrap gap-2 pb-0.5">
          <Button variant="secondary" size="sm" onClick={apply}>
            Apply range
          </Button>
          <Button variant="ghost" size="sm" icon="download" onClick={exportCsv}>
            Export CSV
          </Button>
        </div>
        <p className="ml-auto pb-1 text-[12px] text-muted">
          {report.data ? `${report.data.suppliers.length} supplier(s) in range` : "Loading…"}
        </p>
      </div>

      {report.loading ? (
        <TableSkeleton rows={6} columns={8} />
      ) : report.error ? (
        <ErrorState message={report.error.message} onRetry={report.reload} />
      ) : !report.data || report.data.suppliers.length === 0 ? (
        <EmptyState
          icon="truck"
          title="No purchase orders in this range"
          description="Widen the dates, or receive goods against a purchase order to see delivery performance."
        />
      ) : (
        <>
          <div className="grid gap-3 border-b border-line p-4 sm:grid-cols-2 xl:grid-cols-4">
            <Metric label="Purchase orders" value={number(summary?.purchaseOrders ?? 0)} hint="Non-cancelled in range" />
            <Metric
              label="Ordered"
              value={currency(summary?.orderedTotal ?? 0)}
              hint={`${currency(summary?.receivedValue ?? 0)} received`}
            />
            <Metric
              label="Paid"
              value={currency(summary?.paidTotal ?? 0)}
              hint={`${currency(summary?.outstanding ?? 0)} outstanding`}
              tone={summary && summary.outstanding > 0 ? "text-amber-700" : "text-emerald-700"}
            />
            <Metric
              label="Fill rate"
              value={percent(summary?.fillRatePct ?? 0)}
              hint={
                summary?.averageLeadTimeDays != null
                  ? `${summary.averageLeadTimeDays} day avg. lead time`
                  : "No receipts in range"
              }
            />
          </div>

          <div className="grid gap-4 p-4 xl:grid-cols-[1.6fr_1fr]">
            <div className="min-w-0">
              <p className="mb-2 text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">
                By supplier
              </p>
              <div className="overflow-x-auto">
                <Table className="min-w-[860px]">
                  <THead>
                    <tr>
                      <TH>Supplier</TH>
                      <TH align="right">POs</TH>
                      <TH align="right">Ordered</TH>
                      <TH align="right">Received</TH>
                      <TH align="right">Paid</TH>
                      <TH>Outstanding</TH>
                      <TH align="right">Fill rate</TH>
                      <TH align="right">Lead time</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {report.data.suppliers.map((row) => (
                      <TR key={row.supplierId}>
                        <TD className="max-w-[200px] truncate text-[12.5px] font-medium text-ink">
                          {row.supplierName}
                        </TD>
                        <TD align="right" className="num text-[12px]">
                          {row.purchaseOrders}
                        </TD>
                        <TD align="right" className="num text-[12.5px] font-medium">
                          {currency(row.orderedTotal)}
                        </TD>
                        <TD align="right" className="num text-[12px] text-muted">
                          {currency(row.receivedValue)}
                        </TD>
                        <TD align="right" className="num text-[12px]">
                          {currency(row.paidTotal)}
                        </TD>
                        <TD>
                          <div className="w-[130px]">
                            <div className="flex items-center justify-between text-[12px]">
                              <span
                                className={
                                  row.outstanding > 0
                                    ? "num font-medium text-amber-700"
                                    : "num font-medium text-emerald-700"
                                }
                              >
                                {currency(row.outstanding)}
                              </span>
                              {row.lateDeliveries > 0 && (
                                <Badge tone="amber">{row.lateDeliveries} late</Badge>
                              )}
                            </div>
                            <ProgressBar
                              value={row.outstanding}
                              max={maxOutstanding}
                              tone={row.outstanding > 0 ? "amber" : "brand"}
                              className="mt-1.5"
                            />
                          </div>
                        </TD>
                        <TD align="right" className="num text-[12px]">
                          {percent(row.fillRatePct)}
                        </TD>
                        <TD align="right" className="num text-[12px] text-muted">
                          {row.averageLeadTimeDays != null ? `${row.averageLeadTimeDays} d` : "—"}
                        </TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              </div>
            </div>

            <div className="space-y-4">
              <div>
                <p className="mb-2 text-[11px] font-semibold uppercase tracking-[0.1em] text-muted">
                  Payables ageing
                </p>
                <div className="space-y-2.5 rounded-xl border border-line p-3.5">
                  {report.data.ageing.map((bucket, index) => (
                    <div key={bucket.bucket}>
                      <div className="flex items-center justify-between text-[12px]">
                        <span className="text-ink-soft">{bucket.bucket}</span>
                        <span className="num font-medium">
                          {currency(bucket.amount)}
                          {bucket.count > 0 && (
                            <span className="ml-1.5 text-muted">({bucket.count})</span>
                          )}
                        </span>
                      </div>
                      <ProgressBar
                        value={bucket.amount}
                        max={maxAgeing}
                        className="mt-1.5"
                        tone={ageingTone(index)}
                      />
                    </div>
                  ))}
                </div>
              </div>
              <div className="rounded-xl border border-dashed border-line-strong bg-surface-hover p-3.5 text-[12px] leading-relaxed text-muted">
                <span className="flex items-center gap-1.5 font-medium text-ink-soft">
                  <Icon name="info" size={13} className="text-brand" />
                  How these numbers are built
                </span>
                <p className="mt-1.5">
                  Fill rate is received ÷ ordered units. Lead time is the gap between the order date and the
                  first goods receipt. Ageing buckets outstanding balances by purchase-order age.
                </p>
              </div>
            </div>
          </div>
        </>
      )}
    </div>
  );
}

function Metric({
  label,
  value,
  hint,
  tone = "text-ink",
}: {
  label: string;
  value: string;
  hint: string;
  tone?: string;
}) {
  return (
    <div className="rounded-xl border border-line bg-surface-hover px-3.5 py-3">
      <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{label}</p>
      <p className={`num mt-1 font-semibold leading-none ${value.length > 12 ? "text-[17px]" : "text-xl"} ${tone}`}>
        {value}
      </p>
      <p className="mt-1 text-[12px] text-muted">{hint}</p>
    </div>
  );
}
