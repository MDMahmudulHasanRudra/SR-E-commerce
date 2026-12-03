"use client";

import Link from "next/link";
import { useEffect, useMemo, useState } from "react";
import { api, query, type Paged } from "@/lib/api";
import { errorMessage, useApi, useDebounced } from "@/lib/hooks";
import { downloadCsvRows } from "@/lib/csv";
import type {
  Expense,
  ExpenseCategory,
  ExpenseSummary,
  FinanceSummary,
  OrderListItem,
  Payment,
  ProductProfitRow,
  ProfitLossReport,
  PurchaseOrderListItem,
  Refund,
} from "@/lib/types";
import { currency, date, dateTime } from "@/lib/format";
import { BarChart, CHART_COLORS, Donut } from "@/components/charts";
import { Icon } from "@/components/icons";
import {
  Badge,
  Button,
  Card,
  CardHeader,
  ConfirmModal,
  EmptyState,
  ErrorState,
  Field,
  InfoRow,
  Input,
  Modal,
  PageHeader,
  Pagination,
  SearchInput,
  Select,
  Skeleton,
  StatusBadge,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  Tabs,
  Textarea,
  cn,
  useToast,
} from "@/components/ui";

const methods = [
  { value: "cash", label: "Cash" },
  { value: "card", label: "Card" },
  { value: "bank", label: "Bank transfer" },
  { value: "mobile", label: "Mobile money" },
];

export default function FinancePage() {
  const { push } = useToast();
  const [tab, setTab] = useState("payments");
  const [search, setSearch] = useState("");
  const [method, setMethod] = useState("");
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [page, setPage] = useState(1);
  const debouncedSearch = useDebounced(search);

  const filters = { from: from || undefined, to: to || undefined };
  const summary = useApi<FinanceSummary>(`/api/v1/finance/summary${query(filters)}`);
  const payments = useApi<Paged<Payment>>(
    `/api/v1/payments${query({ search: debouncedSearch, method, page, pageSize: 15, ...filters })}`,
  );
  const refunds = useApi<Refund[]>("/api/v1/refunds");
  const expenses = useApi<Expense[]>("/api/v1/expenses");
  const expenseCategories = useApi<ExpenseCategory[]>("/api/v1/expense-categories");
  const [expensePeriod, setExpensePeriod] = useState("day");
  const expenseSummary = useApi<ExpenseSummary>(`/api/v1/expenses/summary?period=${expensePeriod}`);
  const [profitPeriod, setProfitPeriod] = useState("day");
  const rangeQuery = `${from ? `&from=${from}` : ""}${to ? `&to=${to}` : ""}`;
  const profitReport = useApi<ProfitLossReport>(
    `/api/v1/reports/profit-loss?period=${profitPeriod}${rangeQuery}`,
  );
  const productProfit = useApi<ProductProfitRow[]>(`/api/v1/reports/product-profit?take=50${rangeQuery}`);
  const orders = useApi<Paged<OrderListItem>>("/api/v1/orders?pageSize=200");
  const purchaseOrders = useApi<Paged<PurchaseOrderListItem>>("/api/v1/purchase-orders?pageSize=200");
  const [selectedPayment, setSelectedPayment] = useState<Payment | null>(null);

  const [payOpen, setPayOpen] = useState(false);
  const [payForm, setPayForm] = useState({
    orderId: "",
    amount: "",
    method: "cash",
    reference: "",
    notes: "",
    paidAt: "",
  });
  const [payBusy, setPayBusy] = useState(false);

  const [refundOpen, setRefundOpen] = useState(false);
  const [refundForm, setRefundForm] = useState({ orderId: "", amount: "", reason: "" });
  const [refundBusy, setRefundBusy] = useState(false);

  const [expenseOpen, setExpenseOpen] = useState(false);
  const [expenseForm, setExpenseForm] = useState({
    category: "Operations",
    description: "",
    amount: "",
    paidAt: new Date().toISOString().slice(0, 10),
    method: "card",
    reference: "",
  });
  const [expenseBusy, setExpenseBusy] = useState(false);
  const [expenseDelete, setExpenseDelete] = useState<Expense | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);

  const [catOpen, setCatOpen] = useState(false);
  const [catName, setCatName] = useState("");
  const [catBusy, setCatBusy] = useState(false);
  const [catDelete, setCatDelete] = useState<ExpenseCategory | null>(null);

  useEffect(() => {
    setPage(1);
  }, [debouncedSearch, method, from, to]);

  useEffect(() => {
    const active = (expenseCategories.data ?? []).filter((c) => c.isActive);
    if (active.length > 0 && !active.some((c) => c.name === expenseForm.category))
      setExpenseForm((prev) => ({ ...prev, category: active[0].name }));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [expenseCategories.data]);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const target = params.get("new");
    if (target === "payment") setPayOpen(true);
    if (target === "expense") setExpenseOpen(true);
  }, []);

  const orderOptions = useMemo(() => orders.data?.items ?? [], [orders.data]);
  const receivableOrders = useMemo(
    () => orderOptions.filter((o) => o.status !== "Cancelled" && (o.paymentStatus === "Unpaid" || o.paymentStatus === "Partial")),
    [orderOptions],
  );
  const payablePOs = useMemo(
    () => (purchaseOrders.data?.items ?? []).filter((po) => po.status !== "Cancelled" && po.total - po.amountPaid > 0.005),
    [purchaseOrders.data],
  );
  const selectedOrder = useMemo(
    () => orderOptions.find((order) => order.id === payForm.orderId),
    [orderOptions, payForm.orderId],
  );

  async function recordPayment() {
    const amount = Number(payForm.amount);
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid payment amount" });
      return;
    }
    setPayBusy(true);
    try {
      await api("/api/v1/payments", {
        method: "POST",
        body: {
          orderId: payForm.orderId || null,
          amount,
          method: payForm.method,
          reference: payForm.reference || null,
          notes: payForm.notes || null,
          paidAtUtc: payForm.paidAt ? new Date(payForm.paidAt).toISOString() : null,
        },
      });
      await Promise.all([summary.reload(), payments.reload(), orders.reload()]);
      push({ title: "Payment recorded" });
      setPayOpen(false);
      setPayForm({ orderId: "", amount: "", method: "cash", reference: "", notes: "", paidAt: "" });
    } catch (cause) {
      push({ tone: "error", title: "Could not record payment", description: errorMessage(cause) });
    } finally {
      setPayBusy(false);
    }
  }

  async function recordRefund() {
    if (!refundForm.orderId) {
      push({ tone: "error", title: "Choose an order" });
      return;
    }
    const amount = Number(refundForm.amount);
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid refund amount" });
      return;
    }
    if (!refundForm.reason.trim()) {
      push({ tone: "error", title: "A reason is required" });
      return;
    }
    setRefundBusy(true);
    try {
      await api("/api/v1/refunds", {
        method: "POST",
        body: { orderId: refundForm.orderId, amount, reason: refundForm.reason.trim() },
      });
      await Promise.all([summary.reload(), refunds.reload(), payments.reload(), orders.reload()]);
      push({ title: "Refund recorded" });
      setRefundOpen(false);
      setRefundForm({ orderId: "", amount: "", reason: "" });
    } catch (cause) {
      push({ tone: "error", title: "Could not record refund", description: errorMessage(cause) });
    } finally {
      setRefundBusy(false);
    }
  }

  async function addExpense() {
    const amount = Number(expenseForm.amount);
    if (!expenseForm.description.trim()) {
      push({ tone: "error", title: "A description is required" });
      return;
    }
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid amount" });
      return;
    }
    setExpenseBusy(true);
    try {
      await api("/api/v1/expenses", {
        method: "POST",
        body: {
          category: expenseForm.category,
          description: expenseForm.description.trim(),
          amount,
          paidAtUtc: new Date(expenseForm.paidAt || new Date().toISOString()).toISOString(),
          method: expenseForm.method,
          reference: expenseForm.reference || null,
        },
      });
      await Promise.all([summary.reload(), expenses.reload(), expenseSummary.reload(), expenseCategories.reload()]);
      push({ title: "Expense added" });
      setExpenseOpen(false);
      setExpenseForm({
        category: "Operations",
        description: "",
        amount: "",
        paidAt: new Date().toISOString().slice(0, 10),
        method: "card",
        reference: "",
      });
    } catch (cause) {
      push({ tone: "error", title: "Could not add expense", description: errorMessage(cause) });
    } finally {
      setExpenseBusy(false);
    }
  }

  async function addCategory() {
    const name = catName.trim();
    if (!name) {
      push({ tone: "error", title: "Enter a category name" });
      return;
    }
    setCatBusy(true);
    try {
      await api("/api/v1/expense-categories", {
        method: "POST",
        body: { name, code: null, isActive: true, sortOrder: (expenseCategories.data?.length ?? 0) + 1 },
      });
      await expenseCategories.reload();
      setCatName("");
      push({ title: `Category "${name}" added` });
    } catch (cause) {
      push({ tone: "error", title: "Could not add category", description: errorMessage(cause) });
    } finally {
      setCatBusy(false);
    }
  }

  async function removeCategory() {
    if (!catDelete) return;
    try {
      await api(`/api/v1/expense-categories/${catDelete.id}`, { method: "DELETE" });
      await expenseCategories.reload();
      push({ title: `Category "${catDelete.name}" removed` });
      setCatDelete(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not remove category", description: errorMessage(cause) });
    }
  }

  async function deleteExpense() {
    if (!expenseDelete) return;
    setDeleteBusy(true);
    try {
      await api(`/api/v1/expenses/${expenseDelete.id}`, { method: "DELETE" });
      await Promise.all([summary.reload(), expenses.reload(), expenseSummary.reload(), expenseCategories.reload()]);
      push({ title: "Expense deleted" });
      setExpenseDelete(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not delete expense", description: errorMessage(cause) });
    } finally {
      setDeleteBusy(false);
    }
  }

  const methodData = (summary.data?.byMethod ?? []).map((entry, index) => ({
    label: entry.method,
    value: entry.amount,
    color: CHART_COLORS[index % CHART_COLORS.length],
  }));
  const dailyData = (summary.data?.daily ?? []).map((point) => ({
    label: point.date,
    value: point.revenue,
    secondary: point.expenses,
  }));

  if (summary.loading && !summary.data) {
    return (
      <div className="space-y-5">
        <Skeleton className="h-16 w-72 rounded-lg" />
        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          {Array.from({ length: 4 }).map((_, index) => (
            <Skeleton key={index} className="h-[104px] rounded-xl" />
          ))}
        </div>
        <Skeleton className="h-[340px] rounded-xl" />
      </div>
    );
  }

  if (summary.error && !summary.data) {
    return (
      <Card>
        <ErrorState message={summary.error.message} onRetry={summary.reload} />
      </Card>
    );
  }

  const stats = summary.data;
  const statCards = [
    { label: "Revenue", value: stats?.revenue ?? 0, hint: "Payments received", accent: "text-ink", icon: "wallet" as const },
    { label: "Refunds", value: stats?.refunds ?? 0, hint: "Returned to customers", accent: "text-sky-700", icon: "refresh" as const },
    { label: "Expenses", value: stats?.expenses ?? 0, hint: "Recorded operating costs", accent: "text-rose-700", icon: "receipt" as const },
    { label: "Net revenue", value: stats?.netRevenue ?? 0, hint: "Revenue less refunds and expenses", accent: "text-emerald-700", icon: "chart" as const },
  ];

  return (
    <div className="space-y-5">
      <PageHeader
        title="Finance"
        description="Cash collected, refunds, operating expenses, receivables and supplier payables — all in the workspace currency."
      >
        <Button
          variant="secondary"
          icon="download"
          onClick={() => {
            if (tab === "expenses" && expenses.data) {
              downloadCsvRows(
                "expenses.csv",
                ["Date", "Category", "Description", "Method", "Reference", "Amount"],
                expenses.data.map((e) => [e.paidAtUtc, e.category, e.description, e.method, e.reference ?? "", e.amount.toFixed(2)]),
              );
            } else if (payments.data) {
              downloadCsvRows(
                "payments.csv",
                ["Date", "Order", "Customer", "Direction", "Method", "Reference", "Status", "Amount", "Currency"],
                payments.data.items.map((p) => [
                  p.paidAtUtc,
                  p.orderNumber ?? "",
                  p.customerName ?? "",
                  p.direction,
                  p.method,
                  p.reference ?? "",
                  p.status,
                  p.amount.toFixed(2),
                  p.currencyCode,
                ]),
              );
            }
          }}
        >
          Export CSV
        </Button>
        <Button
          variant="secondary"
          icon="receipt"
          onClick={() => {
            setTab("expenses");
            setExpenseOpen(true);
          }}
        >
          Add expense
        </Button>
        <Button
          variant="secondary"
          icon="refresh"
          onClick={() => {
            setTab("refunds");
            setRefundOpen(true);
          }}
        >
          Record refund
        </Button>
        <Button variant="primary" icon="wallet" onClick={() => setPayOpen(true)}>
          Record payment
        </Button>
      </PageHeader>

      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        {statCards.map((stat) => (
          <Card key={stat.label} className="px-4 py-3.5">
            <div className="flex items-start justify-between">
              <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{stat.label}</p>
              <Icon name={stat.icon} size={14} className="text-muted" />
            </div>
            <p className={cn("num mt-1 text-xl font-semibold leading-none", stat.accent)}>{currency(stat.value)}</p>
            <p className="mt-1 text-[12px] text-muted">{stat.hint}</p>
          </Card>
        ))}
      </div>

      <div className="grid gap-4 xl:grid-cols-3">
        <Card className="xl:col-span-2">
          <CardHeader
            title="Daily cash flow"
            description="Revenue compared with recorded expenses"
            action={
              <div className="flex items-center gap-2 text-[12px] text-muted">
                <span className="flex items-center gap-1">
                  <span className="h-2 w-2 rounded-sm bg-brand" /> Revenue
                </span>
                <span className="flex items-center gap-1">
                  <span className="h-2 w-2 rounded-sm bg-line-strong" /> Expenses
                </span>
              </div>
            }
          />
          <div className="px-3 pb-3 pt-4">
            <BarChart
              data={dailyData}
              height={250}
              formatValue={(value) => currency(value)}
              secondaryLabel="Revenue"
            />
          </div>
        </Card>

        <Card>
          <CardHeader title="Cash by method" description="Where money was collected" />
          <div className="p-5">
            {methodData.length === 0 ? (
              <p className="py-8 text-center text-xs text-muted">No payments in this period.</p>
            ) : (
              <Donut
                data={methodData}
                centerValue={currency(stats?.cashCollected ?? 0)}
                centerLabel="cash collected"
              />
            )}
          </div>
          <div className="grid grid-cols-2 gap-2 border-t border-line p-4">
            <div className="rounded-lg bg-surface-hover px-3 py-2.5">
              <p className="text-[11px] uppercase tracking-[0.08em] text-muted">Receivables</p>
              <p className="num mt-1 text-[14px] font-semibold">{currency(stats?.receivables ?? 0)}</p>
            </div>
            <div className="rounded-lg bg-surface-hover px-3 py-2.5">
              <p className="text-[11px] uppercase tracking-[0.08em] text-muted">Payables</p>
              <p className="num mt-1 text-[14px] font-semibold">{currency(stats?.payables ?? 0)}</p>
            </div>
          </div>
        </Card>
      </div>

      <Card>
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line p-3.5">
          <Tabs
            value={tab}
            onChange={setTab}
            tabs={[
              { value: "payments", label: "Payments", count: payments.data?.totalCount ?? 0 },
              { value: "refunds", label: "Refunds", count: refunds.data?.length ?? 0 },
              { value: "expenses", label: "Expenses", count: expenses.data?.length ?? 0 },
              { value: "profit", label: "Profit & loss", count: profitReport.data?.orders ?? 0 },
              { value: "balances", label: "Receivables & Payables", count: receivableOrders.length + payablePOs.length },
            ]}
          />
          <div className="flex flex-wrap items-center gap-2">
            <Input
              type="date"
              value={from}
              onChange={(event) => setFrom(event.target.value)}
              className="h-8 w-[138px] text-[12px]"
              aria-label="From date"
            />
            <span className="text-[12px] text-muted">to</span>
            <Input
              type="date"
              value={to}
              onChange={(event) => setTo(event.target.value)}
              className="h-8 w-[138px] text-[12px]"
              aria-label="To date"
            />
            {(from || to) && (
              <Button
                variant="ghost"
                size="sm"
                icon="close"
                onClick={() => {
                  setFrom("");
                  setTo("");
                }}
              >
                Clear
              </Button>
            )}
          </div>
        </div>

        {tab === "payments" && (
          <>
            <div className="flex flex-wrap items-center gap-2 border-b border-line p-3.5">
              <SearchInput
                value={search}
                onChange={setSearch}
                placeholder="Search order, customer or reference…"
                className="w-full sm:max-w-[320px]"
              />
              <Select value={method} onChange={(event) => setMethod(event.target.value)} className="w-[160px]">
                <option value="">Any method</option>
                {methods.map((item) => (
                  <option key={item.value} value={item.value}>
                    {item.label}
                  </option>
                ))}
              </Select>
            </div>
            {payments.loading ? (
              <TableSkeleton rows={8} columns={7} />
            ) : payments.error ? (
              <ErrorState message={payments.error.message} onRetry={payments.reload} />
            ) : !payments.data || payments.data.items.length === 0 ? (
              <EmptyState icon="wallet" title="No payments found" description="Adjust the filters or record a payment." />
            ) : (
              <Table className="min-w-[860px]">
                <THead>
                  <tr>
                    <TH>Date</TH>
                    <TH>Order</TH>
                    <TH>Counterparty</TH>
                    <TH>Direction</TH>
                    <TH>Method</TH>
                    <TH>Reference</TH>
                    <TH>Status</TH>
                    <TH align="right">Amount</TH>
                  </tr>
                </THead>
                <tbody>
                  {payments.data.items.map((payment) => (
                    <TR key={payment.id} onClick={() => setSelectedPayment(payment)}>
                      <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(payment.paidAtUtc)}</TD>
                      <TD className="font-mono text-[11px] text-ink-soft">{payment.orderNumber ?? "—"}</TD>
                      <TD className="max-w-[160px] truncate text-[12px]">{payment.customerName ?? "Walk-in"}</TD>
                      <TD>
                        <Badge tone={payment.direction === "Incoming" ? "emerald" : "amber"}>
                          {payment.direction}
                        </Badge>
                      </TD>
                      <TD className="text-[12px] capitalize text-ink-soft">{payment.method}</TD>
                      <TD className="max-w-[130px] truncate font-mono text-[11px] text-muted">
                        {payment.reference ?? "—"}
                      </TD>
                      <TD>
                        <StatusBadge status={payment.status} />
                      </TD>
                      <TD
                        align="right"
                        className={cn(
                          "num text-[12.5px] font-medium",
                          payment.direction === "Incoming" ? "text-emerald-700" : "text-amber-700",
                        )}
                      >
                        {payment.direction === "Incoming" ? "+" : "−"}
                        {currency(payment.amount, payment.currencyCode)}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
            {payments.data && !payments.loading && !payments.error && (
              <Pagination
                page={payments.data.page}
                totalPages={payments.data.totalPages}
                totalCount={payments.data.totalCount}
                pageSize={payments.data.pageSize}
                label="payments"
                onPage={setPage}
              />
            )}
          </>
        )}

        {tab === "refunds" && (
          refunds.loading ? (
            <TableSkeleton rows={6} columns={5} />
          ) : refunds.error ? (
            <ErrorState message={refunds.error.message} onRetry={refunds.reload} />
          ) : (refunds.data?.length ?? 0) === 0 ? (
            <EmptyState
              icon="refresh"
              title="No refunds recorded"
              description="Refunds reduce net revenue and are linked to their order."
              action={
                <Button variant="primary" size="sm" icon="refresh" onClick={() => setRefundOpen(true)}>
                  Record refund
                </Button>
              }
            />
          ) : (
            <Table className="min-w-[620px]">
              <THead>
                <tr>
                  <TH>Order</TH>
                  <TH>Reason</TH>
                  <TH>Status</TH>
                  <TH>Processed</TH>
                  <TH align="right">Amount</TH>
                </tr>
              </THead>
              <tbody>
                {(refunds.data ?? []).map((refund) => (
                  <TR key={refund.id}>
                    <TD className="font-mono text-[12px] font-medium">{refund.orderNumber}</TD>
                    <TD className="max-w-[280px] truncate text-[12px] text-ink-soft">{refund.reason}</TD>
                    <TD>
                      <StatusBadge status={refund.status} />
                    </TD>
                    <TD className="text-[12px] text-muted">{dateTime(refund.processedAtUtc)}</TD>
                    <TD align="right" className="num text-[12.5px] font-medium text-sky-700">
                      {currency(refund.amount)}
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
          )
        )}

        {tab === "expenses" && (
          <>
            <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line px-4 py-3">
              <p className="text-[12px] text-muted">Expenses are manual operating costs and reduce net revenue.</p>
              <div className="flex items-center gap-2">
                <Select
                  value={expensePeriod}
                  onChange={(event) => setExpensePeriod(event.target.value)}
                  className="h-8 w-[130px] text-xs"
                  aria-label="Expense summary period"
                >
                  <option value="day">Daily</option>
                  <option value="month">Monthly</option>
                  <option value="year">Yearly</option>
                </Select>
                <Button variant="secondary" size="sm" icon="sliders" onClick={() => setCatOpen(true)}>
                  Categories
                </Button>
                <Button variant="secondary" size="sm" icon="plus" onClick={() => setExpenseOpen(true)}>
                  Add expense
                </Button>
              </div>
            </div>

            {expenseSummary.loading ? (
              <div className="border-b border-line px-4 py-3"><Skeleton className="h-16 w-full" /></div>
            ) : expenseSummary.error ? null : (
              <div className="border-b border-line px-4 py-3">
                <div className="flex flex-wrap items-baseline gap-x-6 gap-y-2">
                  <div>
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                      Total ({expensePeriod === "day" ? "last 30 days" : expensePeriod === "month" ? "last 30 days" : "this range"})
                    </p>
                    <p className="num text-lg font-semibold text-rose-700">{currency(expenseSummary.data?.total ?? 0)}</p>
                  </div>
                  <div className="flex flex-wrap gap-x-4 gap-y-1">
                    {(expenseSummary.data?.byCategory ?? []).slice(0, 6).map((bucket) => (
                      <p key={bucket.period} className="text-[12px] text-ink-soft">
                        <span className="capitalize">{bucket.period}</span>{" "}
                        <span className="num font-medium">{currency(bucket.total)}</span>
                      </p>
                    ))}
                  </div>
                </div>
                {(expenseSummary.data?.byPeriod.length ?? 0) > 0 && (
                  <div className="mt-3 flex h-14 items-end gap-1">
                    {(() => {
                      const buckets = expenseSummary.data?.byPeriod ?? [];
                      const max = Math.max(...buckets.map((b) => b.total), 1);
                      return buckets.map((bucket) => (
                        <div
                          key={bucket.period}
                          className="group relative min-w-[6px] flex-1 rounded-t bg-rose-200 transition-colors hover:bg-rose-400"
                          style={{ height: `${Math.max(6, (bucket.total / max) * 100)}%` }}
                          title={`${bucket.period}: ${currency(bucket.total)} (${bucket.count})`}
                        />
                      ));
                    })()}
                  </div>
                )}
              </div>
            )}

            {expenses.loading ? (
              <TableSkeleton rows={6} columns={5} />
            ) : expenses.error ? (
              <ErrorState message={expenses.error.message} onRetry={expenses.reload} />
            ) : (expenses.data?.length ?? 0) === 0 ? (
              <EmptyState
                icon="receipt"
                title="No expenses recorded"
                description="Track software, rent, marketing and other operating costs here."
                action={
                  <Button variant="primary" size="sm" icon="plus" onClick={() => setExpenseOpen(true)}>
                    Add expense
                  </Button>
                }
              />
            ) : (
              <Table className="min-w-[680px]">
                <THead>
                  <tr>
                    <TH>Date</TH>
                    <TH>Category</TH>
                    <TH>Description</TH>
                    <TH>Method</TH>
                    <TH align="right">Amount</TH>
                    <TH align="right"></TH>
                  </tr>
                </THead>
                <tbody>
                  {(expenses.data ?? []).map((expense) => (
                    <TR key={expense.id}>
                      <TD className="whitespace-nowrap text-[12px] text-muted">{date(expense.paidAtUtc)}</TD>
                      <TD>
                        <Badge tone="zinc">{expense.category}</Badge>
                      </TD>
                      <TD className="max-w-[280px] truncate text-[12px]">{expense.description}</TD>
                      <TD className="text-[12px] capitalize text-ink-soft">{expense.method}</TD>
                      <TD align="right" className="num text-[12.5px] font-medium">
                        {currency(expense.amount)}
                      </TD>
                      <TD align="right">
                        <button
                          type="button"
                          aria-label={`Delete ${expense.description}`}
                          onClick={() => setExpenseDelete(expense)}
                          className="ml-auto flex h-8 w-8 items-center justify-center rounded-lg text-muted transition-colors hover:bg-rose-50 hover:text-rose-700"
                        >
                          <Icon name="trash" size={14} />
                        </button>
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === "profit" && (
          <>
            {profitReport.error?.status === 403 ? (
              <EmptyState
                icon="lock"
                title="Profit & loss is owner-only"
                description="Landed cost and profit reports stay hidden until an admin grants the “Profit & loss” module under Ledger → Role permissions."
              />
            ) : profitReport.loading ? (
              <TableSkeleton rows={5} columns={7} />
            ) : profitReport.error ? (
              <ErrorState message={profitReport.error.message} onRetry={profitReport.reload} />
            ) : profitReport.data ? (
              <>
                <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-3">
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Sales (ex tax, net of refunds)</p>
                    <p className="num mt-1 text-lg font-semibold">{currency(profitReport.data.sales)}</p>
                    <p className="mt-0.5 text-[12px] text-muted">
                      {profitReport.data.orders} order{profitReport.data.orders === 1 ? "" : "s"} ·{" "}
                      {profitReport.data.units} unit{profitReport.data.units === 1 ? "" : "s"}
                    </p>
                  </div>
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">COGS (batch landed cost)</p>
                    <p className="num mt-1 text-lg font-semibold">{currency(profitReport.data.cogs)}</p>
                    <p className="mt-0.5 text-[12px] text-muted">Frozen at sale — late freight never recomputes sold units</p>
                  </div>
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Gross profit</p>
                    <p className={`num mt-1 text-lg font-semibold ${profitReport.data.grossProfit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                      {currency(profitReport.data.grossProfit)}
                    </p>
                    <p className="mt-0.5 text-[12px] text-muted">{profitReport.data.grossMarginPct}% gross margin</p>
                  </div>
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Operating expenses</p>
                    <p className="num mt-1 text-lg font-semibold text-rose-700">{currency(profitReport.data.expenses)}</p>
                    <p className="mt-0.5 text-[12px] text-muted">Rent, salary, utilities and other recorded costs</p>
                  </div>
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Net profit</p>
                    <p className={`num mt-1 text-lg font-semibold ${profitReport.data.netProfit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                      {currency(profitReport.data.netProfit)}
                    </p>
                    <p className="mt-0.5 text-[12px] text-muted">{profitReport.data.netMarginPct}% net margin</p>
                  </div>
                  <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Range</p>
                    <p className="mt-1 text-[13px] font-semibold">
                      {date(profitReport.data.fromUtc)} → {date(profitReport.data.toUtc)}
                    </p>
                    <p className="mt-0.5 text-[12px] text-muted">Change the date filters above to widen the range</p>
                  </div>
                </div>

                <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line p-3.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                    {profitPeriod === "day" ? "Daily" : profitPeriod === "month" ? "Monthly" : "Yearly"} expense &amp; profit
                  </p>
                  <Select
                    value={profitPeriod}
                    onChange={(event) => setProfitPeriod(event.target.value)}
                    className="h-8 w-[130px] text-xs"
                    aria-label="Profit and loss period"
                  >
                    <option value="day">Daily</option>
                    <option value="month">Monthly</option>
                    <option value="year">Yearly</option>
                  </Select>
                </div>

                {profitReport.data.rows.length === 0 ? (
                  <EmptyState
                    icon="chart"
                    title="Nothing to report yet"
                    description="Confirm orders or record expenses in this range to see profit and loss here."
                  />
                ) : (
                  <Table className="min-w-[760px]">
                    <THead>
                      <tr>
                        <TH>Period</TH>
                        <TH align="right">Orders</TH>
                        <TH align="right">Units</TH>
                        <TH align="right">Sales</TH>
                        <TH align="right">COGS</TH>
                        <TH align="right">Gross profit</TH>
                        <TH align="right">Expenses</TH>
                        <TH align="right">Net profit</TH>
                      </tr>
                    </THead>
                    <tbody>
                      {profitReport.data.rows.map((row) => (
                        <TR key={row.period}>
                          <TD className="num text-[12.5px] font-medium">{row.period}</TD>
                          <TD align="right" className="num text-[12px]">{row.orders}</TD>
                          <TD align="right" className="num text-[12px]">{row.units}</TD>
                          <TD align="right" className="num text-[12.5px]">{currency(row.sales)}</TD>
                          <TD align="right" className="num text-[12.5px] text-ink-soft">{currency(row.cogs)}</TD>
                          <TD align="right" className={`num text-[12.5px] ${row.grossProfit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                            {currency(row.grossProfit)}
                          </TD>
                          <TD align="right" className="num text-[12.5px] text-rose-700">{currency(row.expenses)}</TD>
                          <TD align="right" className={`num text-[12.5px] font-semibold ${row.netProfit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                            {currency(row.netProfit)}
                          </TD>
                        </TR>
                      ))}
                    </tbody>
                  </Table>
                )}

                <div className="border-t border-line">
                  <p className="px-3.5 pt-3.5 text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                    Profit per product &amp; sold unit
                  </p>
                </div>
                {productProfit.loading ? (
                  <TableSkeleton rows={5} columns={8} />
                ) : productProfit.error ? (
                  <ErrorState message={productProfit.error.message} onRetry={productProfit.reload} />
                ) : (productProfit.data?.length ?? 0) === 0 ? (
                  <p className="px-3.5 py-6 text-sm text-muted">No product sales in this range.</p>
                ) : (
                  <Table className="min-w-[880px]">
                    <THead>
                      <tr>
                        <TH>Product</TH>
                        <TH align="right">Units</TH>
                        <TH align="right">Selling price</TH>
                        <TH align="right">Revenue</TH>
                        <TH align="right">COGS</TH>
                        <TH align="right">Profit</TH>
                        <TH align="right">Profit / unit</TH>
                        <TH align="right">Margin</TH>
                      </tr>
                    </THead>
                    <tbody>
                      {(productProfit.data ?? []).map((row) => (
                        <TR key={row.variantId}>
                          <TD className="max-w-[240px] truncate text-[12.5px]">
                            {row.productName}
                            <span className="ml-1.5 font-mono text-[11px] text-muted">{row.sku}</span>
                          </TD>
                          <TD align="right" className="num text-[12px]">{row.unitsSold}</TD>
                          <TD align="right" className="num text-[12px] text-ink-soft">{currency(row.price)}</TD>
                          <TD align="right" className="num text-[12.5px]">{currency(row.revenue)}</TD>
                          <TD align="right" className="num text-[12.5px] text-ink-soft">{currency(row.cogs)}</TD>
                          <TD align="right" className={`num text-[12.5px] font-semibold ${row.profit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                            {currency(row.profit)}
                          </TD>
                          <TD align="right" className={`num text-[12px] ${row.profitPerUnit >= 0 ? "text-emerald-700" : "text-rose-700"}`}>
                            {currency(row.profitPerUnit)}
                          </TD>
                          <TD align="right">
                            <Badge tone={row.marginPct >= 20 ? "emerald" : row.marginPct >= 0 ? "amber" : "rose"}>
                              {row.marginPct}%
                            </Badge>
                          </TD>
                        </TR>
                      ))}
                    </tbody>
                  </Table>
                )}
              </>
            ) : null}
          </>
        )}

        {tab === "balances" && (
          <div className="grid gap-5 p-4 lg:grid-cols-2">
            <div className="rounded-xl border border-line bg-surface-hover p-4">
              <div className="mb-3 flex items-center justify-between">
                <div>
                  <p className="text-xs font-semibold text-ink">Customer receivables</p>
                  <p className="text-[12px] text-muted">Unpaid or partially paid orders</p>
                </div>
                <Badge tone="amber">{receivableOrders.length}</Badge>
              </div>
              {receivableOrders.length === 0 ? (
                <p className="py-6 text-center text-xs text-muted">No outstanding receivables.</p>
              ) : (
                <div className="divide-y divide-line">
                  {receivableOrders.map((order) => (
                    <div key={order.id} className="flex items-center justify-between gap-2 py-2.5 text-xs">
                      <div className="min-w-0">
                        <Link href={`/orders/${order.id}`} className="font-mono font-medium text-brand hover:underline">
                          {order.orderNumber}
                        </Link>
                        <p className="truncate text-[12px] text-muted">{order.customerName}</p>
                      </div>
                      <div className="flex items-center gap-2">
                        <StatusBadge status={order.paymentStatus} dot={false} />
                        <span className="num font-medium">{currency(order.grandTotal, order.currencyCode)}</span>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>

            <div className="rounded-xl border border-line bg-surface-hover p-4">
              <div className="mb-3 flex items-center justify-between">
                <div>
                  <p className="text-xs font-semibold text-ink">Supplier payables</p>
                  <p className="text-[12px] text-muted">Purchase orders with balance owed</p>
                </div>
                <Link href="/purchasing" className="text-[12px] font-medium text-brand hover:underline">
                  Manage in Purchasing
                </Link>
              </div>
              {payablePOs.length === 0 ? (
                <p className="py-6 text-center text-xs text-muted">No outstanding supplier payables.</p>
              ) : (
                <div className="divide-y divide-line">
                  {payablePOs.map((po) => (
                    <div key={po.id} className="flex items-center justify-between gap-2 py-2.5 text-xs">
                      <div className="min-w-0">
                        <p className="font-mono font-medium text-ink">{po.poNumber}</p>
                        <p className="truncate text-[12px] text-muted">{po.supplierName}</p>
                      </div>
                      <div className="text-right">
                        <p className="num font-medium text-amber-700">{currency(po.total - po.amountPaid)} due</p>
                        <p className="text-[12px] text-muted">of {currency(po.total)}</p>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </div>
        )}
      </Card>

      <Modal
        open={payOpen}
        onClose={() => setPayOpen(false)}
        title="Record a payment"
        description="Payments can be linked to an order or recorded as a general receipt."
        size="lg"
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setPayOpen(false)} disabled={payBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" icon="wallet" loading={payBusy} onClick={() => void recordPayment()}>
              Record payment
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field
            label="Order"
            hint={selectedOrder ? `${selectedOrder.orderNumber} · total ${currency(selectedOrder.grandTotal, selectedOrder.currencyCode)}` : "Optional. Leave blank for a general payment."}
          >
            <Select
              value={payForm.orderId}
              onChange={(event) => {
                const order = orderOptions.find((item) => item.id === event.target.value);
                setPayForm({
                  ...payForm,
                  orderId: event.target.value,
                  amount: order ? String(order.grandTotal) : payForm.amount,
                });
              }}
            >
              <option value="">General payment</option>
              {orderOptions.map((order) => (
                <option key={order.id} value={order.id}>
                  {order.orderNumber} · {order.customerName} · {currency(order.grandTotal, order.currencyCode)}
                </option>
              ))}
            </Select>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Amount" required>
              <Input
                type="number"
                min="0.01"
                step="0.01"
                value={payForm.amount}
                onChange={(event) => setPayForm({ ...payForm, amount: event.target.value })}
                required
              />
            </Field>
            <Field label="Method">
              <Select value={payForm.method} onChange={(event) => setPayForm({ ...payForm, method: event.target.value })}>
                {methods.map((item) => (
                  <option key={item.value} value={item.value}>
                    {item.label}
                  </option>
                ))}
              </Select>
            </Field>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Reference">
              <Input
                value={payForm.reference}
                onChange={(event) => setPayForm({ ...payForm, reference: event.target.value })}
                placeholder="Receipt or transaction reference"
              />
            </Field>
            <Field label="Paid date" hint="Defaults to now when blank.">
              <Input
                type="date"
                value={payForm.paidAt}
                onChange={(event) => setPayForm({ ...payForm, paidAt: event.target.value })}
              />
            </Field>
          </div>
          <Field label="Notes">
            <Textarea
              value={payForm.notes}
              onChange={(event) => setPayForm({ ...payForm, notes: event.target.value })}
              rows={2}
            />
          </Field>
        </div>
      </Modal>

      <Modal
        open={refundOpen}
        onClose={() => setRefundOpen(false)}
        title="Record a refund"
        description="Refunds are recorded against an order and change its payment status."
        size="lg"
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setRefundOpen(false)} disabled={refundBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" icon="refresh" loading={refundBusy} onClick={() => void recordRefund()}>
              Record refund
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Order" required>
            <Select
              value={refundForm.orderId}
              onChange={(event) => setRefundForm({ ...refundForm, orderId: event.target.value })}
            >
              <option value="">Choose an order</option>
              {orderOptions.map((order) => (
                <option key={order.id} value={order.id}>
                  {order.orderNumber} · {order.customerName} · {currency(order.grandTotal, order.currencyCode)}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Amount" required>
            <Input
              type="number"
              min="0.01"
              step="0.01"
              value={refundForm.amount}
              onChange={(event) => setRefundForm({ ...refundForm, amount: event.target.value })}
              required
            />
          </Field>
          <Field label="Reason" required>
            <Textarea
              value={refundForm.reason}
              onChange={(event) => setRefundForm({ ...refundForm, reason: event.target.value })}
              rows={3}
              placeholder="Why is this amount being refunded?"
              required
            />
          </Field>
        </div>
      </Modal>

      <Modal
        open={expenseOpen}
        onClose={() => setExpenseOpen(false)}
        title="Add an expense"
        description="Expenses are workspace-level operating costs."
        size="lg"
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setExpenseOpen(false)} disabled={expenseBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" icon="receipt" loading={expenseBusy} onClick={() => void addExpense()}>
              Add expense
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Category">
              <Select
                value={expenseForm.category}
                onChange={(event) => setExpenseForm({ ...expenseForm, category: event.target.value })}
              >
                {(expenseCategories.data ?? []).filter((c) => c.isActive).map((category) => (
                  <option key={category.id} value={category.name}>
                    {category.name}
                  </option>
                ))}
                {!((expenseCategories.data ?? []).some((c) => c.name === expenseForm.category)) && (
                  <option value={expenseForm.category}>{expenseForm.category}</option>
                )}
              </Select>
            </Field>
            <Field label="Amount" required>
              <Input
                type="number"
                min="0.01"
                step="0.01"
                value={expenseForm.amount}
                onChange={(event) => setExpenseForm({ ...expenseForm, amount: event.target.value })}
                required
              />
            </Field>
          </div>
          <Field label="Description" required>
            <Input
              value={expenseForm.description}
              onChange={(event) => setExpenseForm({ ...expenseForm, description: event.target.value })}
              placeholder="What was this cost for?"
              required
            />
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Paid date" required>
              <Input
                type="date"
                value={expenseForm.paidAt}
                onChange={(event) => setExpenseForm({ ...expenseForm, paidAt: event.target.value })}
                required
              />
            </Field>
            <Field label="Method">
              <Select
                value={expenseForm.method}
                onChange={(event) => setExpenseForm({ ...expenseForm, method: event.target.value })}
              >
                {methods.map((item) => (
                  <option key={item.value} value={item.value}>
                    {item.label}
                  </option>
                ))}
              </Select>
            </Field>
          </div>
          <Field label="Reference">
            <Input
              value={expenseForm.reference}
              onChange={(event) => setExpenseForm({ ...expenseForm, reference: event.target.value })}
              placeholder="Invoice or receipt number"
            />
          </Field>
        </div>
      </Modal>

      <Modal
        open={Boolean(selectedPayment)}
        onClose={() => setSelectedPayment(null)}
        title="Payment details"
        description={selectedPayment ? dateTime(selectedPayment.paidAtUtc) : undefined}
        size="sm"
        footer={
          selectedPayment ? (
            <>
              {selectedPayment.orderId && (
                <Link href={`/orders/${selectedPayment.orderId}`}>
                  <Button variant="secondary" size="sm">
                    Open order
                  </Button>
                </Link>
              )}
              <Button variant="primary" size="sm" onClick={() => setSelectedPayment(null)}>
                Close
              </Button>
            </>
          ) : undefined
        }
      >
        {selectedPayment && (
          <div className="divide-y divide-line-faint">
            <InfoRow label="Amount" value={currency(selectedPayment.amount, selectedPayment.currencyCode)} />
            <InfoRow label="Direction" value={selectedPayment.direction} />
            <InfoRow label="Method" value={<span className="capitalize">{selectedPayment.method}</span>} />
            <InfoRow label="Status" value={<StatusBadge status={selectedPayment.status} />} />
            <InfoRow label="Order" value={selectedPayment.orderNumber ?? "General payment"} />
            <InfoRow label="Customer" value={selectedPayment.customerName ?? "Walk-in"} />
            <InfoRow label="Reference" value={selectedPayment.reference ?? "—"} />
            <InfoRow label="Notes" value={selectedPayment.notes ?? "—"} />
          </div>
        )}
      </Modal>

      <ConfirmModal
        open={Boolean(expenseDelete)}
        onClose={() => setExpenseDelete(null)}
        onConfirm={() => void deleteExpense()}
        title="Delete this expense?"
        description={expenseDelete ? `${expenseDelete.description} · ${currency(expenseDelete.amount)}` : undefined}
        confirmLabel="Delete expense"
        loading={deleteBusy}
      />

      {/* Manage expense categories */}
      <Modal
        open={catOpen}
        onClose={() => setCatOpen(false)}
        title="Expense categories"
        description="Configure the categories available when recording expenses."
        footer={
          <Button variant="secondary" size="sm" onClick={() => setCatOpen(false)}>
            Done
          </Button>
        }
      >
        <div className="space-y-3">
          <div className="flex gap-2">
            <Input
              value={catName}
              onChange={(event) => setCatName(event.target.value)}
              placeholder="New category name…"
              onKeyDown={(event) => {
                if (event.key === "Enter") void addCategory();
              }}
            />
            <Button variant="primary" size="sm" icon="plus" onClick={() => void addCategory()} loading={catBusy}>
              Add
            </Button>
          </div>
          {(expenseCategories.data ?? []).length === 0 ? (
            <p className="text-xs text-muted">No categories yet. Add rent, salary, electricity, internet, transport…</p>
          ) : (
            <div className="divide-y divide-line">
              {(expenseCategories.data ?? []).map((category) => (
                <div key={category.id} className="flex items-center justify-between gap-2 py-2">
                  <div className="min-w-0">
                    <p className="truncate text-[12.5px] font-medium">{category.name}</p>
                    <p className="text-[12px] text-muted">
                      {category.code ? `${category.code} · ` : ""}
                      {category.expenseCount} expense{category.expenseCount === 1 ? "" : "s"}
                    </p>
                  </div>
                  <button
                    type="button"
                    aria-label={`Delete ${category.name}`}
                    onClick={() => setCatDelete(category)}
                    className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg text-muted transition-colors hover:bg-rose-50 hover:text-rose-700"
                  >
                    <Icon name="trash" size={14} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>
      </Modal>

      <ConfirmModal
        open={Boolean(catDelete)}
        onClose={() => setCatDelete(null)}
        onConfirm={() => void removeCategory()}
        title="Delete this category?"
        description={catDelete ? `"${catDelete.name}" will be removed. Existing expenses keep their label.` : undefined}
        confirmLabel="Delete category"
      />

      <div className="flex items-center gap-2 text-[12px] text-muted">
        <Icon name="shield" size={11} />
        Finance totals are calculated server-side from payments, refunds and expenses. The UI never submits computed
        balances.
      </div>
    </div>
  );
}
