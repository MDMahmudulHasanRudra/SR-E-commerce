"use client";

import { useMemo, useState } from "react";
import { download, query } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type {
  AllLedgersReport,
  BalanceStatement,
  CustomerReport,
  ProductPerformance,
  ReceiptsPaymentsReport,
  SalesReport,
  StockReportRow,
} from "@/lib/types";
import { compactCurrency, currency, date, dateTime, percent } from "@/lib/format";
import { AreaChart, BarChart, ProgressBar } from "@/components/charts";
import { Icon } from "@/components/icons";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  EmptyState,
  ErrorState,
  PageHeader,
  Skeleton,
  StatusBadge,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  Tabs,
  cn,
  useToast,
} from "@/components/ui";

type Range = "30d" | "90d" | "12m" | "all";

function rangeDates(range: Range): { from?: string; to?: string } {
  if (range === "all") return {};
  const days = range === "30d" ? 30 : range === "90d" ? 90 : 365;
  const to = new Date();
  const from = new Date(to.getTime() - days * 86400000);
  return { from: from.toISOString().slice(0, 10), to: to.toISOString().slice(0, 10) };
}

export default function ReportsPage() {
  const { push } = useToast();
  const [tab, setTab] = useState("sales");
  const [range, setRange] = useState<Range>("30d");
  const [lowOnly, setLowOnly] = useState(false);
  const [exporting, setExporting] = useState<string | null>(null);

  const dates = useMemo(() => rangeDates(range), [range]);

  const sales = useApi<SalesReport>(`/api/v1/reports/sales${query(dates)}`);
  const products = useApi<ProductPerformance[]>(`/api/v1/reports/products${query({ ...dates, take: 50 })}`);
  const customers = useApi<CustomerReport>(`/api/v1/reports/customers${query(dates)}`);
  const stock = useApi<StockReportRow[]>(`/api/v1/reports/stock${query({ lowStock: lowOnly })}`);
  const ledgers = useApi<AllLedgersReport>(
    tab === "ledgers" ? "/api/v1/reports/all-ledgers" : null,
  );
  const cashflow = useApi<ReceiptsPaymentsReport>(
    tab === "cashflow" ? `/api/v1/reports/receipts-payments${query(dates)}` : null,
  );
  const balance = useApi<BalanceStatement>(
    tab === "balance" ? "/api/v1/reports/balance" : null,
  );

  async function exportCsv(type: string, filename: string) {
    setExporting(type);
    try {
      await download(`/api/v1/reports/export${query({ type, ...dates })}`, filename);
      push({ title: "Export ready", description: `${filename} was downloaded.` });
    } catch (cause) {
      push({ tone: "error", title: "Export failed", description: errorMessage(cause) });
    } finally {
      setExporting(null);
    }
  }

  const maxStatus = Math.max(...(sales.data?.byStatus.map((entry) => entry.count) ?? [1]), 1);
  const maxProductRevenue = Math.max(...(products.data?.map((row) => row.revenue) ?? [1]), 1);
  const stockValue = (stock.data ?? []).reduce((sum, row) => sum + row.stockValue, 0);
  const lowStock = (stock.data ?? []).filter((row) => row.lowStock).length;
  const unitsOnHand = (stock.data ?? []).reduce((sum, row) => sum + row.onHand, 0);
  const availableUnits = (stock.data ?? []).reduce((sum, row) => sum + row.available, 0);

  return (
    <div className="space-y-5">
      <PageHeader
        title="Reports"
        description="Sales, product, customer and stock reporting derived from immutable order and inventory records."
      >
        {(tab === "sales" || tab === "products" || tab === "customers" || tab === "cashflow") && (
          <div className="flex rounded-lg border border-line bg-surface-sunken p-0.5">
            {(
              [
                { value: "30d", label: "30 days" },
                { value: "90d", label: "90 days" },
                { value: "12m", label: "12 months" },
                { value: "all", label: "All time" },
              ] as { value: Range; label: string }[]
            ).map((item) => (
              <button
                key={item.value}
                type="button"
                onClick={() => setRange(item.value)}
                aria-pressed={range === item.value}
                className={cn(
                  "rounded-md px-2.5 py-1.5 text-[12px] font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand/40",
                  range === item.value
                    ? "bg-surface text-ink shadow-sm"
                    : "text-muted hover:text-ink-soft",
                )}
              >
                {item.label}
              </button>
            ))}
          </div>
        )}
        {["sales", "products", "customers", "stock"].includes(tab) && (
          <Button
            variant="secondary"
            icon="download"
            loading={exporting === tab}
            onClick={() => {
              const labels: Record<string, [string, string]> = {
                sales: ["sales", "sales-report.csv"],
                products: ["products", "product-performance.csv"],
                customers: ["customers", "customer-report.csv"],
                stock: ["stock", "stock-report.csv"],
              };
              const [type, filename] = labels[tab] ?? labels.sales;
              void exportCsv(type, filename);
            }}
          >
            Export CSV
          </Button>
        )}
      </PageHeader>

      <Tabs
        value={tab}
        onChange={setTab}
        tabs={[
          { value: "sales", label: "Sales" },
          { value: "products", label: "Products" },
          { value: "customers", label: "Customers" },
          { value: "stock", label: "Stock" },
          { value: "ledgers", label: "All ledgers" },
          { value: "cashflow", label: "Receipts & payments" },
          { value: "balance", label: "Balance" },
        ]}
      />

      {tab === "sales" && (
        sales.loading ? (
          <ReportSkeleton />
        ) : sales.error ? (
          <Card>
            <ErrorState message={sales.error.message} onRetry={sales.reload} />
          </Card>
        ) : sales.data ? (
          <>
            <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <Metric label="Gross sales" value={currency(sales.data.grossSales)} hint={`${sales.data.orderCount} orders`} />
              <Metric label="Net sales" value={currency(sales.data.netSales)} hint="After discounts and refunds" accent="text-emerald-700" />
              <Metric label="Discounts" value={currency(sales.data.discounts)} hint="Offers and coupons" accent="text-amber-700" />
              <Metric label="Average order" value={currency(sales.data.averageOrderValue)} hint={`Tax ${currency(sales.data.tax)}`} />
            </div>

            <div className="grid gap-4 xl:grid-cols-3">
              <Card className="xl:col-span-2">
                <CardHeader title="Revenue trend" description={`${sales.data.from} → ${sales.data.to}`} />
                <div className="px-3 pb-3 pt-5">
                  <AreaChart
                    data={sales.data.trend.map((point) => ({ label: point.date, value: point.revenue }))}
                    height={280}
                    formatValue={(value) => compactCurrency(value)}
                  />
                </div>
              </Card>
              <Card>
                <CardHeader title="Orders by status" description="Order lifecycle mix" />
                <div className="space-y-3 p-5">
                  {sales.data.byStatus.length === 0 && <p className="text-xs text-muted">No orders in this range.</p>}
                  {sales.data.byStatus.map((entry) => (
                    <div key={entry.status}>
                      <div className="flex items-center justify-between gap-2 text-[12px]">
                        <StatusBadge status={entry.status} dot={false} />
                        <span className="num font-medium text-ink-soft">{entry.count}</span>
                      </div>
                      <ProgressBar value={entry.count} max={maxStatus} className="mt-1.5" />
                    </div>
                  ))}
                </div>
                <div className="border-t border-line px-5 py-3">
                  <p className="text-[12px] text-muted">
                    Payment mix:{" "}
                    {sales.data.byPaymentStatus.map((entry) => `${entry.status} ${entry.count}`).join(" · ") || "—"}
                  </p>
                </div>
              </Card>
            </div>

            <div className="grid gap-3 sm:grid-cols-3">
              <Metric label="Tax collected" value={currency(sales.data.tax)} hint="Recorded on line items" />
              <Metric label="Shipping" value={currency(sales.data.shipping)} hint="Charged to customers" />
              <Metric label="Refunds" value={currency(sales.data.refunds)} hint="Returned to customers" accent="text-sky-700" />
            </div>
          </>
        ) : null
      )}

      {tab === "products" && (
        products.loading ? (
          <Card>
            <TableSkeleton rows={9} columns={6} />
          </Card>
        ) : products.error ? (
          <Card>
            <ErrorState message={products.error.message} onRetry={products.reload} />
          </Card>
        ) : (products.data?.length ?? 0) === 0 ? (
          <Card>
            <EmptyState icon="box" title="No product sales" description="Products will appear once orders are placed in this range." />
          </Card>
        ) : (
          <Card>
            <CardHeader
              title="Product performance"
              description="Ranked by revenue in the selected period"
              action={<Badge tone="zinc">{products.data?.length ?? 0} products</Badge>}
            />
            <Table className="min-w-[760px]">
              <THead>
                <tr>
                  <TH>Product</TH>
                  <TH>SKU</TH>
                  <TH align="right">Units sold</TH>
                  <TH align="right">Revenue</TH>
                  <TH align="right">Profit</TH>
                  <TH align="right">Margin</TH>
                  <TH className="w-[140px]"></TH>
                </tr>
              </THead>
              <tbody>
                {(products.data ?? []).map((row) => {
                  const margin = row.revenue > 0 ? (row.profit / row.revenue) * 100 : 0;
                  return (
                    <TR key={row.productId}>
                      <TD className="max-w-[240px] truncate text-[12.5px] font-medium">{row.name}</TD>
                      <TD className="font-mono text-[11px] text-muted">{row.sku}</TD>
                      <TD align="right" className="num text-[12px]">{row.unitsSold}</TD>
                      <TD align="right" className="num text-[12.5px] font-medium">{currency(row.revenue)}</TD>
                      <TD align="right" className="num text-[12px] text-emerald-700">{currency(row.profit)}</TD>
                      <TD align="right" className="num text-[12px] text-muted">{percent(margin)}</TD>
                      <TD>
                        <ProgressBar value={row.revenue} max={maxProductRevenue} />
                      </TD>
                    </TR>
                  );
                })}
              </tbody>
            </Table>
          </Card>
        )
      )}

      {tab === "customers" && (
        customers.loading ? (
          <ReportSkeleton />
        ) : customers.error ? (
          <Card>
            <ErrorState message={customers.error.message} onRetry={customers.reload} />
          </Card>
        ) : customers.data ? (
          <>
            <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <Metric label="Total customers" value={String(customers.data.totalCustomers)} hint="All records" />
              <Metric label="New customers" value={String(customers.data.newCustomers)} hint="In this period" accent="text-sky-700" />
              <Metric label="Repeat customers" value={String(customers.data.repeatCustomers)} hint="Two or more orders" accent="text-emerald-700" />
              <Metric label="Average lifetime value" value={currency(customers.data.averageLifetimeValue)} hint="Per customer" />
            </div>
            <Card>
              <CardHeader title="Acquisition and orders" description="New customers compared with order volume" />
              <div className="px-3 pb-3 pt-4">
                <BarChart
                  data={customers.data.trend.map((point) => ({
                    label: point.period,
                    value: point.newCustomers,
                    secondary: point.orders,
                  }))}
                  height={300}
                  formatValue={(value) => String(Math.round(value))}
                  secondaryLabel="New customers"
                />
              </div>
            </Card>
          </>
        ) : null
      )}

      {tab === "stock" && (
        stock.loading ? (
          <Card>
            <TableSkeleton rows={9} columns={6} />
          </Card>
        ) : stock.error ? (
          <Card>
            <ErrorState message={stock.error.message} onRetry={stock.reload} />
          </Card>
        ) : (
          <>
            <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <Metric label="Units on hand" value={String(unitsOnHand)} hint={`${availableUnits} available`} />
              <Metric label="Stock value" value={currency(stockValue)} hint="At cost price" accent="text-emerald-700" />
              <Metric label="Variants tracked" value={String(stock.data?.length ?? 0)} hint="Across all warehouses" />
              <Metric label="Low stock" value={String(lowStock)} hint="At or below reorder point" accent={lowStock > 0 ? "text-rose-700" : "text-ink"} />
            </div>
            <Card>
              <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3">
                <div>
                  <p className="text-[13px] font-semibold">Stock valuation</p>
                  <p className="text-[12px] text-muted">Current quantities valued at variant cost price</p>
                </div>
                <button
                  type="button"
                  onClick={() => setLowOnly((value) => !value)}
                  className={cn(
                    "rounded-lg border px-2.5 py-1.5 text-[12px] font-medium transition-colors",
                    lowOnly
                      ? "border-rose-200 bg-rose-50 text-rose-700"
                      : "border-line bg-surface text-muted hover:text-ink",
                  )}
                >
                  Low stock only
                </button>
              </div>
              {(stock.data?.length ?? 0) === 0 ? (
                <EmptyState icon="warehouse" title="No stock rows" description="Receive stock or adjust inventory to populate this report." />
              ) : (
                <Table className="min-w-[720px]">
                  <THead>
                    <tr>
                      <TH>Product</TH>
                      <TH>SKU</TH>
                      <TH align="right">On hand</TH>
                      <TH align="right">Reserved</TH>
                      <TH align="right">Available</TH>
                      <TH align="right">Reorder point</TH>
                      <TH align="right">Stock value</TH>
                      <TH>State</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {(stock.data ?? []).map((row) => (
                      <TR key={row.variantId}>
                        <TD className="max-w-[240px] truncate text-[12.5px] font-medium">{row.productName}</TD>
                        <TD className="font-mono text-[11px] text-muted">{row.sku}</TD>
                        <TD align="right" className="num text-[12px]">{row.onHand}</TD>
                        <TD align="right" className="num text-[12px] text-muted">{row.reserved}</TD>
                        <TD align="right" className="num text-[12px]">{row.available}</TD>
                        <TD align="right" className="num text-[12px] text-muted">{row.reorderPoint}</TD>
                        <TD align="right" className="num text-[12px] font-medium">{currency(row.stockValue)}</TD>
                        <TD>
                          <Badge tone={row.lowStock ? "rose" : "emerald"} dot>
                            {row.lowStock ? "Low" : "Healthy"}
                          </Badge>
                        </TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </Card>
          </>
        )
      )}

      {tab === "ledgers" && (
        ledgers.loading ? (
          <ReportSkeleton />
        ) : ledgers.error ? (
          <Card>
            <ErrorState message={ledgers.error.message} onRetry={ledgers.reload} />
          </Card>
        ) : ledgers.data ? (
          <>
            <div className="grid gap-3 sm:grid-cols-3">
              <Metric
                label="Customer receivable"
                value={currency(ledgers.data.totalReceivable)}
                hint={`${ledgers.data.customers.length} client ledgers`}
                accent="text-amber-700"
              />
              <Metric
                label="Supplier due (BDT)"
                value={currency(ledgers.data.totalSupplierDueBdt)}
                hint={`${ledgers.data.suppliers.length} supplier ledgers`}
                accent="text-rose-700"
              />
              <Metric
                label="Employee pending"
                value={currency(ledgers.data.totalEmployeePending)}
                hint={`${ledgers.data.employees.length} employee ledgers`}
                accent="text-sky-700"
              />
            </div>

            <div className="grid gap-4 xl:grid-cols-2">
              <Card>
                <CardHeader
                  title="Client top ledger"
                  description="Invoiced, received and outstanding by customer"
                  action={<Badge tone="zinc">{ledgers.data.customers.length} clients</Badge>}
                />
                {ledgers.data.customers.length === 0 ? (
                  <EmptyState icon="users" title="No client balances" description="Customer invoices and receipts will appear here." />
                ) : (
                  <Table className="min-w-[560px]">
                    <THead>
                      <tr>
                        <TH>Customer</TH>
                        <TH align="right">Orders</TH>
                        <TH align="right">Invoiced</TH>
                        <TH align="right">Received</TH>
                        <TH align="right">Outstanding</TH>
                      </tr>
                    </THead>
                    <tbody>
                      {ledgers.data.customers.map((row) => (
                        <TR key={row.id ?? row.name}>
                          <TD className="max-w-[190px] truncate text-[12px] font-medium">{row.name}</TD>
                          <TD align="right" className="num text-[12px] text-muted">{row.orders}</TD>
                          <TD align="right" className="num text-[12px]">{currency(row.invoiced)}</TD>
                          <TD align="right" className="num text-[12px] text-emerald-700">{currency(row.received)}</TD>
                          <TD align="right" className="num text-[12px] font-medium text-amber-700">{currency(row.outstanding)}</TD>
                        </TR>
                      ))}
                    </tbody>
                  </Table>
                )}
              </Card>

              <Card>
                <CardHeader
                  title="Supplier top ledger"
                  description="RMB billed and paid, with the BDT equivalent outstanding"
                  action={<Badge tone="zinc">{ledgers.data.suppliers.length} suppliers</Badge>}
                />
                {ledgers.data.suppliers.length === 0 ? (
                  <EmptyState icon="truck" title="No supplier balances" description="Purchase orders and supplier payments will appear here." />
                ) : (
                  <Table className="min-w-[600px]">
                    <THead>
                      <tr>
                        <TH>Supplier</TH>
                        <TH align="right">Bills</TH>
                        <TH align="right">RMB billed</TH>
                        <TH align="right">RMB paid</TH>
                        <TH align="right">BDT due</TH>
                      </tr>
                    </THead>
                    <tbody>
                      {ledgers.data.suppliers.map((row) => (
                        <TR key={row.id}>
                          <TD className="max-w-[180px] truncate text-[12px] font-medium">{row.name}</TD>
                          <TD align="right" className="num text-[12px] text-muted">{row.bills}</TD>
                          <TD align="right" className="num text-[12px]">{currency(row.rmbBilled)}</TD>
                          <TD align="right" className="num text-[12px] text-emerald-700">{currency(row.rmbPaid)}</TD>
                          <TD align="right" className="num text-[12px] font-medium text-rose-700">{currency(row.bdtOutstanding)}</TD>
                        </TR>
                      ))}
                    </tbody>
                  </Table>
                )}
              </Card>
            </div>

            <Card>
              <CardHeader
                title="Employee top ledger"
                description="Salary paid, advances and pending amounts by employee"
                action={<Badge tone="zinc">{ledgers.data.employees.length} employees</Badge>}
              />
              {ledgers.data.employees.length === 0 ? (
                <EmptyState icon="users" title="No employee balances" description="Add employees and generate payroll to populate this ledger." />
              ) : (
                <Table className="min-w-[720px]">
                  <THead>
                    <tr>
                      <TH>Employee</TH>
                      <TH>Designation</TH>
                      <TH align="right">Paid</TH>
                      <TH align="right">Advance</TH>
                      <TH align="right">Pending</TH>
                      <TH>Last paid</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {ledgers.data.employees.map((row) => (
                      <TR key={row.id}>
                        <TD className="text-[12px] font-medium">{row.name}</TD>
                        <TD className="text-[12px] text-muted">{row.designation ?? "—"}</TD>
                        <TD align="right" className="num text-[12px] text-emerald-700">{currency(row.paid)}</TD>
                        <TD align="right" className="num text-[12px] text-amber-700">{currency(row.advance)}</TD>
                        <TD align="right" className="num text-[12px] font-medium text-rose-700">{currency(row.pending)}</TD>
                        <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(row.lastPaidAtUtc)}</TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </Card>
          </>
        ) : null
      )}

      {tab === "cashflow" && (
        cashflow.loading ? (
          <ReportSkeleton />
        ) : cashflow.error ? (
          <Card>
            <ErrorState message={cashflow.error.message} onRetry={cashflow.reload} />
          </Card>
        ) : cashflow.data ? (
          <>
            <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <Metric
                label="Receipts"
                value={currency(cashflow.data.totalReceipts)}
                hint={`${cashflow.data.receiptCount} entries`}
                accent="text-emerald-700"
              />
              <Metric
                label="Payments"
                value={currency(cashflow.data.totalPayments)}
                hint={`${cashflow.data.paymentCount} entries`}
                accent="text-rose-700"
              />
              <Metric
                label="Net movement"
                value={currency(cashflow.data.net)}
                hint="Receipts minus payments"
                accent={cashflow.data.net >= 0 ? "text-emerald-700" : "text-rose-700"}
              />
              <Metric
                label="Period"
                value={`${date(cashflow.data.fromUtc)}`}
                hint={`to ${date(cashflow.data.toUtc)}`}
              />
            </div>

            <Card>
              <CardHeader
                title="Receipts & payments"
                description="Every money movement in the selected period, newest first"
                action={<Badge tone="zinc">{cashflow.data.lines.length} lines</Badge>}
              />
              {cashflow.data.lines.length === 0 ? (
                <EmptyState icon="wallet" title="No money movement" description="Customer receipts, supplier payments, expenses and capital entries will appear here." />
              ) : (
                <Table className="min-w-[860px]">
                  <THead>
                    <tr>
                      <TH>Date</TH>
                      <TH>Type</TH>
                      <TH>Source</TH>
                      <TH>Reference</TH>
                      <TH>Counterparty</TH>
                      <TH>Method</TH>
                      <TH align="right">Amount</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {cashflow.data.lines.map((line) => (
                      <TR key={`${line.source}-${line.id}`}>
                        <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(line.atUtc)}</TD>
                        <TD>
                          <Badge tone={line.kind === "Receipt" ? "emerald" : "rose"}>{line.kind}</Badge>
                        </TD>
                        <TD className="text-[12px] text-ink-soft">{line.source}</TD>
                        <TD className="font-mono text-[11px] text-muted">{line.reference}</TD>
                        <TD className="max-w-[180px] truncate text-[12px]">{line.counterparty ?? "—"}</TD>
                        <TD className="text-[12px] capitalize text-muted">{line.method}</TD>
                        <TD align="right" className={cn("num text-[12.5px] font-medium", line.kind === "Receipt" ? "text-emerald-700" : "text-rose-700")}>
                          {line.kind === "Receipt" ? "+" : "−"}{currency(line.amount)}
                        </TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </Card>
          </>
        ) : null
      )}

      {tab === "balance" && (
        balance.loading ? (
          <ReportSkeleton />
        ) : balance.error ? (
          <Card>
            <ErrorState message={balance.error.message} onRetry={balance.reload} />
          </Card>
        ) : balance.data ? (
          <>
            <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <Metric label="Stock value" value={currency(balance.data.stockValue)} hint="At batch landed cost" />
              <Metric
                label="Cash & bank"
                value={currency(balance.data.cashBalance + balance.data.bankBalance)}
                hint={`Cash ${currency(balance.data.cashBalance)} · Bank ${currency(balance.data.bankBalance)}`}
              />
              <Metric label="Receivables" value={currency(balance.data.receivables)} hint="Customer market due" accent="text-amber-700" />
              <Metric
                label="Net position"
                value={currency(balance.data.netPosition)}
                hint="Assets minus liabilities"
                accent={balance.data.netPosition >= 0 ? "text-emerald-700" : "text-rose-700"}
              />
            </div>

            <div className="grid gap-4 xl:grid-cols-2">
              <Card>
                <CardHeader
                  title="Assets"
                  description="What the business owns"
                  action={<Badge tone="emerald">{currency(balance.data.assets.reduce((sum, line) => sum + line.amount, 0))}</Badge>}
                />
                <div className="divide-y divide-line-faint">
                  {balance.data.assets.map((line) => (
                    <div key={line.label} className="flex items-center justify-between gap-3 px-5 py-3">
                      <span className="text-[12px] text-muted">{line.label}</span>
                      <span className="num text-[12.5px] font-medium">{currency(line.amount)}</span>
                    </div>
                  ))}
                </div>
              </Card>

              <div className="space-y-4">
                <Card>
                  <CardHeader
                    title="Liabilities"
                    description="What the business owes"
                    action={<Badge tone="rose">{currency(balance.data.liabilities.reduce((sum, line) => sum + line.amount, 0))}</Badge>}
                  />
                  <div className="divide-y divide-line-faint">
                    {balance.data.liabilities.map((line) => (
                      <div key={line.label} className="flex items-center justify-between gap-3 px-5 py-3">
                        <span className="text-[12px] text-muted">{line.label}</span>
                        <span className="num text-[12.5px] font-medium">{currency(line.amount)}</span>
                      </div>
                    ))}
                  </div>
                </Card>
                <Card>
                  <CardHeader
                    title="Equity"
                    description="Capital introduced and retained position"
                    action={<Badge tone="indigo">{currency(balance.data.capitalInvested)}</Badge>}
                  />
                  <div className="divide-y divide-line-faint">
                    {balance.data.equity.map((line) => (
                      <div key={line.label} className="flex items-center justify-between gap-3 px-5 py-3">
                        <span className="text-[12px] text-muted">{line.label}</span>
                        <span className="num text-[12.5px] font-medium">{currency(line.amount)}</span>
                      </div>
                    ))}
                  </div>
                </Card>
              </div>
            </div>

            <p className="text-[12px] text-muted">Statement as of {dateTime(balance.data.asOfUtc)} · stock at batch landed cost.</p>
          </>
        ) : null
      )}

      <div className="flex items-center gap-2 text-[12px] text-muted">
        <Icon name="shield" size={11} />
        Reports are generated server-side from the active workspace only. Exports respect the same tenant boundary.
      </div>
    </div>
  );
}

function Metric({
  label,
  value,
  hint,
  accent = "text-ink",
}: {
  label: string;
  value: string;
  hint: string;
  accent?: string;
}) {
  return (
    <Card className="px-4 py-3.5">
      <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{label}</p>
      <p className={`num mt-1 text-xl font-semibold leading-none ${accent}`}>{value}</p>
      <p className="mt-1 text-[12px] text-muted">{hint}</p>
    </Card>
  );
}

function ReportSkeleton() {
  return (
    <>
      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        {Array.from({ length: 4 }).map((_, index) => (
          <Skeleton key={index} className="h-[92px] rounded-xl" />
        ))}
      </div>
      <Skeleton className="h-[340px] rounded-xl" />
    </>
  );
}
