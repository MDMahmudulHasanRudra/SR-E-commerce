"use client";

import { useEffect, useMemo, useState } from "react";
import { api } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type {
  AccountHead,
  ApprovalRequest,
  Batch,
  CapitalEntry,
  CapitalSummary,
  ChinaLedgerSummary,
  ComputedReconciliationLine,
  CustomerLedger,
  ExchangeRate,
  FundTransfer,
  ImportPipelineLine,
  MarketDueSummary,
  Reconciliation,
  RolePermission,
  Shipment,
  SupplierLedger,
  Warehouse,
} from "@/lib/types";
import { currency, date, dateTime, number, statusLabel } from "@/lib/format";
import { hasMinRole } from "@/lib/permissions";
import { useAuth } from "@/components/AuthProvider";
import { Icon } from "@/components/icons";
import {
  Badge,
  Button,
  Card,
  ConfirmModal,
  EmptyState,
  ErrorState,
  Field,
  Input,
  Modal,
  PageHeader,
  Select,
  StatusBadge,
  TD,
  TH,
  THead,
  TR,
  Table,
  TableSkeleton,
  Tabs,
  Textarea,
  useToast,
} from "@/components/ui";

type Tab =
  | "pipeline"
  | "due"
  | "china"
  | "recon"
  | "capital"
  | "shipments"
  | "batches"
  | "rates"
  | "heads"
  | "approvals"
  | "permissions";

const shipmentStatuses = ["Planned", "InTransit", "Arrived", "PartiallyReceived", "Received", "Cancelled"];
const costCategories = ["Freight", "Customs", "Clearance", "Other"];
const accountTypes = ["Income", "Expense", "Cash", "Bank", "Other"];
const permissionFlags = ["canView", "canAdd", "canEdit", "canApprove", "canExport", "canDelete"] as const;
type PermissionFlag = (typeof permissionFlags)[number];

const emptyRate = { fromCurrency: "RMB", toCurrency: "BDT", rate: "", effectiveDate: "", isDefault: true, note: "" };
const emptyHead = { type: "Expense", name: "", code: "", isActive: true };
const emptyShipment = { purchaseOrderId: "", mode: "Sea", reference: "", vesselOrFlight: "", expectedArrival: "", remarks: "" };

export default function LedgerPage() {
  const { push } = useToast();
  const { session } = useAuth();
  const canManage = hasMinRole(session?.user.role, "Manager");
  const canAdmin = hasMinRole(session?.user.role, "Admin");

  const [tab, setTab] = useState<Tab>("pipeline");

  const pipeline = useApi<ImportPipelineLine[]>("/api/v1/import/pipeline");
  const marketDue = useApi<MarketDueSummary>("/api/v1/market-due");
  const chinaLedger = useApi<ChinaLedgerSummary>("/api/v1/china-ledger");
  const reconList = useApi<Reconciliation[]>("/api/v1/reconciliations");
  const capitalSummary = useApi<CapitalSummary>("/api/v1/capital/summary");
  const capitalEntries = useApi<CapitalEntry[]>("/api/v1/capital-entries");
  const transfers = useApi<FundTransfer[]>("/api/v1/fund-transfers");
  const warehouses = useApi<Warehouse[]>("/api/v1/warehouses");
  const shipments = useApi<Shipment[]>("/api/v1/shipments");
  const batches = useApi<Batch[]>("/api/v1/batches");
  const rates = useApi<ExchangeRate[]>("/api/v1/exchange-rates");
  const heads = useApi<AccountHead[]>("/api/v1/account-heads");
  const approvals = useApi<ApprovalRequest[]>("/api/v1/approvals");
  const permissions = useApi<RolePermission[]>("/api/v1/role-permissions");
  const purchaseOrders = useApi<{ items: { id: string; poNumber: string }[] }>("/api/v1/purchase-orders?pageSize=200");

  const [rateOpen, setRateOpen] = useState(false);
  const [rateForm, setRateForm] = useState(emptyRate);
  const [rateBusy, setRateBusy] = useState(false);

  const [headOpen, setHeadOpen] = useState(false);
  const [headEditing, setHeadEditing] = useState<string | null>(null);
  const [headForm, setHeadForm] = useState(emptyHead);
  const [headBusy, setHeadBusy] = useState(false);
  const [headDelete, setHeadDelete] = useState<AccountHead | null>(null);

  const [shipmentOpen, setShipmentOpen] = useState(false);
  const [shipmentForm, setShipmentForm] = useState(emptyShipment);
  const [shipmentBusy, setShipmentBusy] = useState(false);
  const [detailId, setDetailId] = useState<string | null>(null);

  const [costOpen, setCostOpen] = useState(false);
  const [costShipmentId, setCostShipmentId] = useState("");
  const [costForm, setCostForm] = useState({ category: "Freight", amount: "", currency: "BDT", note: "" });
  const [costBusy, setCostBusy] = useState(false);

  const [decisionBusy, setDecisionBusy] = useState<string | null>(null);
  const [permBusy, setPermBusy] = useState<string | null>(null);

  const [linesOpen, setLinesOpen] = useState(false);
  const [linesShipmentId, setLinesShipmentId] = useState("");
  const [linesPoId, setLinesPoId] = useState("");
  const [shipLines, setShipLines] = useState<Record<string, string>>({});
  const [linesBusy, setLinesBusy] = useState(false);

  const detail = useApi<Shipment>(detailId ? `/api/v1/shipments/${detailId}` : null);

  const [customerLedgerId, setCustomerLedgerId] = useState<string | null>(null);
  const [supplierLedgerId, setSupplierLedgerId] = useState<string | null>(null);
  const customerLedger = useApi<CustomerLedger>(
    customerLedgerId ? `/api/v1/customer-ledgers/${customerLedgerId}` : null,
  );
  const supplierLedger = useApi<SupplierLedger>(
    supplierLedgerId ? `/api/v1/suppliers/${supplierLedgerId}/ledger` : null,
  );

  // Capital & fund (spec §15)
  const [capitalOpen, setCapitalOpen] = useState(false);
  const [capitalForm, setCapitalForm] = useState({
    type: "AdditionalCapital",
    amount: "",
    method: "bank",
    party: "",
    note: "",
  });
  const [capitalBusy, setCapitalBusy] = useState(false);
  const [capitalDelete, setCapitalDelete] = useState<CapitalEntry | null>(null);

  const [transferOpen, setTransferOpen] = useState(false);
  const [transferForm, setTransferForm] = useState({ fromId: "", toId: "", amount: "", reference: "" });
  const [transferBusy, setTransferBusy] = useState(false);

  // Daily stock reconciliation (spec §12)
  const [reconDate, setReconDate] = useState(new Date().toISOString().slice(0, 10));
  const [reconWarehouse, setReconWarehouse] = useState("");
  const [reconNotes, setReconNotes] = useState("");
  const [reconComputed, setReconComputed] = useState<ComputedReconciliationLine[] | null>(null);
  const [reconCounts, setReconCounts] = useState<
    Record<string, { count: string; reason: string }>
  >({});
  const [reconBusy, setReconBusy] = useState(false);
  const [reconLoadBusy, setReconLoadBusy] = useState(false);
  const [reconDecide, setReconDecide] = useState<{ recon: Reconciliation; status: "Approved" | "Rejected" } | null>(null);
  const [reconNote, setReconNote] = useState("");

  const poOptions = useMemo(() => purchaseOrders.data?.items ?? [], [purchaseOrders.data]);
  const pendingCount = (approvals.data ?? []).filter((a) => a.status === "Pending").length;

  useEffect(() => {
    if (detailId) void detail.reload();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [detailId]);

  useEffect(() => {
    if (customerLedgerId) void customerLedger.reload();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [customerLedgerId]);

  useEffect(() => {
    if (supplierLedgerId) void supplierLedger.reload();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [supplierLedgerId]);

  useEffect(() => {
    if (!reconWarehouse && warehouses.data && warehouses.data.length > 0)
      setReconWarehouse(warehouses.data[0].id);
  }, [warehouses.data, reconWarehouse]);

  async function saveRate() {
    const rate = Number(rateForm.rate);
    if (!Number.isFinite(rate) || rate <= 0) {
      push({ tone: "error", title: "Enter a valid exchange rate" });
      return;
    }
    setRateBusy(true);
    try {
      await api("/api/v1/exchange-rates", {
        method: "POST",
        body: {
          fromCurrency: rateForm.fromCurrency,
          toCurrency: rateForm.toCurrency,
          rate,
          effectiveDate: rateForm.effectiveDate || new Date().toISOString(),
          isDefault: rateForm.isDefault,
          note: rateForm.note || null,
        },
      });
      await rates.reload();
      push({ title: "Exchange rate recorded", description: `1 ${rateForm.fromCurrency} = ${rate} ${rateForm.toCurrency}` });
      setRateOpen(false);
      setRateForm(emptyRate);
    } catch (cause) {
      push({ tone: "error", title: "Could not save rate", description: errorMessage(cause) });
    } finally {
      setRateBusy(false);
    }
  }

  async function saveHead() {
    if (!headForm.name.trim()) {
      push({ tone: "error", title: "Account head name is required" });
      return;
    }
    setHeadBusy(true);
    try {
      await api(headEditing ? `/api/v1/account-heads/${headEditing}` : "/api/v1/account-heads", {
        method: headEditing ? "PUT" : "POST",
        body: { type: headForm.type, name: headForm.name.trim(), code: headForm.code || null, isActive: headForm.isActive },
      });
      await heads.reload();
      push({ title: headEditing ? "Account head updated" : "Account head created" });
      setHeadOpen(false);
    } catch (cause) {
      push({ tone: "error", title: "Could not save account head", description: errorMessage(cause) });
    } finally {
      setHeadBusy(false);
    }
  }

  async function deleteHead() {
    if (!headDelete) return;
    try {
      await api(`/api/v1/account-heads/${headDelete.id}`, { method: "DELETE" });
      await heads.reload();
      push({ title: "Account head removed" });
      setHeadDelete(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not remove", description: errorMessage(cause) });
    }
  }

  async function saveShipment() {
    if (!shipmentForm.purchaseOrderId) {
      push({ tone: "error", title: "Choose a purchase order" });
      return;
    }
    if (!shipmentForm.reference.trim()) {
      push({ tone: "error", title: "Shipment reference is required" });
      return;
    }
    setShipmentBusy(true);
    try {
      const created = await api<Shipment>("/api/v1/shipments", {
        method: "POST",
        body: {
          purchaseOrderId: shipmentForm.purchaseOrderId,
          mode: shipmentForm.mode,
          reference: shipmentForm.reference.trim(),
          vesselOrFlight: shipmentForm.vesselOrFlight || null,
          shippedDateUtc: null,
          expectedArrivalUtc: shipmentForm.expectedArrival ? new Date(shipmentForm.expectedArrival).toISOString() : null,
          remarks: shipmentForm.remarks || null,
        },
      });
      await shipments.reload();
      push({ title: "Shipment created", description: created.reference });
      setShipmentOpen(false);
      setShipmentForm(emptyShipment);
      setDetailId(created.id);
    } catch (cause) {
      push({ tone: "error", title: "Could not create shipment", description: errorMessage(cause) });
    } finally {
      setShipmentBusy(false);
    }
  }

  async function setShipmentStatus(shipment: Shipment, status: string) {
    try {
      await api(`/api/v1/shipments/${shipment.id}/status`, { method: "POST", body: { status } });
      await shipments.reload();
      if (detailId === shipment.id) await detail.reload();
      push({ title: `Shipment marked ${statusLabel(status)}` });
    } catch (cause) {
      push({ tone: "error", title: "Could not update status", description: errorMessage(cause) });
    }
  }

  async function addCost() {
    const amount = Number(costForm.amount);
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid amount" });
      return;
    }
    setCostBusy(true);
    try {
      await api(`/api/v1/shipments/${costShipmentId}/costs`, {
        method: "POST",
        body: {
          category: costForm.category,
          amount,
          currency: costForm.currency,
          fxRate: null,
          note: costForm.note || null,
        },
      });
      await shipments.reload();
      if (detailId) await detail.reload();
      await batches.reload();
      push({ title: "Cost added", description: "Unsold lot costs have been reallocated." });
      setCostOpen(false);
      setCostForm({ category: "Freight", amount: "", currency: "BDT", note: "" });
    } catch (cause) {
      push({ tone: "error", title: "Could not add cost", description: errorMessage(cause) });
    } finally {
      setCostBusy(false);
    }
  }

  function openShipLines(shipment: Shipment) {
    setLinesShipmentId(shipment.id);
    setLinesPoId(shipment.purchaseOrderId);
    setShipLines({});
    setLinesOpen(true);
  }

  async function shipLinesSubmit() {
    const payload = Object.entries(shipLines)
      .filter(([, qty]) => Number(qty) > 0)
      .map(([itemId, qty]) => ({ purchaseOrderItemId: itemId, quantity: Math.floor(Number(qty)), note: null }));
    if (payload.length === 0) {
      push({ tone: "error", title: "Enter a quantity to ship" });
      return;
    }
    setLinesBusy(true);
    try {
      await api(`/api/v1/shipments/${linesShipmentId}/lines`, { method: "POST", body: payload });
      await Promise.all([shipments.reload(), pipeline.reload()]);
      if (detailId) await detail.reload();
      push({ title: "Shipment lines recorded", description: "Ordered, shipped and in-transit counts updated." });
      setLinesOpen(false);
    } catch (cause) {
      push({ tone: "error", title: "Could not record shipment lines", description: errorMessage(cause) });
    } finally {
      setLinesBusy(false);
    }
  }

  const pipelineLines = useMemo(() => pipeline.data ?? [], [pipeline.data]);
  const poPipelineLines = useMemo(
    () => pipelineLines.filter((line) => line.purchaseOrderId === linesPoId),
    [pipelineLines, linesPoId],
  );

  async function saveCapital() {
    const amount = Number(capitalForm.amount);
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid amount" });
      return;
    }
    setCapitalBusy(true);
    try {
      await api("/api/v1/capital-entries", {
        method: "POST",
        body: {
          type: capitalForm.type,
          amount,
          method: capitalForm.method,
          party: capitalForm.party || null,
          note: capitalForm.note || null,
        },
      });
      await Promise.all([capitalEntries.reload(), capitalSummary.reload()]);
      push({ title: "Capital entry recorded" });
      setCapitalOpen(false);
      setCapitalForm({ type: "AdditionalCapital", amount: "", method: "bank", party: "", note: "" });
    } catch (cause) {
      push({ tone: "error", title: "Could not record entry", description: errorMessage(cause) });
    } finally {
      setCapitalBusy(false);
    }
  }

  async function removeCapital() {
    if (!capitalDelete) return;
    try {
      await api(`/api/v1/capital-entries/${capitalDelete.id}`, { method: "DELETE" });
      await Promise.all([capitalEntries.reload(), capitalSummary.reload()]);
      push({ title: "Capital entry removed" });
      setCapitalDelete(null);
    } catch (cause) {
      push({ tone: "error", title: "Could not remove entry", description: errorMessage(cause) });
    }
  }

  async function saveTransfer() {
    const amount = Number(transferForm.amount);
    if (!Number.isFinite(amount) || amount <= 0) {
      push({ tone: "error", title: "Enter a valid amount" });
      return;
    }
    if (!transferForm.fromId || !transferForm.toId || transferForm.fromId === transferForm.toId) {
      push({ tone: "error", title: "Choose two different account heads" });
      return;
    }
    setTransferBusy(true);
    try {
      await api("/api/v1/fund-transfers", {
        method: "POST",
        body: {
          fromAccountHeadId: transferForm.fromId,
          toAccountHeadId: transferForm.toId,
          amount,
          reference: transferForm.reference || null,
        },
      });
      await Promise.all([transfers.reload(), capitalSummary.reload()]);
      push({ title: "Fund transferred" });
      setTransferOpen(false);
      setTransferForm({ fromId: "", toId: "", amount: "", reference: "" });
    } catch (cause) {
      push({ tone: "error", title: "Could not transfer", description: errorMessage(cause) });
    } finally {
      setTransferBusy(false);
    }
  }

  const cashBankHeads = useMemo(
    () => (heads.data ?? []).filter((h) => h.type === "Cash" || h.type === "Bank"),
    [heads.data],
  );

  async function loadReconSheet() {
    if (!reconWarehouse) {
      push({ tone: "error", title: "Choose a warehouse" });
      return;
    }
    setReconLoadBusy(true);
    try {
      const lines = await api<ComputedReconciliationLine[]>(
        `/api/v1/reconciliations/compute?date=${reconDate}&warehouseId=${reconWarehouse}`,
      );
      setReconComputed(lines);
      setReconCounts(
        Object.fromEntries(
          lines.map((l) => [l.variantId, { count: String(l.expectedClosing), reason: "" }]),
        ),
      );
    } catch (cause) {
      push({ tone: "error", title: "Could not compute count sheet", description: errorMessage(cause) });
    } finally {
      setReconLoadBusy(false);
    }
  }

  async function saveRecon() {
    if (!reconComputed || !reconWarehouse) return;
    const lines = reconComputed
      .filter((l) => reconCounts[l.variantId]?.count !== "")
      .map((l) => ({
        variantId: l.variantId,
        physicalCount: Math.floor(Number(reconCounts[l.variantId]?.count ?? 0)),
        reason: reconCounts[l.variantId]?.reason || null,
        responsibleUserId: null,
      }));
    if (lines.length === 0) {
      push({ tone: "error", title: "Enter at least one physical count" });
      return;
    }
    setReconBusy(true);
    try {
      const created = await api<Reconciliation>("/api/v1/reconciliations", {
        method: "POST",
        body: { dateUtc: reconDate, warehouseId: reconWarehouse, notes: reconNotes || null, lines },
      });
      await reconList.reload();
      setReconComputed(null);
      setReconCounts({});
      setReconNotes("");
      push({
        title: created.status === "Approved" ? "Count reconciled — no discrepancy" : "Count submitted for approval",
        description:
          created.status === "Approved"
            ? undefined
            : `Difference: ${created.totalDifference > 0 ? "+" : ""}${created.totalDifference} units`,
      });
    } catch (cause) {
      push({ tone: "error", title: "Could not save reconciliation", description: errorMessage(cause) });
    } finally {
      setReconBusy(false);
    }
  }

  async function decideRecon() {
    if (!reconDecide) return;
    setReconBusy(true);
    try {
      await api(`/api/v1/reconciliations/${reconDecide.recon.id}/decide`, {
        method: "POST",
        body: { status: reconDecide.status, note: reconNote || null },
      });
      await Promise.all([reconList.reload(), approvals.reload()]);
      push({ title: `Reconciliation ${reconDecide.status.toLowerCase()}` });
      setReconDecide(null);
      setReconNote("");
    } catch (cause) {
      push({ tone: "error", title: "Could not decide", description: errorMessage(cause) });
    } finally {
      setReconBusy(false);
    }
  }

  async function decide(approval: ApprovalRequest, status: "Approved" | "Rejected") {
    setDecisionBusy(approval.id);
    try {
      await api(`/api/v1/approvals/${approval.id}/decide`, { method: "POST", body: { status, note: null } });
      await Promise.all([approvals.reload(), reconList.reload()]);
      push({ title: `Request ${status.toLowerCase()}` });
    } catch (cause) {
      push({ tone: "error", title: "Could not decide", description: errorMessage(cause) });
    } finally {
      setDecisionBusy(null);
    }
  }

  async function togglePermission(row: RolePermission, flag: PermissionFlag) {
    setPermBusy(`${row.id}-${flag}`);
    try {
      await api("/api/v1/role-permissions", {
        method: "PUT",
        body: {
          role: row.role,
          module: row.module,
          canView: flag === "canView" ? !row.canView : row.canView,
          canAdd: flag === "canAdd" ? !row.canAdd : row.canAdd,
          canEdit: flag === "canEdit" ? !row.canEdit : row.canEdit,
          canApprove: flag === "canApprove" ? !row.canApprove : row.canApprove,
          canExport: flag === "canExport" ? !row.canExport : row.canExport,
          canDelete: flag === "canDelete" ? !row.canDelete : row.canDelete,
        },
      });
      await permissions.reload();
    } catch (cause) {
      push({ tone: "error", title: "Could not update permission", description: errorMessage(cause) });
    } finally {
      setPermBusy(null);
    }
  }

  const shipmentList = shipments.data ?? [];

  return (
    <div className="space-y-5">
      <PageHeader
        title="Ledger"
        description="Shipments and landed cost, batch/lot inventory, currency rates, account heads, approvals and role permissions."
      >
        <Button variant="primary" icon="plus" onClick={() => setShipmentOpen(true)} disabled={!canManage}>
          New shipment
        </Button>
      </PageHeader>

      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Shipments</p>
          <p className="num mt-1 text-xl font-semibold leading-none">{number(shipmentList.length)}</p>
          <p className="mt-1 text-[12px] text-muted">Sea and air</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Open lots</p>
          <p className="num mt-1 text-xl font-semibold leading-none">
            {number((batches.data ?? []).filter((b) => b.quantityRemaining > 0).length)}
          </p>
          <p className="mt-1 text-[12px] text-muted">With remaining quantity</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Stock at landed cost</p>
          <p className="num mt-1 text-xl font-semibold leading-none">
            {currency(
              (batches.data ?? []).reduce((sum, b) => sum + b.quantityRemaining * b.landedCostPerUnit, 0),
              "BDT",
            )}
          </p>
          <p className="mt-1 text-[12px] text-muted">Unsold lots only</p>
        </Card>
        <Card className="px-4 py-3.5">
          <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Pending approvals</p>
          <p className={`num mt-1 text-xl font-semibold leading-none ${pendingCount > 0 ? "text-amber-700" : "text-ink"}`}>
            {number(pendingCount)}
          </p>
          <p className="mt-1 text-[12px] text-muted">Awaiting a decision</p>
        </Card>
      </div>

      <Card>
        <div className="border-b border-line p-3.5">
          <Tabs
            value={tab}
            onChange={(value) => setTab(value as Tab)}
            tabs={[
              { value: "pipeline", label: "Import tracking", count: pipelineLines.length },
              { value: "due", label: "Market due", count: marketDue.data?.customerCount ?? 0 },
              { value: "china", label: "China ledger", count: chinaLedger.data?.rows.length ?? 0 },
              { value: "recon", label: "Reconciliation", count: reconList.data?.length ?? 0 },
              { value: "capital", label: "Capital & fund", count: capitalSummary.data?.entryCount ?? 0 },
              { value: "shipments", label: "Shipments", count: shipmentList.length },
              { value: "batches", label: "Batches & landed cost", count: batches.data?.length ?? 0 },
              { value: "rates", label: "Exchange rates", count: rates.data?.length ?? 0 },
              { value: "heads", label: "Account heads", count: heads.data?.length ?? 0 },
              { value: "approvals", label: "Approvals", count: pendingCount },
              { value: "permissions", label: "Role permissions", count: permissions.data?.length ?? 0 },
            ]}
          />
        </div>

        {tab === "pipeline" &&
          (pipeline.loading ? (
            <TableSkeleton rows={7} columns={7} />
          ) : pipeline.error ? (
            <ErrorState message={pipeline.error.message} onRetry={pipeline.reload} />
          ) : pipelineLines.length === 0 ? (
            <EmptyState
              icon="truck"
              title="No import orders in progress"
              description="Confirmed purchase orders appear here with their ordered, shipped, in-transit and received quantities."
            />
          ) : (
            <>
              <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-4">
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Ordered</p>
                  <p className="num mt-1 text-lg font-semibold">
                    {number(pipelineLines.reduce((sum, l) => sum + l.quantityOrdered, 0))}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Shipped</p>
                  <p className="num mt-1 text-lg font-semibold text-blue-600">
                    {number(pipelineLines.reduce((sum, l) => sum + l.quantityShipped, 0))}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">In transit</p>
                  <p className="num mt-1 text-lg font-semibold text-amber-700">
                    {number(pipelineLines.reduce((sum, l) => sum + l.quantityInTransit, 0))}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Received</p>
                  <p className="num mt-1 text-lg font-semibold text-emerald-700">
                    {number(pipelineLines.reduce((sum, l) => sum + l.quantityReceived, 0))}
                  </p>
                </div>
              </div>
              <Table className="min-w-[940px]">
                <THead>
                  <tr>
                    <TH>PO</TH>
                    <TH>Supplier</TH>
                    <TH>Product</TH>
                    <TH align="right">Ordered</TH>
                    <TH align="right">Shipped</TH>
                    <TH align="right">In transit</TH>
                    <TH align="right">Received</TH>
                    <TH>Stage</TH>
                  </tr>
                </THead>
                <tbody>
                  {pipelineLines.map((line) => (
                    <TR key={line.purchaseOrderItemId}>
                      <TD className="font-mono text-[12px] font-medium">{line.poNumber}</TD>
                      <TD className="max-w-[150px] truncate text-[12px] text-ink-soft">{line.supplierName}</TD>
                      <TD className="max-w-[200px] truncate text-[12px]">
                        {line.productName}
                        <span className="ml-1.5 font-mono text-[11px] text-muted">{line.sku}</span>
                      </TD>
                      <TD align="right" className="num text-[12.5px]">{number(line.quantityOrdered)}</TD>
                      <TD align="right" className="num text-[12.5px] font-medium text-blue-600">
                        {number(line.quantityShipped)}
                      </TD>
                      <TD align="right" className="num text-[12.5px] font-medium text-amber-700">
                        {number(line.quantityInTransit)}
                      </TD>
                      <TD align="right" className="num text-[12.5px] font-medium text-emerald-700">
                        {number(line.quantityReceived)}
                      </TD>
                      <TD>
                        <div className="flex items-center gap-2">
                          <StatusBadge status={line.shipmentStatus} />
                          <div className="h-1.5 w-16 overflow-hidden rounded-full bg-line">
                            <div
                              className="h-full rounded-full bg-emerald-500 transition-all"
                              style={{
                                width: `${line.quantityOrdered > 0 ? Math.min(100, (line.quantityReceived / line.quantityOrdered) * 100) : 0}%`,
                              }}
                            />
                          </div>
                        </div>
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            </>
          ))}

        {tab === "due" &&
          (marketDue.loading ? (
            <TableSkeleton rows={6} columns={6} />
          ) : marketDue.error ? (
            <ErrorState message={marketDue.error.message} onRetry={marketDue.reload} />
          ) : (marketDue.data?.rows.length ?? 0) === 0 ? (
            <EmptyState
              icon="wallet"
              title="No outstanding customer balances"
              description="Every customer order is fully paid. Unpaid and partially paid orders appear here."
            />
          ) : (
            <>
              <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-4">
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Total outstanding</p>
                  <p className="num mt-1 text-lg font-semibold text-rose-700">
                    {currency(marketDue.data?.totalOutstanding ?? 0)}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Customers due</p>
                  <p className="num mt-1 text-lg font-semibold">{number(marketDue.data?.customerCount ?? 0)}</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Invoiced</p>
                  <p className="num mt-1 text-lg font-semibold">{currency(marketDue.data?.totalInvoiced ?? 0)}</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Received</p>
                  <p className="num mt-1 text-lg font-semibold text-emerald-700">
                    {currency(marketDue.data?.totalReceived ?? 0)}
                  </p>
                </div>
              </div>

              <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-4">
                {(marketDue.data?.ageing ?? []).map((bucket) => (
                  <div key={bucket.bucket} className="rounded-lg bg-surface-hover px-3 py-2.5">
                    <div className="flex items-baseline justify-between gap-2">
                      <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">{bucket.bucket}</p>
                      <p className="text-[12px] text-muted">{number(bucket.count)} cust.</p>
                    </div>
                    <p className="num mt-1 text-base font-semibold">{currency(bucket.amount)}</p>
                  </div>
                ))}
              </div>

              <Table className="min-w-[760px]">
                <THead>
                  <tr>
                    <TH>Customer</TH>
                    <TH align="right">Orders</TH>
                    <TH align="right">Invoiced</TH>
                    <TH align="right">Received</TH>
                    <TH align="right">Outstanding</TH>
                    <TH>Oldest due</TH>
                    <TH />
                  </tr>
                </THead>
                <tbody>
                  {(marketDue.data?.rows ?? []).map((row) => (
                    <TR key={row.customerId ?? row.customerName} onClick={() => row.customerId && setCustomerLedgerId(row.customerId)}>
                      <TD className="text-[12.5px] font-medium">{row.customerName}</TD>
                      <TD align="right" className="num text-[12.5px]">{number(row.orderCount)}</TD>
                      <TD align="right" className="num text-[12.5px]">{currency(row.invoiced)}</TD>
                      <TD align="right" className="num text-[12.5px] text-emerald-700">{currency(row.received)}</TD>
                      <TD align="right" className="num text-[12.5px] font-semibold text-rose-700">
                        {currency(row.outstanding)}
                      </TD>
                      <TD className="text-[12px] text-ink-soft">
                        {row.oldestDueUtc ? date(row.oldestDueUtc) : "—"}
                      </TD>
                      <TD align="right">
                        {row.customerId && (
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="receipt"
                            onClick={(event) => {
                              event.stopPropagation();
                              setCustomerLedgerId(row.customerId);
                            }}
                          >
                            Ledger
                          </Button>
                        )}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            </>
          ))}

        {tab === "china" &&
          (chinaLedger.loading ? (
            <TableSkeleton rows={6} columns={6} />
          ) : chinaLedger.error ? (
            <ErrorState message={chinaLedger.error.message} onRetry={chinaLedger.reload} />
          ) : (chinaLedger.data?.rows.length ?? 0) === 0 ? (
            <EmptyState
              icon="globe"
              title="No supplier balances"
              description="Supplier bills and RMB payments appear here with their frozen exchange rates."
            />
          ) : (
            <>
              <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-4">
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">RMB billed</p>
                  <p className="num mt-1 text-lg font-semibold">¥{number(chinaLedger.data?.totalRmbBilled ?? 0)}</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">RMB paid</p>
                  <p className="num mt-1 text-lg font-semibold text-emerald-700">
                    ¥{number(chinaLedger.data?.totalRmbPaid ?? 0)}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">RMB outstanding</p>
                  <p className="num mt-1 text-lg font-semibold text-rose-700">
                    ¥{number(chinaLedger.data?.totalRmbOutstanding ?? 0)}
                  </p>
                  <p className="mt-0.5 text-[12px] text-muted">
                    ≈ {currency(chinaLedger.data?.totalBdtOutstanding ?? 0)} · rate{" "}
                    {chinaLedger.data?.defaultRate ?? 1}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Suppliers</p>
                  <p className="num mt-1 text-lg font-semibold">{number(chinaLedger.data?.rows.length ?? 0)}</p>
                </div>
              </div>

              <Table className="min-w-[820px]">
                <THead>
                  <tr>
                    <TH>Supplier</TH>
                    <TH align="right">Bills</TH>
                    <TH align="right">RMB billed</TH>
                    <TH align="right">RMB paid</TH>
                    <TH align="right">RMB outstanding</TH>
                    <TH align="right">BDT equivalent</TH>
                    <TH>Last activity</TH>
                    <TH />
                  </tr>
                </THead>
                <tbody>
                  {(chinaLedger.data?.rows ?? []).map((row) => (
                    <TR key={row.supplierId} onClick={() => setSupplierLedgerId(row.supplierId)}>
                      <TD className="text-[12.5px] font-medium">{row.supplierName}</TD>
                      <TD align="right" className="num text-[12.5px]">{number(row.billCount)}</TD>
                      <TD align="right" className="num text-[12.5px]">¥{number(row.rmbBilled)}</TD>
                      <TD align="right" className="num text-[12.5px] text-emerald-700">¥{number(row.rmbPaid)}</TD>
                      <TD align="right" className="num text-[12.5px] font-semibold text-rose-700">
                        ¥{number(row.rmbOutstanding)}
                      </TD>
                      <TD align="right" className="num text-[12.5px]">{currency(row.bdtOutstanding)}</TD>
                      <TD className="text-[12px] text-ink-soft">
                        {row.lastActivityUtc ? date(row.lastActivityUtc) : "—"}
                      </TD>
                      <TD align="right">
                        <Button
                          variant="ghost"
                          size="sm"
                          icon="receipt"
                          onClick={(event) => {
                            event.stopPropagation();
                            setSupplierLedgerId(row.supplierId);
                          }}
                        >
                          Ledger
                        </Button>
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            </>
          ))}

        {tab === "recon" && (
          <>
            <div className="flex flex-wrap items-end gap-3 border-b border-line p-3.5">
              <Field label="Count date">
                <Input type="date" value={reconDate} onChange={(e) => { setReconDate(e.target.value); setReconComputed(null); }} />
              </Field>
              <Field label="Warehouse">
                <Select value={reconWarehouse} onChange={(e) => { setReconWarehouse(e.target.value); setReconComputed(null); }}>
                  {(warehouses.data ?? []).map((w) => (
                    <option key={w.id} value={w.id}>{w.name}</option>
                  ))}
                </Select>
              </Field>
              <Field label="Notes" className="min-w-[220px] flex-1">
                <Input value={reconNotes} onChange={(e) => setReconNotes(e.target.value)} placeholder="Day-end count notes…" />
              </Field>
              <Button variant="secondary" size="sm" icon="refresh" onClick={loadReconSheet} loading={reconLoadBusy}>
                Load count sheet
              </Button>
            </div>

            {!reconComputed ? (
              <EmptyState
                icon="receipt"
                title="No count sheet loaded"
                description="Pick a date and warehouse to compare software stock with a physical count."
              />
            ) : (
              <>
                <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-3">
                  <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Expected closing</p>
                    <p className="num mt-1 text-lg font-semibold">
                      {number(reconComputed.reduce((s, l) => s + l.expectedClosing, 0))}
                    </p>
                  </div>
                  <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                    <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Physical count</p>
                    <p className="num mt-1 text-lg font-semibold">
                      {number(reconComputed.reduce(
                        (s, l) => s + Math.floor(Number(reconCounts[l.variantId]?.count ?? 0)), 0))}
                    </p>
                  </div>
                  {(() => {
                    const diff = reconComputed.reduce(
                      (s, l) => s + Math.floor(Number(reconCounts[l.variantId]?.count ?? 0)) - l.expectedClosing, 0);
                    return (
                      <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                        <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Difference</p>
                        <p className={`num mt-1 text-lg font-semibold ${diff === 0 ? "text-emerald-700" : "text-rose-700"}`}>
                          {diff > 0 ? `+${diff}` : diff}
                        </p>
                      </div>
                    );
                  })()}
                </div>

                <Table className="min-w-[1080px]">
                  <THead>
                    <tr>
                      <TH>Product</TH>
                      <TH align="right">Opening</TH>
                      <TH align="right">Received</TH>
                      <TH align="right">Sold</TH>
                      <TH align="right">Returned</TH>
                      <TH align="right">Adjusted</TH>
                      <TH align="right">Transferred</TH>
                      <TH align="right">Expected</TH>
                      <TH align="right">Physical</TH>
                      <TH align="right">Diff</TH>
                      <TH>Reason</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {reconComputed.map((line) => {
                      const entered = reconCounts[line.variantId]?.count ?? "";
                      const physical = Math.floor(Number(entered || 0));
                      const diff = physical - line.expectedClosing;
                      return (
                        <TR key={line.variantId}>
                          <TD className="max-w-[200px] truncate text-[12.5px]">
                            {line.productName}
                            <span className="ml-1.5 font-mono text-[11px] text-muted">{line.sku}</span>
                          </TD>
                          <TD align="right" className="num text-[12px]">{number(line.openingQty)}</TD>
                          <TD align="right" className="num text-[12px] text-blue-600">{number(line.receivedQty)}</TD>
                          <TD align="right" className="num text-[12px]">{number(line.soldQty)}</TD>
                          <TD align="right" className="num text-[12px]">{number(line.returnedQty)}</TD>
                          <TD align="right" className={`num text-[12px] ${line.adjustedQty < 0 ? "text-rose-700" : ""}`}>
                            {line.adjustedQty > 0 ? `+${line.adjustedQty}` : line.adjustedQty}
                          </TD>
                          <TD align="right" className="num text-[12px]">{line.transferredQty}</TD>
                          <TD align="right" className="num text-[12.5px] font-medium">{number(line.expectedClosing)}</TD>
                          <TD align="right">
                            <Input
                              type="number"
                              min="0"
                              className="w-20 text-right"
                              value={entered}
                              onChange={(e) =>
                                setReconCounts((prev) => ({
                                  ...prev,
                                  [line.variantId]: { ...prev[line.variantId], count: e.target.value },
                                }))
                              }
                            />
                          </TD>
                          <TD align="right" className={`num text-[12.5px] font-semibold ${diff === 0 ? "text-emerald-700" : "text-rose-700"}`}>
                            {diff > 0 ? `+${diff}` : diff}
                          </TD>
                          <TD>
                            <Input
                              className="w-40"
                              placeholder={diff === 0 ? "—" : "Required if short…"}
                              value={reconCounts[line.variantId]?.reason ?? ""}
                              onChange={(e) =>
                                setReconCounts((prev) => ({
                                  ...prev,
                                  [line.variantId]: { ...prev[line.variantId], reason: e.target.value },
                                }))
                              }
                            />
                          </TD>
                        </TR>
                      );
                    })}
                  </tbody>
                </Table>

                <div className="flex justify-end gap-2 border-t border-line p-3.5">
                  <Button variant="secondary" size="sm" onClick={() => setReconComputed(null)}>
                    Clear
                  </Button>
                  <Button variant="primary" size="sm" icon="check" onClick={saveRecon} loading={reconBusy}>
                    Save reconciliation
                  </Button>
                </div>
              </>
            )}

            <div className="border-t border-line">
              <p className="px-3.5 pt-3.5 text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                Reconciliation history
              </p>
              {reconList.loading ? (
                <TableSkeleton rows={4} columns={6} />
              ) : reconList.error ? (
                <ErrorState message={reconList.error.message} onRetry={reconList.reload} />
              ) : (reconList.data?.length ?? 0) === 0 ? (
                <p className="px-3.5 py-6 text-sm text-muted">No reconciliations recorded yet.</p>
              ) : (
                <Table className="min-w-[760px]">
                  <THead>
                    <tr>
                      <TH>Date</TH>
                      <TH>Warehouse</TH>
                      <TH align="right">Expected</TH>
                      <TH align="right">Physical</TH>
                      <TH align="right">Difference</TH>
                      <TH>Status</TH>
                      <TH />
                    </tr>
                  </THead>
                  <tbody>
                    {(reconList.data ?? []).map((recon) => (
                      <TR key={recon.id}>
                        <TD className="text-[12.5px] font-medium">{date(recon.dateUtc)}</TD>
                        <TD className="text-[12.5px] text-ink-soft">{recon.warehouseName}</TD>
                        <TD align="right" className="num text-[12.5px]">{number(recon.totalExpected)}</TD>
                        <TD align="right" className="num text-[12.5px]">{number(recon.totalPhysical)}</TD>
                        <TD align="right" className={`num text-[12.5px] font-semibold ${recon.totalDifference === 0 ? "text-emerald-700" : "text-rose-700"}`}>
                          {recon.totalDifference > 0 ? `+${recon.totalDifference}` : recon.totalDifference}
                        </TD>
                        <TD><StatusBadge status={recon.status} /></TD>
                        <TD align="right">
                          {recon.status === "Submitted" && canManage && (
                            <div className="flex justify-end gap-1">
                              <Button
                                variant="ghost"
                                size="sm"
                                icon="check"
                                onClick={() => { setReconDecide({ recon, status: "Approved" }); setReconNote(""); }}
                              >
                                Approve
                              </Button>
                              <Button
                                variant="ghost"
                                size="sm"
                                icon="close"
                                onClick={() => { setReconDecide({ recon, status: "Rejected" }); setReconNote(""); }}
                              >
                                Reject
                              </Button>
                            </div>
                          )}
                        </TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </div>
          </>
        )}

        {tab === "capital" && (
          <>
            {capitalSummary.loading ? (
              <TableSkeleton rows={3} columns={6} />
            ) : capitalSummary.error ? (
              <ErrorState message={capitalSummary.error.message} onRetry={capitalSummary.reload} />
            ) : (
              <div className="grid gap-3 border-b border-line p-3.5 sm:grid-cols-2 xl:grid-cols-3">
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Total invested capital</p>
                  <p className="num mt-1 text-lg font-semibold">{currency(capitalSummary.data?.totalInvested ?? 0)}</p>
                  <p className="mt-0.5 text-[12px] text-muted">
                    Opening {currency(capitalSummary.data?.openingCapital ?? 0)} · Additional{" "}
                    {currency(capitalSummary.data?.additionalCapital ?? 0)} · Withdrawn{" "}
                    {currency(capitalSummary.data?.totalWithdrawn ?? 0)}
                  </p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Cash balance</p>
                  <p className="num mt-1 text-lg font-semibold text-emerald-700">
                    {currency(capitalSummary.data?.cashBalance ?? 0)}
                  </p>
                  <p className="mt-0.5 text-[12px] text-muted">Live across all cash movements</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Bank balance</p>
                  <p className="num mt-1 text-lg font-semibold text-emerald-700">
                    {currency(capitalSummary.data?.bankBalance ?? 0)}
                  </p>
                  <p className="mt-0.5 text-[12px] text-muted">Bank, card & mobile settlements</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Capital in stock</p>
                  <p className="num mt-1 text-lg font-semibold">{currency(capitalSummary.data?.stockValue ?? 0)}</p>
                  <p className="mt-0.5 text-[12px] text-muted">At frozen landed cost</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Tied up in market dues</p>
                  <p className="num mt-1 text-lg font-semibold text-rose-700">
                    {currency(capitalSummary.data?.marketDue ?? 0)}
                  </p>
                  <p className="mt-0.5 text-[12px] text-muted">Customer receivables</p>
                </div>
                <div className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Capital entries</p>
                  <p className="num mt-1 text-lg font-semibold">{number(capitalSummary.data?.entryCount ?? 0)}</p>
                  <p className="mt-0.5 text-[12px] text-muted">Opening, additional & withdrawals</p>
                </div>
              </div>
            )}

            <div className="flex items-center justify-between gap-2 border-b border-line p-3.5">
              <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Capital entries</p>
              <div className="flex gap-2">
                <Button variant="secondary" size="sm" onClick={() => setTransferOpen(true)} disabled={!canManage}>
                  Transfer funds
                </Button>
                <Button variant="primary" size="sm" icon="plus" onClick={() => setCapitalOpen(true)} disabled={!canManage}>
                  Add capital
                </Button>
              </div>
            </div>

            {capitalEntries.loading ? (
              <TableSkeleton rows={4} columns={6} />
            ) : capitalEntries.error ? (
              <ErrorState message={capitalEntries.error.message} onRetry={capitalEntries.reload} />
            ) : (capitalEntries.data?.length ?? 0) === 0 ? (
              <EmptyState
                icon="wallet"
                title="No capital recorded"
                description="Record opening capital and additional investments from owners or partners."
              />
            ) : (
              <Table className="min-w-[720px]">
                <THead>
                  <tr>
                    <TH>Date</TH>
                    <TH>Type</TH>
                    <TH>Party</TH>
                    <TH>Method</TH>
                    <TH align="right">Amount</TH>
                    <TH>Note</TH>
                    <TH />
                  </tr>
                </THead>
                <tbody>
                  {(capitalEntries.data ?? []).map((entry) => (
                    <TR key={entry.id}>
                      <TD className="text-[12.5px] font-medium">{date(entry.occurredAtUtc)}</TD>
                      <TD>
                        <Badge tone={entry.type === "Withdrawal" ? "rose" : entry.type === "OpeningCapital" ? "indigo" : "blue"}>
                          {entry.type === "OpeningCapital" ? "Opening" : entry.type === "AdditionalCapital" ? "Additional" : "Withdrawal"}
                        </Badge>
                      </TD>
                      <TD className="text-[12.5px] text-ink-soft">{entry.party ?? "—"}</TD>
                      <TD className="text-[12px] capitalize text-ink-soft">{entry.method}</TD>
                      <TD align="right" className={`num text-[12.5px] font-semibold ${entry.type === "Withdrawal" ? "text-rose-700" : "text-emerald-700"}`}>
                        {entry.type === "Withdrawal" ? "−" : "+"}{currency(entry.amount)}
                      </TD>
                      <TD className="max-w-[200px] truncate text-[12px] text-muted">{entry.note ?? "—"}</TD>
                      <TD align="right">
                        {canManage && (
                          <Button variant="ghost" size="sm" icon="trash" onClick={() => setCapitalDelete(entry)}>
                            Remove
                          </Button>
                        )}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}

            <div className="border-t border-line">
              <p className="px-3.5 pt-3.5 text-[11px] font-medium uppercase tracking-[0.08em] text-muted">
                Fund transfers
              </p>
              {transfers.loading ? (
                <TableSkeleton rows={3} columns={5} />
              ) : (transfers.data?.length ?? 0) === 0 ? (
                <p className="px-3.5 py-6 text-sm text-muted">No transfers yet. Move money between cash and bank accounts here.</p>
              ) : (
                <Table className="min-w-[680px]">
                  <THead>
                    <tr>
                      <TH>Date</TH>
                      <TH>From</TH>
                      <TH>To</TH>
                      <TH align="right">Amount</TH>
                      <TH align="right">BDT</TH>
                      <TH>Reference</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {(transfers.data ?? []).map((transfer) => (
                      <TR key={transfer.id}>
                        <TD className="text-[12.5px] font-medium">{date(transfer.transferredAtUtc)}</TD>
                        <TD className="text-[12.5px]">{transfer.fromAccount}</TD>
                        <TD className="text-[12.5px]">{transfer.toAccount}</TD>
                        <TD align="right" className="num text-[12.5px]">
                          {currency(transfer.amount, transfer.currencyCode)}
                        </TD>
                        <TD align="right" className="num text-[12.5px] text-muted">{currency(transfer.bdtAmount, "BDT")}</TD>
                        <TD className="font-mono text-[12px] text-muted">{transfer.reference ?? "—"}</TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </div>
          </>
        )}

        {tab === "shipments" &&
          (shipments.loading ? (
            <TableSkeleton rows={6} columns={6} />
          ) : shipments.error ? (
            <ErrorState message={shipments.error.message} onRetry={shipments.reload} />
          ) : shipmentList.length === 0 ? (
            <EmptyState
              icon="truck"
              title="No shipments yet"
              description="Record a sea or air shipment against a purchase order to start tracking freight and landed cost."
              action={
                <Button variant="primary" size="sm" icon="plus" onClick={() => setShipmentOpen(true)} disabled={!canManage}>
                  New shipment
                </Button>
              }
            />
          ) : (
            <Table className="min-w-[860px]">
              <THead>
                <tr>
                  <TH>Reference</TH>
                  <TH>PO</TH>
                  <TH>Mode</TH>
                  <TH>ETA</TH>
                  <TH align="right">Costs (BDT)</TH>
                  <TH>Status</TH>
                  <TH align="right"></TH>
                </tr>
              </THead>
              <tbody>
                {shipmentList.map((shipment) => (
                  <TR key={shipment.id} onClick={() => setDetailId(shipment.id)}>
                    <TD className="font-mono text-[12px] font-medium">{shipment.reference}</TD>
                    <TD className="font-mono text-[12px] text-muted">{shipment.poNumber}</TD>
                    <TD>
                      <Badge tone={shipment.mode === "Sea" ? "blue" : "violet"}>{shipment.mode}</Badge>
                    </TD>
                    <TD className="whitespace-nowrap text-[12px] text-muted">
                      {shipment.expectedArrivalUtc ? date(shipment.expectedArrivalUtc) : "—"}
                    </TD>
                    <TD align="right" className="num text-[12.5px] font-medium">
                      {currency(shipment.totalCostBdt, "BDT")}
                    </TD>
                    <TD>
                      <StatusBadge status={shipment.status} />
                    </TD>
                    <TD align="right">
                      {canManage && (
                        <div className="flex justify-end gap-1">
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="upload"
                            onClick={(event) => {
                              event.stopPropagation();
                              openShipLines(shipment);
                            }}
                          >
                            Ship
                          </Button>
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="plus"
                            onClick={(event) => {
                              event.stopPropagation();
                              setCostShipmentId(shipment.id);
                              setCostOpen(true);
                            }}
                          >
                            Cost
                          </Button>
                        </div>
                      )}
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
          ))}

        {tab === "batches" &&
          (batches.loading ? (
            <TableSkeleton rows={6} columns={7} />
          ) : batches.error ? (
            <ErrorState message={batches.error.message} onRetry={batches.reload} />
          ) : (batches.data ?? []).length === 0 ? (
            <EmptyState
              icon="layers"
              title="No lots recorded"
              description="Received goods create batches that carry their own frozen landed cost for accurate profit."
            />
          ) : (
            <Table className="min-w-[960px]">
              <THead>
                <tr>
                  <TH>Lot</TH>
                  <TH>Product</TH>
                  <TH align="right">Received</TH>
                  <TH align="right">Sold</TH>
                  <TH align="right">Remaining</TH>
                  <TH align="right">RMB/unit</TH>
                  <TH align="right">Landed cost</TH>
                </tr>
              </THead>
              <tbody>
                {(batches.data ?? []).map((batch) => (
                  <TR key={batch.id}>
                    <TD className="font-mono text-[12px] font-medium">{batch.lotNumber}</TD>
                    <TD className="max-w-[220px] truncate text-[12px] text-ink-soft">
                      {batch.productName}
                      <span className="ml-1.5 font-mono text-[11px] text-muted">{batch.sku}</span>
                    </TD>
                    <TD align="right" className="num text-[12.5px]">{number(batch.quantityReceived)}</TD>
                    <TD align="right" className="num text-[12.5px]">{number(batch.quantitySold)}</TD>
                    <TD align="right" className="num text-[12.5px] font-medium">{number(batch.quantityRemaining)}</TD>
                    <TD align="right" className="num text-[12.5px] text-muted">
                      {batch.rmbCostPerUnit.toFixed(2)}
                    </TD>
                    <TD align="right" className="num text-[12.5px] font-medium">
                      {currency(batch.landedCostPerUnit, "BDT")}
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
          ))}

        {tab === "rates" && (
          <>
            <div className="flex items-center justify-between gap-3 border-b border-line p-3.5">
              <p className="text-xs text-muted">Each transaction keeps its own frozen conversion rate.</p>
              <Button variant="secondary" size="sm" icon="plus" onClick={() => setRateOpen(true)} disabled={!canManage}>
                Add rate
              </Button>
            </div>
            {rates.loading ? (
              <TableSkeleton rows={4} columns={5} />
            ) : rates.error ? (
              <ErrorState message={rates.error.message} onRetry={rates.reload} />
            ) : (rates.data ?? []).length === 0 ? (
              <EmptyState
                icon="globe"
                title="No exchange rates"
                description="Record the default RMB to BDT rate. Individual transactions store the exact rate they used."
                action={
                  <Button variant="primary" size="sm" icon="plus" onClick={() => setRateOpen(true)} disabled={!canManage}>
                    Add rate
                  </Button>
                }
              />
            ) : (
              <Table className="min-w-[640px]">
                <THead>
                  <tr>
                    <TH>Pair</TH>
                    <TH align="right">Rate</TH>
                    <TH>Effective</TH>
                    <TH>Default</TH>
                    <TH>Note</TH>
                  </tr>
                </THead>
                <tbody>
                  {(rates.data ?? []).map((rate) => (
                    <TR key={rate.id}>
                      <TD className="font-mono text-[12px] font-medium">
                        {rate.fromCurrency} → {rate.toCurrency}
                      </TD>
                      <TD align="right" className="num text-[13px] font-semibold">{rate.rate}</TD>
                      <TD className="whitespace-nowrap text-[12px] text-muted">{date(rate.effectiveDate)}</TD>
                      <TD>{rate.isDefault ? <Badge tone="emerald">Default</Badge> : <span className="text-[12px] text-muted">—</span>}</TD>
                      <TD className="max-w-[220px] truncate text-[12px] text-muted">{rate.note ?? "—"}</TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === "heads" && (
          <>
            <div className="flex items-center justify-between gap-3 border-b border-line p-3.5">
              <p className="text-xs text-muted">Income, expense, cash, bank and other account heads.</p>
              <Button
                variant="secondary"
                size="sm"
                icon="plus"
                onClick={() => {
                  setHeadEditing(null);
                  setHeadForm(emptyHead);
                  setHeadOpen(true);
                }}
                disabled={!canManage}
              >
                Add head
              </Button>
            </div>
            {heads.loading ? (
              <TableSkeleton rows={4} columns={4} />
            ) : heads.error ? (
              <ErrorState message={heads.error.message} onRetry={heads.reload} />
            ) : (heads.data ?? []).length === 0 ? (
              <EmptyState
                icon="wallet"
                title="No account heads"
                description="Configure the account heads used for income, expenses, cash and bank balances."
              />
            ) : (
              <Table className="min-w-[620px]">
                <THead>
                  <tr>
                    <TH>Name</TH>
                    <TH>Type</TH>
                    <TH>Code</TH>
                    <TH>Status</TH>
                    <TH align="right"></TH>
                  </tr>
                </THead>
                <tbody>
                  {(heads.data ?? []).map((head) => (
                    <TR key={head.id}>
                      <TD className="text-[12.5px] font-medium">{head.name}</TD>
                      <TD>
                        <Badge tone={head.type === "Income" ? "emerald" : head.type === "Expense" ? "rose" : "blue"}>
                          {head.type}
                        </Badge>
                      </TD>
                      <TD className="font-mono text-[11px] text-muted">{head.code ?? "—"}</TD>
                      <TD>
                        {head.isActive ? <Badge tone="emerald">Active</Badge> : <Badge tone="zinc">Inactive</Badge>}
                      </TD>
                      <TD align="right">
                        {canManage && !head.isSystem && (
                          <div className="flex justify-end gap-1">
                            <Button
                              variant="ghost"
                              size="sm"
                              icon="edit"
                              onClick={() => {
                                setHeadEditing(head.id);
                                setHeadForm({ type: head.type, name: head.name, code: head.code ?? "", isActive: head.isActive });
                                setHeadOpen(true);
                              }}
                            >
                              Edit
                            </Button>
                            <Button variant="ghost" size="sm" icon="trash" onClick={() => setHeadDelete(head)}>
                              Delete
                            </Button>
                          </div>
                        )}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}

        {tab === "approvals" &&
          (approvals.loading ? (
            <TableSkeleton rows={5} columns={5} />
          ) : approvals.error ? (
            <ErrorState message={approvals.error.message} onRetry={approvals.reload} />
          ) : (approvals.data ?? []).length === 0 ? (
            <EmptyState
              icon="check"
              title="No approval requests"
              description="Reconciliation discrepancies, vouchers and other actions appear here for review."
            />
          ) : (
            <Table className="min-w-[760px]">
              <THead>
                <tr>
                  <TH>Type</TH>
                  <TH>Summary</TH>
                  <TH>Requested</TH>
                  <TH>Status</TH>
                  <TH align="right">Action</TH>
                </tr>
              </THead>
              <tbody>
                {(approvals.data ?? []).map((approval) => (
                  <TR key={approval.id}>
                    <TD>
                      <Badge tone="blue">{statusLabel(approval.type)}</Badge>
                    </TD>
                    <TD className="max-w-[320px] truncate text-[12px] text-ink-soft">{approval.summary}</TD>
                    <TD className="whitespace-nowrap text-[12px] text-muted">{dateTime(approval.createdAtUtc)}</TD>
                    <TD>
                      <StatusBadge status={approval.status} />
                    </TD>
                    <TD align="right">
                      {approval.status === "Pending" && canManage && (
                        <div className="flex justify-end gap-1">
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="check"
                            disabled={decisionBusy === approval.id}
                            onClick={() => decide(approval, "Approved")}
                          >
                            Approve
                          </Button>
                          <Button
                            variant="ghost"
                            size="sm"
                            icon="close"
                            disabled={decisionBusy === approval.id}
                            onClick={() => decide(approval, "Rejected")}
                          >
                            Reject
                          </Button>
                        </div>
                      )}
                    </TD>
                  </TR>
                ))}
              </tbody>
            </Table>
          ))}

        {tab === "permissions" && (
          <>
            <div className="border-b border-line p-3.5">
              <p className="text-xs text-muted">
                Per-module permissions for each role. Owner and Admin always have full access.
              </p>
            </div>
            {permissions.loading ? (
              <TableSkeleton rows={6} columns={7} />
            ) : permissions.error ? (
              <ErrorState message={permissions.error.message} onRetry={permissions.reload} />
            ) : (permissions.data ?? []).length === 0 ? (
              <EmptyState
                icon="lock"
                title="No permissions configured"
                description="Add permission rows to control what each role can view, add, edit, approve, export or delete."
              />
            ) : (
              <Table className="min-w-[820px]">
                <THead>
                  <tr>
                    <TH>Module</TH>
                    <TH>Role</TH>
                    {permissionFlags.map((flag) => (
                      <TH key={flag} align="center">
                        {flag.replace("can", "")}
                      </TH>
                    ))}
                  </tr>
                </THead>
                <tbody>
                  {(permissions.data ?? []).map((row) => (
                    <TR key={row.id}>
                      <TD className="text-[12.5px] font-medium">{row.module}</TD>
                      <TD>
                        <Badge tone={row.role === "Owner" || row.role === "Admin" ? "emerald" : "zinc"}>{row.role}</Badge>
                      </TD>
                      {permissionFlags.map((flag) => (
                        <TD key={flag} align="center">
                          <button
                            type="button"
                            aria-label={`${flag} for ${row.module} ${row.role}`}
                            disabled={!canAdmin || permBusy === `${row.id}-${flag}`}
                            onClick={() => togglePermission(row, flag)}
                            className={`flex h-6 w-6 items-center justify-center rounded-md border transition-colors ${
                              row[flag]
                                ? "border-emerald-200 bg-emerald-50 text-emerald-700"
                                : "border-line bg-surface-sunken text-muted hover:text-muted"
                            } ${canAdmin ? "cursor-pointer" : "cursor-default opacity-70"}`}
                          >
                            <Icon name={row[flag] ? "check" : "close"} size={12} />
                          </button>
                        </TD>
                      ))}
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </>
        )}
      </Card>

      {/* Shipment detail drawer */}
      <Modal
        open={Boolean(detailId)}
        onClose={() => setDetailId(null)}
        title={detail.data?.reference ?? "Shipment"}
        description={detail.data ? `Purchase order ${detail.data.poNumber}` : undefined}
        size="lg"
        footer={
          detail.data && canManage ? (
            <>
              <Select
                value={detail.data.status}
                onChange={(event) => setShipmentStatus(detail.data!, event.target.value)}
                className="w-[190px]"
              >
                {shipmentStatuses.map((value) => (
                  <option key={value} value={value}>
                    {statusLabel(value)}
                  </option>
                ))}
              </Select>
              <Button
                variant="primary"
                size="sm"
                icon="plus"
                onClick={() => {
                  setCostShipmentId(detail.data!.id);
                  setCostOpen(true);
                }}
              >
                Add cost
              </Button>
            </>
          ) : null
        }
      >
        {detail.loading ? (
          <TableSkeleton rows={3} columns={4} />
        ) : detail.data ? (
          <div className="space-y-4">
            <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Mode</p>
                <p className="mt-1 text-sm font-medium">{detail.data.mode}</p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Status</p>
                <div className="mt-1">
                  <StatusBadge status={detail.data.status} />
                </div>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Vessel / flight</p>
                <p className="mt-1 text-sm">{detail.data.vesselOrFlight ?? "—"}</p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Total cost</p>
                <p className="num mt-1 text-sm font-semibold">{currency(detail.data.totalCostBdt, "BDT")}</p>
              </div>
            </div>

            <div>
              <p className="mb-2 text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Cost breakdown</p>
              {detail.data.costs.length === 0 ? (
                <p className="text-xs text-muted">No costs recorded yet. Freight and customs are allocated across unsold lots.</p>
              ) : (
                <Table className="min-w-[520px]">
                  <THead>
                    <tr>
                      <TH>Category</TH>
                      <TH align="right">Amount</TH>
                      <TH>Currency</TH>
                      <TH align="right">BDT</TH>
                      <TH>Note</TH>
                    </tr>
                  </THead>
                  <tbody>
                    {detail.data.costs.map((cost) => (
                      <TR key={cost.id}>
                        <TD>
                          <Badge tone={cost.category === "Freight" ? "blue" : cost.category === "Customs" ? "violet" : "zinc"}>
                            {cost.category}
                          </Badge>
                        </TD>
                        <TD align="right" className="num text-[12.5px]">{cost.amount.toFixed(2)}</TD>
                        <TD className="text-[12px] text-muted">{cost.currency}</TD>
                        <TD align="right" className="num text-[12.5px] font-medium">{currency(cost.bdtAmount, "BDT")}</TD>
                        <TD className="max-w-[180px] truncate text-[12px] text-muted">{cost.note ?? "—"}</TD>
                      </TR>
                    ))}
                  </tbody>
                </Table>
              )}
            </div>
          </div>
        ) : null}
      </Modal>

      {/* Customer ledger */}
      <Modal
        open={Boolean(customerLedgerId)}
        onClose={() => setCustomerLedgerId(null)}
        title={customerLedger.data?.customerName ?? "Customer ledger"}
        description="Invoices and receipts in date order with a running balance."
        size="lg"
      >
        {customerLedger.loading ? (
          <TableSkeleton rows={4} columns={5} />
        ) : customerLedger.data ? (
          <div className="space-y-4">
            <div className="grid grid-cols-3 gap-3">
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Invoiced</p>
                <p className="num mt-1 text-sm font-semibold">{currency(customerLedger.data.invoiced)}</p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Received</p>
                <p className="num mt-1 text-sm font-semibold text-emerald-700">
                  {currency(customerLedger.data.received)}
                </p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Outstanding</p>
                <p className="num mt-1 text-sm font-semibold text-rose-700">
                  {currency(customerLedger.data.outstanding)}
                </p>
              </div>
            </div>
            {customerLedger.data.entries.length === 0 ? (
              <p className="text-xs text-muted">No ledger entries for this customer.</p>
            ) : (
              <Table className="min-w-[560px]">
                <THead>
                  <tr>
                    <TH>Date</TH>
                    <TH>Type</TH>
                    <TH>Reference</TH>
                    <TH align="right">Debit</TH>
                    <TH align="right">Credit</TH>
                    <TH align="right">Balance</TH>
                  </tr>
                </THead>
                <tbody>
                  {customerLedger.data.entries.map((entry) => (
                    <TR key={entry.id}>
                      <TD className="text-[12px] text-ink-soft">{date(entry.atUtc)}</TD>
                      <TD>
                        <Badge tone={entry.type === "Invoice" ? "blue" : "emerald"}>{entry.type}</Badge>
                      </TD>
                      <TD className="font-mono text-[12px]">{entry.reference}</TD>
                      <TD align="right" className="num text-[12.5px]">
                        {entry.debit > 0 ? currency(entry.debit) : "—"}
                      </TD>
                      <TD align="right" className="num text-[12.5px] text-emerald-700">
                        {entry.credit > 0 ? currency(entry.credit) : "—"}
                      </TD>
                      <TD align="right" className="num text-[12.5px] font-medium">
                        {currency(entry.balanceAfter)}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </div>
        ) : null}
      </Modal>

      {/* Supplier / China ledger */}
      <Modal
        open={Boolean(supplierLedgerId)}
        onClose={() => setSupplierLedgerId(null)}
        title={supplierLedger.data?.supplierName ?? "Supplier ledger"}
        description="Bills and payments in date order with a running balance."
        size="lg"
      >
        {supplierLedger.loading ? (
          <TableSkeleton rows={4} columns={5} />
        ) : supplierLedger.data ? (
          <div className="space-y-4">
            <div className="grid grid-cols-3 gap-3">
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Billed</p>
                <p className="num mt-1 text-sm font-semibold">{currency(supplierLedger.data.billed)}</p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Paid</p>
                <p className="num mt-1 text-sm font-semibold text-emerald-700">
                  {currency(supplierLedger.data.paid)}
                </p>
              </div>
              <div>
                <p className="text-[11px] font-medium uppercase tracking-[0.08em] text-muted">Outstanding</p>
                <p className="num mt-1 text-sm font-semibold text-rose-700">
                  {currency(supplierLedger.data.outstanding)}
                </p>
              </div>
            </div>
            {supplierLedger.data.entries.length === 0 ? (
              <p className="text-xs text-muted">No bills or payments recorded for this supplier.</p>
            ) : (
              <Table className="min-w-[560px]">
                <THead>
                  <tr>
                    <TH>Date</TH>
                    <TH>Type</TH>
                    <TH>Reference</TH>
                    <TH align="right">Debit</TH>
                    <TH align="right">Credit</TH>
                    <TH align="right">Balance</TH>
                  </tr>
                </THead>
                <tbody>
                  {supplierLedger.data.entries.map((entry) => (
                    <TR key={entry.id}>
                      <TD className="text-[12px] text-ink-soft">{date(entry.atUtc)}</TD>
                      <TD>
                        <Badge tone={entry.type === "Bill" ? "blue" : "emerald"}>{entry.type}</Badge>
                      </TD>
                      <TD className="font-mono text-[12px]">{entry.reference}</TD>
                      <TD align="right" className="num text-[12.5px]">
                        {entry.debit > 0 ? currency(entry.debit) : "—"}
                      </TD>
                      <TD align="right" className="num text-[12.5px] text-emerald-700">
                        {entry.credit > 0 ? currency(entry.credit) : "—"}
                      </TD>
                      <TD align="right" className="num text-[12.5px] font-medium">
                        {currency(entry.balanceAfter)}
                      </TD>
                    </TR>
                  ))}
                </tbody>
              </Table>
            )}
          </div>
        ) : null}
      </Modal>

      {/* Capital entry */}
      <Modal
        open={capitalOpen}
        onClose={() => setCapitalOpen(false)}
        title="Record capital"
        description="Opening capital, additional investment or an owner/partner withdrawal."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setCapitalOpen(false)} disabled={capitalBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={saveCapital} loading={capitalBusy}>
              Save entry
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Type" required>
            <Select value={capitalForm.type} onChange={(e) => setCapitalForm((p) => ({ ...p, type: e.target.value }))}>
              <option value="OpeningCapital">Opening capital</option>
              <option value="AdditionalCapital">Additional capital</option>
              <option value="Withdrawal">Withdrawal</option>
            </Select>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Amount" required>
              <Input
                type="number"
                min="0"
                step="0.01"
                value={capitalForm.amount}
                onChange={(e) => setCapitalForm((p) => ({ ...p, amount: e.target.value }))}
                placeholder="0.00"
              />
            </Field>
            <Field label="Method">
              <Select value={capitalForm.method} onChange={(e) => setCapitalForm((p) => ({ ...p, method: e.target.value }))}>
                <option value="cash">Cash</option>
                <option value="bank">Bank</option>
              </Select>
            </Field>
          </div>
          <Field label="Owner / partner">
            <Input
              value={capitalForm.party}
              onChange={(e) => setCapitalForm((p) => ({ ...p, party: e.target.value }))}
              placeholder="Name of the investor"
            />
          </Field>
          <Field label="Note">
            <Textarea
              rows={2}
              value={capitalForm.note}
              onChange={(e) => setCapitalForm((p) => ({ ...p, note: e.target.value }))}
              placeholder="Reference, agreement number…"
            />
          </Field>
        </div>
      </Modal>

      {/* Fund transfer */}
      <Modal
        open={transferOpen}
        onClose={() => setTransferOpen(false)}
        title="Transfer funds"
        description="Move money between cash and bank account heads."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setTransferOpen(false)} disabled={transferBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={saveTransfer} loading={transferBusy}>
              Transfer
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="From" required>
            <Select value={transferForm.fromId} onChange={(e) => setTransferForm((p) => ({ ...p, fromId: e.target.value }))}>
              <option value="">Choose an account…</option>
              {cashBankHeads.map((head) => (
                <option key={head.id} value={head.id}>{head.name}</option>
              ))}
            </Select>
          </Field>
          <Field label="To" required>
            <Select value={transferForm.toId} onChange={(e) => setTransferForm((p) => ({ ...p, toId: e.target.value }))}>
              <option value="">Choose an account…</option>
              {cashBankHeads.map((head) => (
                <option key={head.id} value={head.id}>{head.name}</option>
              ))}
            </Select>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Amount" required>
              <Input
                type="number"
                min="0"
                step="0.01"
                value={transferForm.amount}
                onChange={(e) => setTransferForm((p) => ({ ...p, amount: e.target.value }))}
                placeholder="0.00"
              />
            </Field>
            <Field label="Reference">
              <Input
                value={transferForm.reference}
                onChange={(e) => setTransferForm((p) => ({ ...p, reference: e.target.value }))}
                placeholder="Slip / challan no."
              />
            </Field>
          </div>
        </div>
      </Modal>

      {/* Reconciliation decision */}
      <Modal
        open={Boolean(reconDecide)}
        onClose={() => setReconDecide(null)}
        title={`${reconDecide?.status === "Approved" ? "Approve" : "Reject"} reconciliation`}
        description={
          reconDecide
            ? `${date(reconDecide.recon.dateUtc)} · ${reconDecide.recon.warehouseName} · difference ${
                reconDecide.recon.totalDifference > 0 ? "+" : ""
              }${reconDecide.recon.totalDifference} units`
            : undefined
        }
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setReconDecide(null)}>
              Cancel
            </Button>
            <Button
              variant="primary"
              size="sm"
              onClick={decideRecon}
              loading={reconBusy}
            >
              Confirm
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          {reconDecide && (
            <Table className="min-w-[420px]">
              <THead>
                <tr>
                  <TH>Product</TH>
                  <TH align="right">Expected</TH>
                  <TH align="right">Physical</TH>
                  <TH align="right">Diff</TH>
                  <TH>Reason</TH>
                </tr>
              </THead>
              <tbody>
                {reconDecide.recon.lines
                  .filter((l) => l.difference !== 0)
                  .map((line) => (
                    <TR key={line.id}>
                      <TD className="text-[12.5px]">{line.productName}</TD>
                      <TD align="right" className="num text-[12.5px]">{line.expectedClosing}</TD>
                      <TD align="right" className="num text-[12.5px]">{line.physicalCount}</TD>
                      <TD align="right" className="num text-[12.5px] font-semibold text-rose-700">
                        {line.difference > 0 ? `+${line.difference}` : line.difference}
                      </TD>
                      <TD className="text-[12px] text-muted">{line.reason ?? "—"}</TD>
                    </TR>
                  ))}
              </tbody>
            </Table>
          )}
          <Field label="Decision note">
            <Textarea
              rows={2}
              value={reconNote}
              onChange={(e) => setReconNote(e.target.value)}
              placeholder="Why is this discrepancy acceptable?"
            />
          </Field>
        </div>
      </Modal>

      {/* New shipment */}
      <Modal
        open={shipmentOpen}
        onClose={() => setShipmentOpen(false)}
        title="New shipment"
        description="Track a sea or air shipment against a purchase order."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setShipmentOpen(false)} disabled={shipmentBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={saveShipment} loading={shipmentBusy}>
              Create shipment
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Purchase order" required>
            <Select
              value={shipmentForm.purchaseOrderId}
              onChange={(event) => setShipmentForm((prev) => ({ ...prev, purchaseOrderId: event.target.value }))}
            >
              <option value="">Choose a purchase order…</option>
              {poOptions.map((po) => (
                <option key={po.id} value={po.id}>
                  {po.poNumber}
                </option>
              ))}
            </Select>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Mode">
              <Select
                value={shipmentForm.mode}
                onChange={(event) => setShipmentForm((prev) => ({ ...prev, mode: event.target.value }))}
              >
                <option value="Sea">Sea / Ship</option>
                <option value="Air">Air / Plane</option>
              </Select>
            </Field>
            <Field label="Reference" required hint="Challan, container or AWB number">
              <Input
                value={shipmentForm.reference}
                onChange={(event) => setShipmentForm((prev) => ({ ...prev, reference: event.target.value }))}
                placeholder="CHALLAN-001"
              />
            </Field>
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Vessel / flight">
              <Input
                value={shipmentForm.vesselOrFlight}
                onChange={(event) => setShipmentForm((prev) => ({ ...prev, vesselOrFlight: event.target.value }))}
                placeholder="MV Ever Green / EG-101"
              />
            </Field>
            <Field label="Expected arrival">
              <Input
                type="date"
                value={shipmentForm.expectedArrival}
                onChange={(event) => setShipmentForm((prev) => ({ ...prev, expectedArrival: event.target.value }))}
              />
            </Field>
          </div>
          <Field label="Remarks">
            <Textarea
              value={shipmentForm.remarks}
              onChange={(event) => setShipmentForm((prev) => ({ ...prev, remarks: event.target.value }))}
              placeholder="Optional notes"
            />
          </Field>
        </div>
      </Modal>

      {/* Add shipment cost */}
      <Modal
        open={costOpen}
        onClose={() => setCostOpen(false)}
        title="Add shipment cost"
        description="Freight and customs are spread across unsold lots; sold units keep their original cost."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setCostOpen(false)} disabled={costBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={addCost} loading={costBusy}>
              Add cost
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Category">
            <Select
              value={costForm.category}
              onChange={(event) => setCostForm((prev) => ({ ...prev, category: event.target.value }))}
            >
              {costCategories.map((value) => (
                <option key={value} value={value}>
                  {value}
                </option>
              ))}
            </Select>
          </Field>
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Amount" required>
              <Input
                type="number"
                min="0"
                step="0.01"
                value={costForm.amount}
                onChange={(event) => setCostForm((prev) => ({ ...prev, amount: event.target.value }))}
                placeholder="0.00"
              />
            </Field>
            <Field label="Currency">
              <Select
                value={costForm.currency}
                onChange={(event) => setCostForm((prev) => ({ ...prev, currency: event.target.value }))}
              >
                <option value="BDT">BDT</option>
                <option value="RMB">RMB</option>
                <option value="USD">USD</option>
              </Select>
            </Field>
          </div>
          <Field label="Note">
            <Input
              value={costForm.note}
              onChange={(event) => setCostForm((prev) => ({ ...prev, note: event.target.value }))}
              placeholder="Ocean freight, C&F charge…"
            />
          </Field>
        </div>
      </Modal>

      {/* Ship lines (partial shipment) */}
      <Modal
        open={linesOpen}
        onClose={() => setLinesOpen(false)}
        title="Record shipped quantities"
        description="Enter how many units of each line are leaving China. Partial shipments are supported."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setLinesOpen(false)} disabled={linesBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={shipLinesSubmit} loading={linesBusy}>
              Record shipment
            </Button>
          </>
        }
      >
        {poPipelineLines.length === 0 ? (
          <p className="text-sm text-muted">This purchase order has no lines to ship yet.</p>
        ) : (
          <div className="space-y-2">
            {poPipelineLines.map((line) => {
              const alreadyShipped = line.quantityShipped;
              const remaining = Math.max(0, line.quantityOrdered - alreadyShipped);
              return (
                <div key={line.purchaseOrderItemId} className="rounded-lg bg-surface-hover px-3 py-2.5">
                  <div className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <p className="truncate text-[12.5px] font-medium">{line.productName}</p>
                      <p className="mt-0.5 font-mono text-[11px] text-muted">
                        {line.sku} · ordered {line.quantityOrdered} · shipped {alreadyShipped}
                      </p>
                    </div>
                    <div className="w-24 shrink-0">
                      <Input
                        type="number"
                        min="0"
                        max={remaining}
                        placeholder="0"
                        value={shipLines[line.purchaseOrderItemId] ?? ""}
                        disabled={remaining === 0}
                        onChange={(event) =>
                          setShipLines((prev) => ({ ...prev, [line.purchaseOrderItemId]: event.target.value }))
                        }
                      />
                    </div>
                  </div>
                  {remaining === 0 && (
                    <p className="mt-1 text-[12px] text-emerald-700">Fully shipped</p>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </Modal>

      {/* Exchange rate */}
      <Modal
        open={rateOpen}
        onClose={() => setRateOpen(false)}
        title="Add exchange rate"
        description="The default rate is used when a transaction does not specify its own."
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setRateOpen(false)} disabled={rateBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={saveRate} loading={rateBusy}>
              Save rate
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="From" required>
              <Select
                value={rateForm.fromCurrency}
                onChange={(event) => setRateForm((prev) => ({ ...prev, fromCurrency: event.target.value }))}
              >
                <option value="RMB">RMB</option>
                <option value="USD">USD</option>
                <option value="BDT">BDT</option>
              </Select>
            </Field>
            <Field label="To" required>
              <Select
                value={rateForm.toCurrency}
                onChange={(event) => setRateForm((prev) => ({ ...prev, toCurrency: event.target.value }))}
              >
                <option value="BDT">BDT</option>
                <option value="RMB">RMB</option>
                <option value="USD">USD</option>
              </Select>
            </Field>
          </div>
          <Field label="Rate" required hint="1 from-currency equals this many to-currency">
            <Input
              type="number"
              min="0"
              step="0.000001"
              value={rateForm.rate}
              onChange={(event) => setRateForm((prev) => ({ ...prev, rate: event.target.value }))}
              placeholder="15.25"
            />
          </Field>
          <Field label="Effective date">
            <Input
              type="date"
              value={rateForm.effectiveDate}
              onChange={(event) => setRateForm((prev) => ({ ...prev, effectiveDate: event.target.value }))}
            />
          </Field>
          <Field label="Note">
            <Input
              value={rateForm.note}
              onChange={(event) => setRateForm((prev) => ({ ...prev, note: event.target.value }))}
              placeholder="Optional"
            />
          </Field>
        </div>
      </Modal>

      {/* Account head */}
      <Modal
        open={headOpen}
        onClose={() => setHeadOpen(false)}
        title={headEditing ? "Edit account head" : "Add account head"}
        footer={
          <>
            <Button variant="secondary" size="sm" onClick={() => setHeadOpen(false)} disabled={headBusy}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={saveHead} loading={headBusy}>
              Save
            </Button>
          </>
        }
      >
        <div className="space-y-3">
          <Field label="Type">
            <Select
              value={headForm.type}
              onChange={(event) => setHeadForm((prev) => ({ ...prev, type: event.target.value }))}
            >
              {accountTypes.map((value) => (
                <option key={value} value={value}>
                  {value}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Name" required>
            <Input
              value={headForm.name}
              onChange={(event) => setHeadForm((prev) => ({ ...prev, name: event.target.value }))}
              placeholder="Office rent"
            />
          </Field>
          <Field label="Code">
            <Input
              value={headForm.code}
              onChange={(event) => setHeadForm((prev) => ({ ...prev, code: event.target.value }))}
              placeholder="EXP-RENT"
            />
          </Field>
        </div>
      </Modal>

      <ConfirmModal
        open={Boolean(headDelete)}
        onClose={() => setHeadDelete(null)}
        onConfirm={deleteHead}
        title="Delete account head?"
        description={`"${headDelete?.name}" will be removed. This cannot be undone.`}
        confirmLabel="Delete"
      />

      <ConfirmModal
        open={Boolean(capitalDelete)}
        onClose={() => setCapitalDelete(null)}
        onConfirm={removeCapital}
        title="Remove capital entry?"
        description={`${capitalDelete?.type} of ${currency(capitalDelete?.amount ?? 0)} will be removed and balances recomputed.`}
        confirmLabel="Remove"
      />
    </div>
  );
}
