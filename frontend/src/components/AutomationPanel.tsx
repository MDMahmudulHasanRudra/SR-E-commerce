"use client";

import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { errorMessage, useApi } from "@/lib/hooks";
import type { AutomationSettings, Supplier, TestEmailResult } from "@/lib/types";
import { currency, dateTime } from "@/lib/format";
import { Icon } from "./icons";
import {
  Badge,
  Button,
  Card,
  CardBody,
  CardHeader,
  ErrorState,
  Field,
  Input,
  Select,
  Skeleton,
  Switch,
  useToast,
} from "./ui";

/**
 * Workspace automation: scheduled reorder drafts, which alerts are emailed and
 * how the loyalty programme earns and redeems points. SMTP itself is configured
 * on the API host; this panel reports whether it is ready.
 */
export function AutomationPanel() {
  const { push } = useToast();
  const automation = useApi<AutomationSettings>("/api/v1/settings/automation");
  const suppliers = useApi<Supplier[]>("/api/v1/suppliers");

  const [form, setForm] = useState({
    autoReorderEnabled: false,
    autoReorderSupplierId: "",
    autoReorderIntervalMinutes: "60",
    emailNewOrders: true,
    emailLowStock: true,
    emailUnpaidOrders: true,
    emailWebhookFailures: false,
    loyaltyEnabled: true,
    loyaltyEarnRate: "1",
    loyaltyRedemptionEnabled: true,
    loyaltyPointValue: "0.01",
  });
  const [busy, setBusy] = useState(false);
  const [testBusy, setTestBusy] = useState(false);
  const [testResult, setTestResult] = useState<TestEmailResult | null>(null);

  useEffect(() => {
    if (!automation.data) return;
    const data = automation.data;
    setForm({
      autoReorderEnabled: data.autoReorderEnabled,
      autoReorderSupplierId: data.autoReorderSupplierId ?? "",
      autoReorderIntervalMinutes: String(data.autoReorderIntervalMinutes),
      emailNewOrders: data.emailNewOrders,
      emailLowStock: data.emailLowStock,
      emailUnpaidOrders: data.emailUnpaidOrders,
      emailWebhookFailures: data.emailWebhookFailures,
      loyaltyEnabled: data.loyaltyEnabled,
      loyaltyEarnRate: String(data.loyaltyEarnRate),
      loyaltyRedemptionEnabled: data.loyaltyRedemptionEnabled,
      loyaltyPointValue: String(data.loyaltyPointValue),
    });
  }, [automation.data]);

  async function save() {
    setBusy(true);
    try {
      await api<AutomationSettings>("/api/v1/settings/automation", {
        method: "PUT",
        body: {
          autoReorderEnabled: form.autoReorderEnabled,
          autoReorderSupplierId: form.autoReorderEnabled && form.autoReorderSupplierId
            ? form.autoReorderSupplierId
            : null,
          autoReorderIntervalMinutes: Math.max(5, Number(form.autoReorderIntervalMinutes) || 60),
          emailNewOrders: form.emailNewOrders,
          emailLowStock: form.emailLowStock,
          emailUnpaidOrders: form.emailUnpaidOrders,
          emailWebhookFailures: form.emailWebhookFailures,
          loyaltyEnabled: form.loyaltyEnabled,
          loyaltyEarnRate: Math.max(0, Number(form.loyaltyEarnRate) || 0),
          loyaltyRedemptionEnabled: form.loyaltyRedemptionEnabled,
          loyaltyPointValue: Math.max(0.0001, Number(form.loyaltyPointValue) || 0.01),
        },
      });
      await automation.reload();
      push({ title: "Automation settings saved" });
    } catch (cause) {
      push({ tone: "error", title: "Could not save settings", description: errorMessage(cause) });
    } finally {
      setBusy(false);
    }
  }

  async function sendTest() {
    setTestBusy(true);
    setTestResult(null);
    try {
      const result = await api<TestEmailResult>("/api/v1/settings/email/test", { method: "POST", body: {} });
      setTestResult(result);
      push({
        tone: result.queued ? "success" : "error",
        title: result.queued ? "Test email queued" : "Test email not queued",
        description: result.queued ? `Sending to ${result.to}` : result.reason ?? undefined,
      });
    } catch (cause) {
      push({ tone: "error", title: "Could not queue test email", description: errorMessage(cause) });
    } finally {
      setTestBusy(false);
    }
  }

  if (automation.loading) return <Skeleton className="h-[420px] rounded-xl" />;
  if (automation.error || !automation.data) {
    return (
      <Card>
        <ErrorState message={automation.error?.message ?? "Automation settings unavailable."} onRetry={automation.reload} />
      </Card>
    );
  }

  const configured = automation.data.emailConfigured;

  return (
    <div className="space-y-5">
      <Card>
        <CardHeader
          title="Scheduled reorder"
          description="Build a draft purchase order from low stock on a timer, instead of clicking through to Purchasing."
          action={
            <Badge tone={form.autoReorderEnabled ? "emerald" : "zinc"} dot>
              {form.autoReorderEnabled ? "On" : "Off"}
            </Badge>
          }
        />
        <CardBody className="space-y-4">
          <Switch
            checked={form.autoReorderEnabled}
            onChange={(checked) => setForm({ ...form, autoReorderEnabled: checked })}
            label="Build reorder drafts automatically"
            description="Variants at or below their reorder point become one draft purchase order per run."
          />
          <div className="grid gap-3 sm:grid-cols-2">
            <Field label="Supplier" required={form.autoReorderEnabled}>
              <Select
                value={form.autoReorderSupplierId}
                onChange={(event) => setForm({ ...form, autoReorderSupplierId: event.target.value })}
                disabled={!form.autoReorderEnabled}
              >
                <option value="">Choose a supplier…</option>
                {(suppliers.data ?? []).map((supplier) => (
                  <option key={supplier.id} value={supplier.id}>
                    {supplier.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label="Scan every (minutes)" hint="Minimum 5 minutes.">
              <Input
                type="number"
                min="5"
                value={form.autoReorderIntervalMinutes}
                onChange={(event) => setForm({ ...form, autoReorderIntervalMinutes: event.target.value })}
                disabled={!form.autoReorderEnabled}
              />
            </Field>
          </div>
          <p className="flex items-start gap-2 rounded-lg bg-surface-hover px-3 py-2 text-[12px] leading-relaxed text-muted">
            <Icon name="clock" size={13} className="mt-0.5 shrink-0 text-brand" />
            {automation.data.lastAutoReorderAtUtc
              ? `Last automatic run ${dateTime(automation.data.lastAutoReorderAtUtc)}.`
              : "No automatic run has happened yet. Variants already on an open purchase order are skipped."}
          </p>
        </CardBody>
      </Card>

      <Card>
        <CardHeader
          title="Email alerts"
          description="Mirrors inbox notifications to email for the categories you switch on."
          action={
            <Badge tone={configured ? "emerald" : "amber"} dot>
              {configured ? "SMTP ready" : "Not configured"}
            </Badge>
          }
        />
        <CardBody className="space-y-4">
          <div className="rounded-lg border border-dashed border-line-strong bg-surface-hover px-3 py-2.5 text-[12px] leading-relaxed text-muted">
            {configured ? (
              <>
                Sending through <span className="font-medium text-ink-soft">{automation.data.emailHost}</span> as{" "}
                <span className="font-medium text-ink-soft">{automation.data.emailFrom}</span>.
              </>
            ) : (
              <>
                Set <span className="font-mono text-ink-soft">Email:Enabled</span>,{" "}
                <span className="font-mono text-ink-soft">Email:Host</span> and{" "}
                <span className="font-mono text-ink-soft">Email:From</span> on the API host, then save here to start
                sending.
              </>
            )}
          </div>

          <div className="grid gap-3 sm:grid-cols-2">
            <Switch
              checked={form.emailNewOrders}
              onChange={(checked) => setForm({ ...form, emailNewOrders: checked })}
              label="New orders"
              description="A customer places an order, or one is waiting to be confirmed."
            />
            <Switch
              checked={form.emailLowStock}
              onChange={(checked) => setForm({ ...form, emailLowStock: checked })}
              label="Low stock"
              description="Variants fall to or below their reorder point."
            />
            <Switch
              checked={form.emailUnpaidOrders}
              onChange={(checked) => setForm({ ...form, emailUnpaidOrders: checked })}
              label="Unpaid orders"
              description="Orders still waiting for payment."
            />
            <Switch
              checked={form.emailWebhookFailures}
              onChange={(checked) => setForm({ ...form, emailWebhookFailures: checked })}
              label="Webhook failures"
              description="A delivery to the host platform failed."
            />
          </div>

          <div className="flex flex-wrap items-center gap-2 border-t border-line pt-3">
            <Button variant="secondary" size="sm" icon="mail" loading={testBusy} onClick={() => void sendTest()}>
              Send test email
            </Button>
            {testResult && (
              <span className="text-[12px] text-muted">
                {testResult.queued
                  ? `Queued for ${testResult.to}.`
                  : testResult.reason ?? "Not queued."}
              </span>
            )}
          </div>
        </CardBody>
      </Card>

      <Card>
        <CardHeader
          title="Loyalty points"
          description="Points are earned when an order is confirmed and redeemed as a discount at checkout."
          action={
            <Badge tone={form.loyaltyEnabled ? "emerald" : "zinc"} dot>
              {form.loyaltyEnabled ? "On" : "Off"}
            </Badge>
          }
        />
        <CardBody className="space-y-4">
          <Switch
            checked={form.loyaltyEnabled}
            onChange={(checked) => setForm({ ...form, loyaltyEnabled: checked })}
            label="Earn points on confirmed orders"
            description="Points are granted to the customer attached to the order."
          />
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Points per unit spent">
              <Input
                type="number"
                min="0"
                step="0.1"
                value={form.loyaltyEarnRate}
                onChange={(event) => setForm({ ...form, loyaltyEarnRate: event.target.value })}
                disabled={!form.loyaltyEnabled}
              />
            </Field>
            <Field label="Redeem points">
              <Switch
                checked={form.loyaltyRedemptionEnabled}
                onChange={(checked) => setForm({ ...form, loyaltyRedemptionEnabled: checked })}
                label={form.loyaltyRedemptionEnabled ? "Allowed" : "Blocked"}
              />
            </Field>
            <Field label="Value of one point">
              <Input
                type="number"
                min="0.0001"
                step="0.001"
                value={form.loyaltyPointValue}
                onChange={(event) => setForm({ ...form, loyaltyPointValue: event.target.value })}
                disabled={!form.loyaltyRedemptionEnabled}
              />
            </Field>
          </div>
          <p className="rounded-lg bg-surface-hover px-3 py-2 text-[12px] text-muted">
            A 100-unit order earns{" "}
            <span className="font-medium text-ink-soft">
              {Math.floor((Number(form.loyaltyEarnRate) || 0) * 100)} point(s)
            </span>
            , worth{" "}
            <span className="font-medium text-ink-soft">
              {currency(
                Math.floor((Number(form.loyaltyEarnRate) || 0) * 100) * (Number(form.loyaltyPointValue) || 0),
              )}
            </span>{" "}
            when redeemed.
          </p>
        </CardBody>
      </Card>

      <div className="flex justify-end">
        <Button variant="primary" icon="check" loading={busy} onClick={() => void save()}>
          Save automation settings
        </Button>
      </div>
    </div>
  );
}
