"use client";

import { useEffect, useMemo, useState } from "react";
import { api, query } from "@/lib/api";
import { errorMessage, useApi, useDebounced } from "@/lib/hooks";
import type { Employee, EmployeeLedger, SalaryPayment } from "@/lib/types";
import { currency, dateTime, number } from "@/lib/format";
import { hasMinRole } from "@/lib/permissions";
import { useAuth } from "@/components/AuthProvider";
import {
  EmployeeModal,
  GeneratePayrollModal,
  PaySalaryModal,
  SalaryModal,
} from "@/components/HrModals";
import {
  Avatar,
  Badge,
  Button,
  Card,
  ConfirmModal,
  EmptyState,
  ErrorState,
  Input,
  Modal,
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
  Tabs,
  useToast,
} from "@/components/ui";

export default function EmployeesPage() {
  const { push } = useToast();
  const { session } = useAuth();
  const canManage = hasMinRole(session?.user.role, "Manager");
  const currencyCode = session?.user.currencyCode ?? "USD";

  const [tab, setTab] = useState("employees");
  const [search, setSearch] = useState("");
  const [activeOnly, setActiveOnly] = useState("");
  const debouncedSearch = useDebounced(search);

  const [employeeOpen, setEmployeeOpen] = useState(false);
  const [editingEmployee, setEditingEmployee] = useState<Employee | null>(null);
  const [deletingEmployee, setDeletingEmployee] = useState<Employee | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);
  const [ledgerId, setLedgerId] = useState<string | null>(null);

  const [salaryEmployeeId, setSalaryEmployeeId] = useState("");
  const [salaryStatus, setSalaryStatus] = useState("");
  const [salaryPeriod, setSalaryPeriod] = useState("");
  const [salaryOpen, setSalaryOpen] = useState(false);
  const [payrollOpen, setPayrollOpen] = useState(false);
  const [payingSalary, setPayingSalary] = useState<SalaryPayment | null>(null);
  const [cancellingSalary, setCancellingSalary] = useState<SalaryPayment | null>(null);
  const [cancelBusy, setCancelBusy] = useState(false);

  const employees = useApi<Employee[]>(
    `/api/v1/employees${query({ search: debouncedSearch, activeOnly: activeOnly === "active" ? true : undefined })}`,
  );
  const salaries = useApi<SalaryPayment[]>(
    `/api/v1/salaries${query({ employeeId: salaryEmployeeId, status: salaryStatus, period: salaryPeriod })}`,
  );
  const ledger = useApi<EmployeeLedger>(ledgerId ? `/api/v1/employees/${ledgerId}/ledger` : null);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    if (params.get("tab")) setTab(params.get("tab") ?? "employees");
    if (params.get("new") === "1") setEmployeeOpen(true);
  }, []);

  const employeeRows = useMemo(() => employees.data ?? [], [employees.data]);
  const salaryRows = useMemo(() => salaries.data ?? [], [salaries.data]);
  const pendingSalaries = employeeRows.reduce((sum, employee) => sum + employee.pendingAmount, 0);
  const monthlyPayroll = employeeRows.filter((e) => e.isActive).reduce((sum, e) => sum + e.monthlySalary, 0);

  const stats = [
    { label: "Employees", value: number(employeeRows.length), hint: "In this workspace" },
    { label: "Active", value: number(employeeRows.filter((e) => e.isActive).length), hint: "Included in payroll" },
    { label: "Monthly payroll", value: currency(monthlyPayroll, currencyCode), hint: "Active monthly salaries" },
    { label: "Pending salary", value: currency(pendingSalaries, currencyCode), hint: "Generated, not yet paid" },
  ];

  async function createOrEditSaved(saved: Employee) {
    setEmployeeOpen(false);
    setEditingEmployee(null);
    await employees.reload();
    await salaries.reload();
    push({ title: editingEmployee ? "Employee updated" : "Employee added", description: saved.name });
  }

  async function confirmDeleteEmployee() {
    if (!deletingEmployee) return;
    setDeleteBusy(true);
    try {
      await api(`/api/v1/employees/${deletingEmployee.id}`, { method: "DELETE" });
      await employees.reload();
      push({
        title: "Employee removed",
        description: "Employees with salary history are deactivated so past payroll stays intact.",
      });
      setDeletingEmployee(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not remove employee", description: errorMessage(cause) });
    } finally {
      setDeleteBusy(false);
    }
  }

  async function confirmCancelSalary() {
    if (!cancellingSalary) return;
    setCancelBusy(true);
    try {
      await api(`/api/v1/salaries/${cancellingSalary.id}`, { method: "DELETE" });
      await salaries.reload();
      await employees.reload();
      push({ title: "Salary row cancelled" });
      setCancellingSalary(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not cancel salary", description: errorMessage(cause) });
    } finally {
      setCancelBusy(false);
    }
  }

  return (
    <div className="space-y-5">
      <PageHeader
        title="Employees & payroll"
        description="Keep employee records, generate monthly payroll, and pay salaries, advances and bonuses through one expense record."
      >
        {tab === "employees" ? (
          canManage && (
            <Button
              variant="primary"
              icon="plus"
              onClick={() => {
                setEditingEmployee(null);
                setEmployeeOpen(true);
              }}
            >
              Add employee
            </Button>
          )
        ) : (
          <div className="flex items-center gap-2">
            {canManage && (
              <Button variant="secondary" icon="calendar" onClick={() => setPayrollOpen(true)}>
                Generate payroll
              </Button>
            )}
            {canManage && (
              <Button variant="primary" icon="plus" onClick={() => setSalaryOpen(true)}>
                Record salary
              </Button>
            )}
          </div>
        )}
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

      <Tabs
        tabs={[
          { value: "employees", label: "Employees", count: employeeRows.length },
          { value: "salaries", label: "Salaries", count: salaryRows.length },
        ]}
        value={tab}
        onChange={setTab}
      />

      {tab === "employees" ? (
        <Card>
          <div className="flex flex-col gap-3 border-b border-line p-3.5 sm:flex-row sm:items-center">
            <SearchInput
              value={search}
              onChange={setSearch}
              placeholder="Search name, phone or designation…"
              className="w-full sm:max-w-[320px]"
            />
            <div className="flex flex-1 flex-wrap items-center gap-2 sm:justify-end">
              <Select value={activeOnly} onChange={(event) => setActiveOnly(event.target.value)} className="w-[150px]">
                <option value="">All employees</option>
                <option value="active">Active only</option>
              </Select>
            </div>
          </div>

          {employees.loading ? (
            <TableSkeleton rows={6} columns={7} />
          ) : employees.error ? (
            <ErrorState message={employees.error.message} onRetry={employees.reload} />
          ) : employeeRows.length === 0 ? (
            <EmptyState
              icon="users"
              title={search ? "No employees match your search" : "No employees yet"}
              description="Add employees to generate monthly payroll and keep salary history, advances and bonuses in one ledger."
              action={
                canManage && !search ? (
                  <Button
                    variant="primary"
                    size="sm"
                    icon="plus"
                    onClick={() => {
                      setEditingEmployee(null);
                      setEmployeeOpen(true);
                    }}
                  >
                    Add employee
                  </Button>
                ) : undefined
              }
            />
          ) : (
            <Table className="min-w-[900px]">
              <THead>
                <tr>
                  <TH>Employee</TH>
                  <TH>Contact</TH>
                  <TH align="right">Monthly salary</TH>
                  <TH align="right">Paid</TH>
                  <TH align="right">Advance</TH>
                  <TH align="right">Pending</TH>
                  <TH>Status</TH>
                  <TH align="right">Actions</TH>
                </tr>
              </THead>
              <tbody>
                {employeeRows.map((employee) => (
                  <TR key={employee.id}>
                    <TD>
                      <div className="flex items-center gap-2.5">
                        <Avatar name={employee.name} size={28} />
                        <div className="min-w-0">
                          <p className="max-w-[190px] truncate text-[12px] font-medium text-ink">{employee.name}</p>
                          <p className="max-w-[190px] truncate text-[12px] text-muted">
                            {employee.designation ?? "—"}
                            {employee.department ? ` · ${employee.department}` : ""}
                          </p>
                        </div>
                      </div>
                    </TD>
                    <TD>
                      <p className="text-[12px] text-ink-soft">{employee.phone ?? "—"}</p>
                      <p className="max-w-[170px] truncate text-[12px] text-muted">{employee.email ?? "—"}</p>
                    </TD>
                    <TD align="right" className="num text-[12.5px]">
                      {currency(employee.monthlySalary, currencyCode)}
                    </TD>
                    <TD align="right" className="num text-[12px] text-emerald-700">
                      {currency(employee.totalPaid, currencyCode)}
                    </TD>
                    <TD align="right" className="num text-[12px] text-amber-700">
                      {currency(employee.totalAdvance, currencyCode)}
                    </TD>
                    <TD align="right" className="num text-[12px] text-rose-700">
                      {currency(employee.pendingAmount, currencyCode)}
                    </TD>
                    <TD>
                      <Badge tone={employee.isActive ? "emerald" : "zinc"} dot>
                        {employee.isActive ? "Active" : "Inactive"}
                      </Badge>
                    </TD>
                    <TD align="right">
                      <div className="flex justify-end gap-0.5">
                        <Button
                          variant="ghost"
                          size="icon"
                          icon="receipt"
                          aria-label={`Ledger for ${employee.name}`}
                          title="Employee ledger"
                          onClick={() => setLedgerId(employee.id)}
                        />
                        {canManage && (
                          <Button
                            variant="ghost"
                            size="icon"
                            icon="edit"
                            aria-label={`Edit ${employee.name}`}
                            title="Edit employee"
                            onClick={() => {
                              setEditingEmployee(employee);
                              setEmployeeOpen(true);
                            }}
                          />
                        )}
                        {canManage && (
                          <Button
                            variant="ghost"
                            size="icon"
                            icon="trash"
                            aria-label={`Remove ${employee.name}`}
                            title="Delete or deactivate"
                            className="hover:bg-rose-50 hover:text-rose-700"
                            onClick={() => setDeletingEmployee(employee)}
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
      ) : (
        <Card>
          <div className="flex flex-col gap-3 border-b border-line p-3.5 lg:flex-row lg:items-center">
            <Select
              value={salaryEmployeeId}
              onChange={(event) => setSalaryEmployeeId(event.target.value)}
              className="w-full lg:max-w-[240px]"
              aria-label="Filter by employee"
            >
              <option value="">All employees</option>
              {employeeRows.map((employee) => (
                <option key={employee.id} value={employee.id}>
                  {employee.name}
                </option>
              ))}
            </Select>
            <div className="flex flex-1 flex-wrap items-center gap-2 lg:justify-end">
              <Input
                type="month"
                value={salaryPeriod}
                onChange={(event) => setSalaryPeriod(event.target.value)}
                className="h-9 w-[150px] text-xs"
                aria-label="Filter by payroll month"
              />
              <Select
                value={salaryStatus}
                onChange={(event) => setSalaryStatus(event.target.value)}
                className="w-[140px]"
                aria-label="Filter by salary status"
              >
                <option value="">Any status</option>
                <option value="Pending">Pending</option>
                <option value="Paid">Paid</option>
                <option value="Cancelled">Cancelled</option>
              </Select>
              {(salaryEmployeeId || salaryStatus || salaryPeriod) && (
                <Button
                  variant="ghost"
                  size="sm"
                  icon="close"
                  onClick={() => {
                    setSalaryEmployeeId("");
                    setSalaryStatus("");
                    setSalaryPeriod("");
                  }}
                >
                  Clear
                </Button>
              )}
            </div>
          </div>

          {salaries.loading ? (
            <TableSkeleton rows={7} columns={7} />
          ) : salaries.error ? (
            <ErrorState message={salaries.error.message} onRetry={salaries.reload} />
          ) : salaryRows.length === 0 ? (
            <EmptyState
              icon="wallet"
              title="No salary rows found"
              description="Generate payroll for a month or record an advance or bonus to see it here."
              action={
                canManage ? (
                  <Button variant="primary" size="sm" icon="calendar" onClick={() => setPayrollOpen(true)}>
                    Generate payroll
                  </Button>
                ) : undefined
              }
            />
          ) : (
            <Table className="min-w-[900px]">
              <THead>
                <tr>
                  <TH>Employee</TH>
                  <TH>Kind</TH>
                  <TH>Period</TH>
                  <TH align="right">Amount</TH>
                  <TH>Status</TH>
                  <TH>Method</TH>
                  <TH>Paid at</TH>
                  <TH align="right">Actions</TH>
                </tr>
              </THead>
              <tbody>
                {salaryRows.map((row) => (
                  <TR key={row.id}>
                    <TD className="text-[12px] font-medium">{row.employeeName}</TD>
                    <TD>
                      <Badge tone={row.kind === "Salary" ? "blue" : row.kind === "Advance" ? "amber" : "violet"}>
                        {row.kind === "Advance" ? "Salary advance" : row.kind}
                      </Badge>
                    </TD>
                    <TD className="num text-[12px] text-muted">{row.period ?? "—"}</TD>
                    <TD align="right" className="num text-[12.5px] font-medium">
                      {currency(row.amount, currencyCode)}
                    </TD>
                    <TD>
                      <StatusBadge status={row.status} />
                    </TD>
                    <TD className="text-[12px] capitalize text-ink-soft">{row.method}</TD>
                    <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(row.paidAtUtc)}</TD>
                    <TD align="right">
                      <div className="flex justify-end gap-0.5">
                        {canManage && row.status === "Pending" && (
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="wallet"
                            onClick={() => setPayingSalary(row)}
                          >
                            Pay
                          </Button>
                        )}
                        {canManage && row.status === "Pending" && (
                          <Button
                            variant="ghost"
                            size="icon"
                            icon="close"
                            aria-label="Cancel salary row"
                            title="Cancel salary row"
                            className="hover:bg-rose-50 hover:text-rose-700"
                            onClick={() => setCancellingSalary(row)}
                          />
                        )}
                        {row.expenseId && (
                          <a
                            href="/finance"
                            aria-label="Open linked expense"
                            title="Linked expense in Finance"
                            className="flex h-8 items-center justify-center rounded-md px-1 text-muted transition-colors hover:bg-surface-sunken hover:text-ink"
                          >
                            <Badge tone="emerald">Expense</Badge>
                          </a>
                        )}
                      </div>
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
          )}
        </Card>
      )}

      <div className="flex flex-wrap items-center gap-4 text-[12px] text-muted">
        <Badge tone="zinc">Salary rows are records, not payments</Badge>
        <span>Paying a row books an Expense under Salary, Salary advance or Bonus — the same record feeds Finance and P&amp;L.</span>
      </div>

      <EmployeeModal
        open={employeeOpen}
        employee={editingEmployee}
        onClose={() => {
          setEmployeeOpen(false);
          setEditingEmployee(null);
        }}
        onSaved={createOrEditSaved}
      />

      <SalaryModal
        open={salaryOpen}
        employees={employeeRows}
        onClose={() => setSalaryOpen(false)}
        onSaved={async () => {
          setSalaryOpen(false);
          await salaries.reload();
          await employees.reload();
        }}
      />

      <PaySalaryModal
        open={Boolean(payingSalary)}
        row={payingSalary}
        onClose={() => setPayingSalary(null)}
        onPaid={async () => {
          setPayingSalary(null);
          await salaries.reload();
          await employees.reload();
        }}
      />

      <GeneratePayrollModal
        open={payrollOpen}
        onClose={() => setPayrollOpen(false)}
        onGenerated={async () => {
          setPayrollOpen(false);
          await salaries.reload();
          await employees.reload();
        }}
      />

      <ConfirmModal
        open={Boolean(deletingEmployee)}
        onClose={() => setDeletingEmployee(null)}
        onConfirm={confirmDeleteEmployee}
        title="Remove this employee?"
        description={
          deletingEmployee
            ? `${deletingEmployee.name} is removed if no salary history exists; otherwise the record is deactivated so past payroll stays intact.`
            : undefined
        }
        confirmLabel="Remove employee"
        loading={deleteBusy}
      />

      <ConfirmModal
        open={Boolean(cancellingSalary)}
        onClose={() => setCancellingSalary(null)}
        onConfirm={confirmCancelSalary}
        title="Cancel this salary row?"
        description={
          cancellingSalary
            ? `${cancellingSalary.employeeName} · ${cancellingSalary.kind} ${currency(cancellingSalary.amount, currencyCode)}. Only pending rows can be cancelled; paid rows stay in history.`
            : undefined
        }
        confirmLabel="Cancel row"
        loading={cancelBusy}
      />

      <Modal
        open={Boolean(ledgerId)}
        onClose={() => setLedgerId(null)}
        title={ledger.data ? `${ledger.data.name} · Employee ledger` : "Employee ledger"}
        description="Every salary, advance and bonus row for this employee, with paid and pending totals."
        size="lg"
      >
        {ledger.loading ? (
          <TableSkeleton rows={4} columns={5} />
        ) : ledger.error ? (
          <ErrorState message={ledger.error.message} onRetry={ledger.reload} />
        ) : ledger.data ? (
          <div className="space-y-4">
            <div className="grid gap-2 sm:grid-cols-4">
              {[
                { label: "Monthly salary", value: currency(ledger.data.monthlySalary, currencyCode) },
                { label: "Total paid", value: currency(ledger.data.totalPaid, currencyCode) },
                { label: "Advances", value: currency(ledger.data.totalAdvance, currencyCode) },
                { label: "Pending", value: currency(ledger.data.pendingAmount, currencyCode) },
              ].map((item) => (
                <div key={item.label} className="rounded-lg border border-line bg-surface-hover px-3 py-2">
                  <p className="text-[11px] uppercase tracking-wide text-muted">{item.label}</p>
                  <p className="num mt-1 text-[13px] font-semibold">{item.value}</p>
                </div>
              ))}
            </div>
            {ledger.data.lines.length === 0 ? (
              <p className="rounded-lg border border-line bg-surface-hover px-3 py-4 text-center text-xs text-muted">
                No salary, advance or bonus has been recorded for this employee yet.
              </p>
            ) : (
              <Table className="min-w-[560px]">
                <THead>
                  <tr>
                    <TH>Kind</TH>
                    <TH>Period</TH>
                    <TH align="right">Amount</TH>
                    <TH>Status</TH>
                    <TH>Paid at</TH>
                  </tr>
                </THead>
                <tbody>
                  {ledger.data.lines.map((line) => (
                    <TR key={line.id}>
                      <TD className="text-[12px]">
                        {line.kind === "Advance" ? "Salary advance" : line.kind}
                      </TD>
                      <TD className="num text-[12px] text-muted">{line.period ?? "—"}</TD>
                      <TD align="right" className="num text-[12px] font-medium">
                        {currency(line.amount, currencyCode)}
                      </TD>
                      <TD>
                        <StatusBadge status={line.status} />
                      </TD>
                      <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(line.paidAtUtc)}</TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </div>
        ) : null}
      </Modal>
    </div>
  );
}
