"use client";

import Link from "next/link";
import { useMemo, useState } from "react";
import { query } from "@/lib/api";
import { useApi } from "@/lib/hooks";
import type { DashboardData } from "@/lib/types";
import { compactCurrency, currency, dateTime, number, percent, relative } from "@/lib/format";
import { AreaChart, CHART_COLORS, Donut, ProgressBar } from "@/components/charts";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  ErrorState,
  PageHeader,
  Skeleton,
  StatCard,
  StatusBadge,
  TD,
  TH,
  THead,
  TR,
  Table,
  cn,
} from "@/components/ui";
import { Icon } from "@/components/icons";
import { useAuth } from "@/components/AuthProvider";

const RANGE_OPTIONS = [7, 30, 90] as const;
type RangeDays = (typeof RANGE_OPTIONS)[number];

function isoDay(date: Date): string {
  const year = date.getFullYear();
  const month = String(date.getMonth() + 1).padStart(2, "0");
  const day = String(date.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

function deltaPercent(current: number, previous: number): number | undefined {
  if (previous <= 0) return current > 0 ? 100 : undefined;
  return ((current - previous) / previous) * 100;
}

export default function DashboardPage() {
  const { session } = useAuth();
  const [rangeDays, setRangeDays] = useState<RangeDays>(30);

  const range = useMemo(() => {
    const to = new Date();
    const from = new Date();
    from.setDate(from.getDate() - (rangeDays - 1));
    return { from: isoDay(from), to: isoDay(to) };
  }, [rangeDays]);

  const { data, loading, error, reload } = useApi<DashboardData>(
    `/api/v1/dashboard${query({ from: range.from, to: range.to })}`,
  );

  const hour = new Date().getHours();
  const greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
  const firstName = session?.user.fullName.split(" ")[0] ?? "there";

  const trend = data?.salesTrend ?? [];
  const trendRevenue = trend.reduce((sum, point) => sum + point.revenue, 0);
  const maxProduct = Math.max(...(data?.topProducts.map((product) => product.revenue) ?? [1]), 1);
  const revenueDelta = data ? deltaPercent(data.revenueInRange, data.revenuePreviousRange) : undefined;
  const ordersDelta = data ? deltaPercent(data.ordersInRange, data.ordersPreviousRange) : undefined;
  const aovDelta = data
    ? deltaPercent(data.averageOrderValueInRange, data.averageOrderValuePreviousRange)
    : undefined;

  const categoryData = useMemo(() => {
    const rows = data?.salesByCategory ?? [];
    const top = rows.slice(0, 5);
    const rest = rows.slice(5).reduce((sum, row) => sum + row.revenue, 0);
    const chartRows = rest > 0 ? [...top, { category: "Other", revenue: rest, units: 0, share: 0 }] : top;
    return chartRows.map((row, index) => ({
      label: row.category || "Uncategorized",
      value: row.revenue,
      color: CHART_COLORS[index % CHART_COLORS.length],
    }));
  }, [data]);

  if (error && !loading) {
    return (
      <>
        <PageHeader title="Dashboard" description="Live view of your workspace." />
        <Card className="mt-6">
          <ErrorState message={error.message} onRetry={reload} />
        </Card>
      </>
    );
  }

  return (
    <div className="space-y-6">
      <PageHeader
        title={`${greeting}, ${firstName}`}
        description={
          data
            ? `${session?.user.workspaceName ?? "Your workspace"} is tracking ${data.orders} orders and ${data.customers} customers.`
            : "Here is what is moving across your workspace."
        }
      >
        <span className="mr-1 hidden text-xs text-muted sm:inline">
          {new Date().toLocaleDateString("en-US", { weekday: "long", month: "long", day: "numeric" })}
        </span>
        <Link href="/reports">
          <Button variant="secondary" size="md" icon="chart">
            View reports
          </Button>
        </Link>
        <Link href="/orders?new=1">
          <Button variant="primary" size="md" icon="plus">
            New order
          </Button>
        </Link>
      </PageHeader>

      {loading || !data ? (
        <>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {Array.from({ length: 4 }).map((_, index) => (
              <Skeleton key={index} className="h-[142px] rounded-xl" />
            ))}
          </div>
          <div className="grid gap-4 xl:grid-cols-3">
            <Skeleton className="h-[360px] rounded-xl xl:col-span-2" />
            <Skeleton className="h-[360px] rounded-xl" />
          </div>
        </>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            <StatCard
              label={`Revenue · last ${rangeDays} days`}
              value={currency(data.revenueInRange, data.currencyCode)}
              delta={revenueDelta}
              deltaLabel={`vs ${currency(data.revenuePreviousRange, data.currencyCode)} previous ${rangeDays}`}
              icon="wallet"
              tone="brand"
              spark={data.salesTrend.slice(-14).map((point) => point.revenue)}
            />
            <StatCard
              label="Orders in range"
              value={number(data.ordersInRange)}
              delta={ordersDelta}
              deltaLabel={`${data.pendingOrders} awaiting confirmation`}
              icon="orders"
              tone="blue"
              spark={data.salesTrend.slice(-14).map((point) => point.orders)}
              sparkColor={CHART_COLORS[4]}
            />
            <StatCard
              label="Average order value"
              value={currency(data.averageOrderValueInRange, data.currencyCode)}
              delta={aovDelta}
              deltaLabel={`${currency(data.totalSales, data.currencyCode)} lifetime sales`}
              icon="chart"
              tone="violet"
            />
            <StatCard
              label="Low stock"
              value={number(data.lowStockCount)}
              hint={data.lowStockCount > 0 ? "Items at or below reorder point" : "All items above reorder point"}
              icon="alert"
              tone={data.lowStockCount > 0 ? "amber" : "zinc"}
              href="/inventory?lowStock=1"
            />
          </div>

          <div className="grid gap-4 xl:grid-cols-3">
            <Card className="xl:col-span-2">
              <div className="flex flex-wrap items-start justify-between gap-3 border-b border-line px-5 py-4">
                <div>
                  <h2 className="text-[13px] font-semibold tracking-tight">Sales performance</h2>
                  <p className="mt-0.5 text-xs text-muted">
                    Daily net revenue · {data.rangeFrom.slice(0, 10)} to {data.rangeTo.slice(0, 10)}
                  </p>
                </div>
                <div className="flex items-center gap-3">
                  <div className="text-right">
                    <p className="num text-[17px] font-semibold leading-none tracking-tight">
                      {currency(trendRevenue, data.currencyCode)}
                    </p>
                    <p className="mt-1 text-[12px] text-muted">last {rangeDays} days</p>
                  </div>
                  <div className="flex rounded-lg border border-line bg-surface-sunken p-0.5">
                    {RANGE_OPTIONS.map((value) => (
                      <button
                        key={value}
                        type="button"
                        onClick={() => setRangeDays(value)}
                        aria-pressed={rangeDays === value}
                        className={cn(
                          "rounded-md px-2 py-1 text-[12px] font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand/40",
                          rangeDays === value ? "bg-surface text-ink shadow-sm" : "text-muted hover:text-ink-soft",
                        )}
                      >
                        {value}d
                      </button>
                    ))}
                  </div>
                </div>
              </div>
              <div className="px-3 pb-3 pt-5">
                <AreaChart
                  data={trend.map((point) => ({ label: point.date, value: point.revenue }))}
                  height={272}
                  formatValue={(value) => compactCurrency(value, data.currencyCode)}
                />
              </div>
            </Card>

            <Card>
              <CardHeader
                title="Needs attention"
                description="Signals from inventory and order flow"
                action={<Badge tone="zinc">{data.alerts.length}</Badge>}
              />
              <div className="divide-y divide-line-faint">
                {data.alerts.length === 0 && (
                  <p className="px-5 py-8 text-center text-xs text-muted">Nothing needs attention right now.</p>
                )}
                {data.alerts.map((alert) => (
                  <Link
                    key={alert.title}
                    href={alert.action ?? "/dashboard"}
                    className="group flex items-start gap-3 px-5 py-3.5 transition-colors hover:bg-surface-hover"
                  >
                    <span
                      className={`mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-lg ${
                        alert.level === "warning" ? "bg-amber-50 text-amber-700" : "bg-sky-50 text-sky-700"
                      }`}
                    >
                      <Icon name={alert.level === "warning" ? "alert" : "sparkle"} size={14} />
                    </span>
                    <span className="min-w-0 flex-1">
                      <span className="block text-[12px] font-medium leading-snug text-ink">{alert.title}</span>
                      {alert.detail && (
                        <span className="mt-0.5 block text-[12px] leading-relaxed text-muted">{alert.detail}</span>
                      )}
                    </span>
                    <Icon
                      name="chevronRight"
                      size={14}
                      className="mt-1 shrink-0 text-muted transition-transform group-hover:translate-x-0.5"
                    />
                  </Link>
                ))}
              </div>
            </Card>
          </div>

          <div className="grid gap-4 xl:grid-cols-3">
            <Card>
              <CardHeader
                title="Sales by category"
                description={`Revenue mix for the selected ${rangeDays} days`}
                action={<Badge tone="zinc">{data.salesByCategory.length}</Badge>}
              />
              <div className="px-5 py-4">
                {categoryData.length === 0 ? (
                  <p className="py-10 text-center text-xs text-muted">No categorized sales in this period.</p>
                ) : (
                  <Donut
                    data={categoryData}
                    size={150}
                    thickness={16}
                    centerLabel="in range"
                    centerValue={compactCurrency(data.revenueInRange, data.currencyCode)}
                  />
                )}
              </div>
            </Card>

            <Card>
              <CardHeader title="Period comparison" description={`${rangeDays} days vs the previous ${rangeDays}`} />
              <div className="divide-y divide-line-faint">
                <ComparisonRow
                  label="Revenue"
                  current={currency(data.revenueInRange, data.currencyCode)}
                  previous={currency(data.revenuePreviousRange, data.currencyCode)}
                  delta={revenueDelta}
                />
                <ComparisonRow
                  label="Orders"
                  current={number(data.ordersInRange)}
                  previous={number(data.ordersPreviousRange)}
                  delta={ordersDelta}
                />
                <ComparisonRow
                  label="Avg. order value"
                  current={currency(data.averageOrderValueInRange, data.currencyCode)}
                  previous={currency(data.averageOrderValuePreviousRange, data.currencyCode)}
                  delta={aovDelta}
                />
              </div>
              <div className="border-t border-line px-5 py-3 text-[12px] text-muted">
                Previous period: {data.previousFrom.slice(0, 10)} → {data.previousTo.slice(0, 10)}
              </div>
            </Card>

            <Card>
              <CardHeader
                title="Top products"
                description="By revenue in the selected period"
                action={
                  <Link href="/reports" className="text-[12px] font-medium text-brand hover:underline">
                    All reports
                  </Link>
                }
              />
              <div className="divide-y divide-line-faint">
                {data.topProducts.length === 0 && (
                  <p className="px-5 py-8 text-center text-xs text-muted">No product sales in this period.</p>
                )}
                {data.topProducts.slice(0, 5).map((product, index) => (
                  <Link
                    key={product.productId}
                    href={`/products/${product.productId}`}
                    className="block px-5 py-3 transition-colors hover:bg-surface-hover"
                  >
                    <div className="flex items-center gap-3">
                      <span className="num flex h-5 w-5 shrink-0 items-center justify-center rounded-md bg-surface-sunken text-[12px] font-semibold text-muted">
                        {index + 1}
                      </span>
                      <div className="min-w-0 flex-1">
                        <p className="truncate text-[12px] font-medium text-ink">{product.name}</p>
                        <p className="mt-0.5 text-[12px] text-muted">
                          {product.sku} · {product.unitsSold} sold
                        </p>
                      </div>
                      <p className="num shrink-0 text-[12px] font-medium text-ink-soft">
                        {currency(product.revenue, data.currencyCode)}
                      </p>
                    </div>
                    <ProgressBar value={product.revenue} max={maxProduct} className="mt-2.5" />
                  </Link>
                ))}
              </div>
            </Card>
          </div>

          <Card>
            <CardHeader
              title="Recent activity"
              description="Latest orders and payments across the workspace"
              action={
                <Link href="/orders" className="text-[12px] font-medium text-brand hover:underline">
                  View all orders
                </Link>
              }
            />
            <Table className="min-w-[620px]">
              <THead>
                <tr>
                  <TH>Event</TH>
                  <TH>Reference</TH>
                  <TH>Counterparty</TH>
                  <TH align="right">Amount</TH>
                  <TH>Status</TH>
                  <TH align="right">When</TH>
                </tr>
              </THead>
              <tbody>
                {data.recentTransactions.map((transaction) => (
                  <TR key={`${transaction.type}-${transaction.reference}`}>
                    <TD>
                      <span className="inline-flex items-center gap-1.5 text-[12px] font-medium text-ink-soft">
                        <Icon
                          name={transaction.type === "Payment" ? "wallet" : "orders"}
                          size={13}
                          className="text-muted"
                        />
                        {transaction.type}
                      </span>
                    </TD>
                    <TD className="font-mono text-[11px] text-ink-soft">{transaction.reference}</TD>
                    <TD className="max-w-[160px] truncate text-[12px] text-muted">
                      {transaction.counterparty || "—"}
                    </TD>
                    <TD align="right" className="num text-[12px] font-medium">
                      {currency(transaction.amount, data.currencyCode)}
                    </TD>
                    <TD>
                      <StatusBadge status={transaction.status} />
                    </TD>
                    <TD align="right" className="text-[12px] text-muted">
                      {relative(transaction.at)}
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
            <div className="flex items-center justify-between border-t border-line px-5 py-3 text-[12px] text-muted">
              <span className="flex items-center gap-1">
                <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" /> Live workspace data
              </span>
              <span>Updated {dateTime(data.generatedAtUtc)}</span>
            </div>
          </Card>

          <div className="flex flex-wrap items-center justify-between gap-2 text-[12px] text-muted">
            <span>Amounts in {data.currencyCode} · all totals calculated server-side</span>
            <span className="flex items-center gap-1.5">
              <Icon name="clock" size={11} /> Generated {dateTime(data.generatedAtUtc)}
            </span>
          </div>
        </>
      )}
    </div>
  );
}

function ComparisonRow({
  label,
  current,
  previous,
  delta,
}: {
  label: string;
  current: string;
  previous: string;
  delta?: number;
}) {
  const up = delta !== undefined && delta >= 0;
  return (
    <div className="flex items-center justify-between gap-3 px-5 py-3">
      <div className="min-w-0">
        <p className="text-[12px] font-medium text-ink">{label}</p>
        <p className="mt-0.5 text-[12px] text-muted">was {previous}</p>
      </div>
      <div className="flex items-center gap-2">
        <span className="num text-[13px] font-semibold text-ink">{current}</span>
        {delta !== undefined && (
          <span
            className={cn(
              "inline-flex items-center gap-0.5 rounded-md px-1.5 py-0.5 text-[11px] font-medium",
              up ? "bg-emerald-50 text-emerald-700" : "bg-rose-50 text-rose-700",
            )}
          >
            <Icon name={up ? "arrowUp" : "arrowDown"} size={10} />
            {percent(Math.abs(delta))}
          </span>
        )}
      </div>
    </div>
  );
}
