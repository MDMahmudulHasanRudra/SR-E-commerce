"use client";

import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { errorMessage } from "@/lib/hooks";
import type { Employee, EmployeeInput, SalaryKind, SalaryPayment } from "@/lib/types";
import { currency } from "@/lib/format";
import { useAuth } from "@/components/AuthProvider";
import { Button, Field, Input, Modal, Select, Switch, Textarea, useToast } from "@/components/ui";

function monthValue(value: Date = new Date()): string {
  return `${value.getFullYear()}-${String(value.getMonth() + 1).padStart(2, "0")}`;
}

export function EmployeeModal({
  open,
  employee,
  onClose,
  onSaved,
}: {
  open: boolean;
  employee: Employee | null;
  onClose: () => void;
  onSaved: (employee: Employee) => void;
}) {
  const { push } = useToast();
  const [form, setForm] = useState({
    name: "",
    designation: "",
    department: "",
    phone: "",
    email: "",
    joinedAt: "",
    monthlySalary: "0",
    isActive: true,
    address: "",
    notes: "",
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setError(null);
    setForm(
      employee
        ? {
            name: employee.name,
            designation: employee.designation ?? "",
            department: employee.department ?? "",
            phone: employee.phone ?? "",
            email: employee.email ?? "",
            joinedAt: employee.joinedAtUtc?.slice(0, 10) ?? "",
            monthlySalary: String(employee.monthlySalary),
            isActive: employee.isActive,
            address: employee.address ?? "",
            notes: employee.notes ?? "",
          }
        : {
            name: "",
            designation: "",
            department: "",
            phone: "",
            email: "",
            joinedAt: new Date().toISOString().slice(0, 10),
            monthlySalary: "0",
            isActive: true,
            address: "",
            notes: "",
          },
    );
  }, [open, employee]);

  async function save() {
    setError(null);
    if (!form.name.trim()) {
      setError("Employee name is required.");
      return;
    }
    const body: EmployeeInput = {
      name: form.name.trim(),
      phone: form.phone.trim() || null,
      email: form.email.trim() || null,
      designation: form.designation.trim() || null,
      department: form.department.trim() || null,
      joinedAtUtc: form.joinedAt ? new Date(`${form.joinedAt}T12:00:00`).toISOString() : null,
      monthlySalary: Math.max(0, Number(form.monthlySalary) || 0),
      isActive: form.isActive,
      address: form.address.trim() || null,
      notes: form.notes.trim() || null,
    };
    setBusy(true);
    try {
      const saved = await api<Employee>(employee ? `/api/v1/employees/${employee.id}` : "/api/v1/employees", {
        method: employee ? "PUT" : "POST",
        body,
      });
      push({ title: employee ? "Employee updated" : "Employee added", description: saved.name });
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
      title={employee ? `Edit ${employee.name}` : "Add employee"}
      description="Employee records hold the monthly salary used by Generate Payroll. Past salary history is never rewritten."
      size="lg"
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="primary" size="sm" onClick={save} loading={busy}>
            {employee ? "Save employee" : "Add employee"}
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        {error && (
          <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-[12px] text-rose-700">{error}</p>
        )}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Full name" required>
            <Input value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} placeholder="Rahim Uddin" />
          </Field>
          <Field label="Designation">
            <Input
              value={form.designation}
              onChange={(event) => setForm({ ...form, designation: event.target.value })}
              placeholder="Store keeper"
            />
          </Field>
          <Field label="Department">
            <Input
              value={form.department}
              onChange={(event) => setForm({ ...form, department: event.target.value })}
              placeholder="Operations"
            />
          </Field>
          <Field label="Monthly salary" hint="Used as the default amount when payroll is generated.">
            <Input
              type="number"
              min="0"
              step="0.01"
              value={form.monthlySalary}
              onChange={(event) => setForm({ ...form, monthlySalary: event.target.value })}
            />
          </Field>
          <Field label="Phone">
            <Input value={form.phone} onChange={(event) => setForm({ ...form, phone: event.target.value })} placeholder="+880…" />
          </Field>
          <Field label="Email">
            <Input
              type="email"
              value={form.email}
              onChange={(event) => setForm({ ...form, email: event.target.value })}
              placeholder="rahim@example.com"
            />
          </Field>
          <Field label="Joined on">
            <Input type="date" value={form.joinedAt} onChange={(event) => setForm({ ...form, joinedAt: event.target.value })} />
          </Field>
          <div className="pt-6">
            <Switch
              checked={form.isActive}
              onChange={(checked) => setForm({ ...form, isActive: checked })}
              label="Active employee"
              description="Inactive employees are skipped by Generate Payroll."
            />
          </div>
        </div>
        <Field label="Address">
          <Input value={form.address} onChange={(event) => setForm({ ...form, address: event.target.value })} placeholder="Street, city" />
        </Field>
        <Field label="Notes">
          <Textarea
            value={form.notes}
            onChange={(event) => setForm({ ...form, notes: event.target.value })}
            placeholder="Contract terms, references…"
            className="min-h-[64px]"
          />
        </Field>
      </div>
    </Modal>
  );
}

const KINDS: { value: SalaryKind; label: string }[] = [
  { value: "Salary", label: "Salary" },
  { value: "Advance", label: "Salary advance" },
  { value: "Bonus", label: "Bonus" },
];

export function SalaryModal({
  open,
  employees,
  onClose,
  onSaved,
}: {
  open: boolean;
  employees: Employee[];
  onClose: () => void;
  onSaved: (row: SalaryPayment) => void;
}) {
  const { push } = useToast();
  const { session } = useAuth();
  const [employeeId, setEmployeeId] = useState("");
  const [kind, setKind] = useState<SalaryKind>("Salary");
  const [period, setPeriod] = useState(monthValue());
  const [amount, setAmount] = useState("0");
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const currencyCode = session?.user.currencyCode ?? "USD";

  useEffect(() => {
    if (!open) return;
    setError(null);
    setEmployeeId("");
    setKind("Salary");
    setPeriod(monthValue());
    setAmount("0");
    setNote("");
  }, [open]);

  function pickEmployee(id: string) {
    setEmployeeId(id);
    const employee = employees.find((item) => item.id === id);
    if (employee && kind === "Salary" && !Number(amount)) setAmount(String(employee.monthlySalary));
  }

  async function save() {
    setError(null);
    if (!employeeId) {
      setError("Choose an employee.");
      return;
    }
    if ((Number(amount) || 0) <= 0) {
      setError("Amount must be greater than zero.");
      return;
    }
    if (kind === "Salary" && !/^\d{4}-(0[1-9]|1[0-2])$/.test(period)) {
      setError("Choose the payroll month (yyyy-MM).");
      return;
    }
    setBusy(true);
    try {
      const row = await api<SalaryPayment>("/api/v1/salaries", {
        method: "POST",
        body: {
          employeeId,
          kind,
          period: kind === "Salary" ? period : null,
          amount: Number(amount) || 0,
          note: note.trim() || null,
        },
      });
      push({ title: `${KINDS.find((k) => k.value === kind)?.label ?? kind} recorded`, description: `${row.employeeName} · ${currency(row.amount, currencyCode)}` });
      onSaved(row);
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
      title="Record salary, advance or bonus"
      description="Rows stay Pending until paid. Paying a row books an Expense so cash, bank, expense summaries and profit & loss all agree."
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="primary" size="sm" onClick={save} loading={busy}>
            Record row
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        {error && (
          <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-[12px] text-rose-700">{error}</p>
        )}
        <Field label="Employee" required>
          <Select value={employeeId} onChange={(event) => pickEmployee(event.target.value)}>
            <option value="">Select an employee…</option>
            {employees.map((employee) => (
              <option key={employee.id} value={employee.id}>
                {employee.name}
                {employee.designation ? ` · ${employee.designation}` : ""}
              </option>
            ))}
          </Select>
        </Field>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Kind">
            <Select
              value={kind}
              onChange={(event) => {
                const next = event.target.value as SalaryKind;
                setKind(next);
                const employee = employees.find((item) => item.id === employeeId);
                if (next === "Salary" && employee) setAmount(String(employee.monthlySalary));
              }}
            >
              {KINDS.map((option) => (
                <option key={option.value} value={option.value}>
                  {option.label}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Payroll month" hint={kind === "Salary" ? "One salary row per employee per month." : "Advances and bonuses have no month."}>
            <Input
              type="month"
              value={kind === "Salary" ? period : ""}
              disabled={kind !== "Salary"}
              onChange={(event) => setPeriod(event.target.value)}
            />
          </Field>
          <Field label="Amount" required>
            <Input type="number" min="0" step="0.01" value={amount} onChange={(event) => setAmount(event.target.value)} />
          </Field>
        </div>
        <Field label="Note">
          <Input value={note} onChange={(event) => setNote(event.target.value)} placeholder="Medical advance, Eid bonus…" />
        </Field>
      </div>
    </Modal>
  );
}

export function PaySalaryModal({
  open,
  row,
  onClose,
  onPaid,
}: {
  open: boolean;
  row: SalaryPayment | null;
  onClose: () => void;
  onPaid: (row: SalaryPayment) => void;
}) {
  const { push } = useToast();
  const [method, setMethod] = useState("cash");
  const [paidAt, setPaidAt] = useState(new Date().toISOString().slice(0, 10));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setMethod("cash");
    setPaidAt(new Date().toISOString().slice(0, 10));
    setError(null);
  }, [open]);

  async function pay() {
    if (!row) return;
    setError(null);
    setBusy(true);
    try {
      const paid = await api<SalaryPayment>(`/api/v1/salaries/${row.id}/pay`, {
        method: "POST",
        body: {
          method,
          paidAtUtc: paidAt ? new Date(`${paidAt}T12:00:00`).toISOString() : null,
        },
      });
      push({ title: "Salary paid", description: `${row.employeeName} · ${method}` });
      onPaid(paid);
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
      title="Pay salary"
      description="Paying records one Expense in the chosen account. The employee ledger links back to it."
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="primary" size="sm" onClick={pay} loading={busy}>
            Pay {row?.kind === "Advance" ? "advance" : row?.kind === "Bonus" ? "bonus" : "salary"}
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        {error && (
          <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-[12px] text-rose-700">{error}</p>
        )}
        {row && (
          <div className="rounded-lg border border-line bg-surface-hover px-3 py-2.5 text-[12px]">
            <div className="flex justify-between">
              <span className="text-muted">Employee</span>
              <span className="font-medium text-ink">{row.employeeName}</span>
            </div>
            <div className="mt-1 flex justify-between">
              <span className="text-muted">Kind</span>
              <span className="font-medium text-ink">{row.kind}{row.period ? ` · ${row.period}` : ""}</span>
            </div>
            <div className="mt-1 flex justify-between">
              <span className="text-muted">Amount</span>
              <span className="num font-semibold text-ink">{row.amount.toFixed(2)}</span>
            </div>
          </div>
        )}
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label="Paid from">
            <Select value={method} onChange={(event) => setMethod(event.target.value)}>
              <option value="cash">Cash</option>
              <option value="bank">Bank</option>
              <option value="card">Card</option>
              <option value="mobile">Mobile banking</option>
            </Select>
          </Field>
          <Field label="Paid on">
            <Input type="date" value={paidAt} onChange={(event) => setPaidAt(event.target.value)} />
          </Field>
        </div>
      </div>
    </Modal>
  );
}

export function GeneratePayrollModal({
  open,
  onClose,
  onGenerated,
}: {
  open: boolean;
  onClose: () => void;
  onGenerated: (count: number) => void;
}) {
  const { push } = useToast();
  const [period, setPeriod] = useState(monthValue());
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    setPeriod(monthValue());
    setError(null);
  }, [open]);

  async function generate() {
    if (!/^\d{4}-(0[1-9]|1[0-2])$/.test(period)) {
      setError("Choose a payroll month (yyyy-MM).");
      return;
    }
    setBusy(true);
    setError(null);
    try {
      const rows = await api<SalaryPayment[]>("/api/v1/salaries/generate", {
        method: "POST",
        body: { period },
      });
      push({
        title: rows.length > 0 ? "Payroll generated" : "Nothing to generate",
        description:
          rows.length > 0
            ? `${rows.length} pending salary row(s) for ${period}.`
            : `Every active employee already has a salary row for ${period}.`,
      });
      onGenerated(rows.length);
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
      title="Generate payroll"
      description="Creates one pending salary row per active employee with a monthly salary. Employees who already have that month are skipped."
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="primary" size="sm" onClick={generate} loading={busy}>
            Generate
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        {error && (
          <p className="rounded-lg border border-rose-200 bg-rose-50 px-3 py-2 text-[12px] text-rose-700">{error}</p>
        )}
        <Field label="Payroll month" required>
          <Input type="month" value={period} onChange={(event) => setPeriod(event.target.value)} />
        </Field>
      </div>
    </Modal>
  );
}
