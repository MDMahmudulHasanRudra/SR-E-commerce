"use client";

import { useEffect, useState, useSyncExternalStore, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useAuth } from "@/components/AuthProvider";
import { Icon } from "@/components/icons";
import { Button, cn } from "@/components/ui";
import { parseHostSignIn, readHostSignInRaw } from "@/lib/hostSignIn";

const noSubscribe = () => () => {};

const demoUsername = "admin";
const demoPassword = "admin@123#";
const capabilities = [
  ["layers", "Ordered, shipped, in transit and received stay distinct"],
  ["tag", "Every lot keeps its own landed cost until it sells"],
  ["wallet", "Cash, bank, dues, salary and capital read as one ledger"],
] as const;

export default function LoginPage() {
  const router = useRouter();
  const { session, ready, signIn } = useAuth();
  const [identifier, setIdentifier] = useState("");
  const [password, setPassword] = useState("");
  const [showPassword, setShowPassword] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const host = parseHostSignIn(useSyncExternalStore(noSubscribe, readHostSignInRaw, () => null));

  useEffect(() => {
    if (ready && session) router.replace("/dashboard");
  }, [ready, session, router]);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setLoading(true);
    try {
      await signIn(identifier.trim(), password);
      router.replace("/dashboard");
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : "Unable to sign in. Please try again.");
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="grid min-h-screen bg-canvas lg:grid-cols-[1.06fr_1fr]">
      <section className="relative hidden flex-col justify-between overflow-hidden bg-sidebar px-10 py-9 text-sidebar-fg lg:flex xl:px-14">
        {/* ambient gold — the same stored-value material as the gift card face */}
        <div
          aria-hidden="true"
          className="pointer-events-none absolute -right-28 -top-36 h-[420px] w-[420px] rounded-full opacity-50 blur-3xl"
          style={{ background: "radial-gradient(circle, rgba(233,196,106,0.32) 0%, rgba(233,196,106,0) 70%)" }}
        />
        <div className="relative flex items-center gap-3">
          <span className="flex h-10 w-10 items-center justify-center rounded-[11px] bg-lime text-lime-ink">
            <Icon name="logo" size={21} />
          </span>
          <div>
            <p className="text-[14px] font-semibold leading-tight text-white">Northwind Commerce</p>
            <p className="mt-0.5 text-[11px] uppercase tracking-[0.16em] text-sidebar-muted">Operations workspace</p>
          </div>
        </div>

        <div className="relative max-w-[520px]">
          <h1 className="text-[42px] font-semibold leading-[1.06] tracking-[-0.035em] text-white xl:text-[48px]">
            Every order, every shelf,
            <br />
            <span className="text-sidebar-fg/75">one calm workspace.</span>
          </h1>
          <p className="mt-4 max-w-[440px] text-[13.5px] leading-relaxed text-sidebar-muted">
            Run catalog, inventory, fulfilment, purchasing and finance from a single tenant-scoped
            system — with an explicit, versioned boundary for host-platform integrations.
          </p>

          <ul className="mt-7 space-y-2.5">
            {[
              ["shield", "Workspace isolation enforced on every request"],
              ["layers", "Catalog, orders, stock and money in one model"],
              ["plug", "HMAC provisioning boundary for Get Assist"],
            ].map(([icon, label]) => (
              <li key={label} className="flex items-center gap-2.5 text-[12.5px] text-sidebar-fg/80">
                <span className="flex h-6 w-6 items-center justify-center rounded-md border border-sidebar-line bg-sidebar-hover text-lime">
                  <Icon name={icon as "shield" | "layers" | "plug"} size={13} />
                </span>
                {label}
              </li>
            ))}
          </ul>
        </div>

        <div className="relative">
          <div className="max-w-[440px] rounded-2xl border border-sidebar-line bg-sidebar-hover p-4">
            <p className="text-[11px] uppercase tracking-[0.12em] text-sidebar-muted">Built into the books</p>
            <ul className="mt-3 space-y-2.5">
              {capabilities.map(([icon, label]) => (
                <li key={label} className="flex items-start gap-2.5 text-[12px] leading-relaxed text-sidebar-fg/85">
                  <Icon name={icon} size={14} className="mt-0.5 shrink-0 text-lime" />
                  <span>{label}</span>
                </li>
              ))}
            </ul>
          </div>
          <p className="mt-5 text-[11px] uppercase tracking-[0.14em] text-sidebar-group">
            Commerce v1 · ASP.NET Core 10 · Next.js 16
          </p>
        </div>
      </section>

      <section className="flex flex-col">
        <div className="flex items-center justify-between px-5 py-5 lg:hidden">
          <div className="flex items-center gap-2.5">
            <span className="flex h-9 w-9 items-center justify-center rounded-[10px] bg-sidebar text-lime">
              <Icon name="logo" size={19} />
            </span>
            <div>
              <p className="text-[13px] font-semibold leading-tight">Northwind Commerce</p>
              <p className="text-[12px] text-muted">Operations workspace</p>
            </div>
          </div>
        </div>

        <div className="flex flex-1 items-center justify-center px-5 py-8 sm:px-10">
          <div className="w-full max-w-[360px]">
            <h2 className="text-[28px] font-semibold leading-tight tracking-[-0.025em]">Sign in to your workspace</h2>
            <p className="mt-1.5 text-[12.5px] leading-relaxed text-muted">
              Use your workspace account. Access is checked against tenant membership on every request.
            </p>

            <form onSubmit={onSubmit} className="mt-7 space-y-4">
              {error && (
                <div className="flex items-start gap-2 rounded-lg border border-rose-200 bg-rose-50 px-3 py-2.5 text-[12px] leading-relaxed text-rose-700">
                  <Icon name="alert" size={14} className="mt-0.5 shrink-0" />
                  <span>{error}</span>
                </div>
              )}

              <div className="space-y-1.5">
                <label htmlFor="identifier" className="block text-xs font-medium text-ink-soft">
                  Email or username
                </label>
                <input
                  id="identifier"
                  type="text"
                  inputMode="email"
                  autoComplete="username"
                  required
                  value={identifier}
                  onChange={(event) => setIdentifier(event.target.value)}
                  placeholder="you@company.com or admin"
                  className="h-11 w-full rounded-lg border border-line bg-surface px-3 text-sm text-ink placeholder:text-muted transition-[border-color,box-shadow] focus:border-brand focus:outline-none focus:ring-2 focus:ring-brand/20"
                />
              </div>

              <div className="space-y-1.5">
                <div className="flex items-center justify-between">
                  <label htmlFor="password" className="block text-xs font-medium text-ink-soft">
                    Password
                  </label>
                  <span className="text-[12px] text-muted">Contact your admin to reset</span>
                </div>
                <div className="relative">
                  <input
                    id="password"
                    type={showPassword ? "text" : "password"}
                    autoComplete="current-password"
                    required
                    value={password}
                    onChange={(event) => setPassword(event.target.value)}
                    placeholder="••••••••"
                    className="h-11 w-full rounded-lg border border-line bg-surface px-3 pr-14 text-sm text-ink placeholder:text-muted transition-[border-color,box-shadow] focus:border-brand focus:outline-none focus:ring-2 focus:ring-brand/20"
                  />
                  <button
                    type="button"
                    onClick={() => setShowPassword((value) => !value)}
                    className="absolute right-2 top-1/2 -translate-y-1/2 rounded px-1.5 py-1 text-[12px] font-medium text-muted transition-colors hover:text-ink"
                  >
                    {showPassword ? "Hide" : "Show"}
                  </button>
                </div>
              </div>

              <Button type="submit" variant="primary" size="lg" className="w-full" loading={loading}>
                {loading ? "Signing in…" : "Sign in"}
              </Button>
            </form>

            <p className="mt-4 text-center text-xs text-muted">
              New business?{" "}
              <Link href="/register" className="font-medium text-brand hover:underline">
                Create a tenant workspace
              </Link>
            </p>

            {host ? (
              <div className="mt-4">
                <div className="mb-4 flex items-center gap-3 text-[11px] uppercase tracking-[0.14em] text-muted">
                  <span className="h-px flex-1 bg-line" /> or <span className="h-px flex-1 bg-line" />
                </div>
                <a
                  href={host.url}
                  className="flex h-11 w-full items-center justify-center gap-2 rounded-lg border border-line-strong bg-surface text-sm font-medium text-ink transition-colors hover:bg-surface-sunken"
                >
                  Continue with {host.name}
                </a>
                <p className="mt-1.5 text-center text-[12px] text-muted">Uses your {host.name} login. No Commerce password needed.</p>
              </div>
            ) : null}

            <div className="mt-5 rounded-xl border border-dashed border-line-strong bg-surface-hover p-3.5">
              <div className="flex items-center justify-between gap-2">
                <div>
                  <p className="text-[12px] font-medium text-ink-soft">Demo workspace</p>
                  <p className="mt-0.5 font-mono text-[11px] text-muted">
                    {demoUsername} · {demoPassword}
                  </p>
                </div>
                <Button
                  type="button"
                  variant="secondary"
                  size="sm"
                  onClick={() => {
                    setIdentifier(demoUsername);
                    setPassword(demoPassword);
                    setError(null);
                  }}
                >
                  Fill
                </Button>
              </div>
              <p className="mt-2 text-[12px] leading-relaxed text-muted">
                Seeded in Development only. Create your own tenant through the registration endpoint for
                production use.
              </p>
            </div>

            <div className="mt-8 flex items-center gap-2 text-[12px] text-muted">
              <Icon name="shield" size={12} />
              <span>Passwords hashed with PBKDF2 · rotating refresh tokens</span>
            </div>
          </div>
        </div>

        <div className={cn("border-t border-line px-5 py-4 text-center text-[12px] text-muted sm:px-10")}>
          Commerce ERP · API contract v1 · Tenant and workspace scoped
        </div>
      </section>
    </div>
  );
}
