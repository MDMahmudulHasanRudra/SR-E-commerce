"use client";

import { Icon } from "@/components/icons";

/** Shown by the service worker when a navigation has no network and no cache. */
export default function OfflinePage() {
  return (
    <main className="flex min-h-screen items-center justify-center bg-canvas px-6">
      <div className="w-full max-w-sm text-center">
        <span className="mx-auto flex h-12 w-12 items-center justify-center rounded-xl bg-sidebar text-lime">
          <Icon name="logo" size={24} />
        </span>
        <h1 className="mt-5 text-lg font-semibold tracking-tight text-ink">You are offline</h1>
        <p className="mt-2 text-sm leading-relaxed text-muted">
          The dashboard needs a connection to read live business data. Orders, stock and balances are
          never served from a stale cache.
        </p>
        <button
          type="button"
          onClick={() => window.location.reload()}
          className="mt-6 inline-flex h-10 items-center justify-center gap-2 rounded-lg bg-brand px-4 text-sm font-medium text-white transition-colors hover:bg-brand-hover focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand/40"
        >
          <Icon name="refresh" size={15} />
          Try again
        </button>
      </div>
    </main>
  );
}
