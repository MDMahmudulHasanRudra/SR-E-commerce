"use client";

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import { api } from "@/lib/api";
import type { NotificationFeed, NotificationItem } from "@/lib/types";
import { relative } from "@/lib/format";
import { Icon } from "./icons";
import { Spinner, cn } from "./ui";

const POLL_MS = 60_000;

export function NotificationBell() {
  const [open, setOpen] = useState(false);
  const [unread, setUnread] = useState(0);
  const [feed, setFeed] = useState<NotificationFeed | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

  const loadUnread = useCallback(async () => {
    try {
      const result = await api<{ count: number }>("/api/v1/notifications/unread-count");
      setUnread(result.count);
    } catch {
      // The bell is decorative when the API is unreachable; do not surface an error.
    }
  }, []);

  const loadFeed = useCallback(async () => {
    setLoading(true);
    try {
      await api("/api/v1/notifications/refresh", { method: "POST" });
      const result = await api<NotificationFeed>("/api/v1/notifications?take=20");
      setFeed(result);
      setUnread(result.unreadCount);
    } catch {
      // Keep the previous feed; the next poll retries.
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadUnread();
    const timer = window.setInterval(() => void loadUnread(), POLL_MS);
    return () => window.clearInterval(timer);
  }, [loadUnread]);

  useEffect(() => {
    if (!open) return;
    void loadFeed();
    function onPointer(event: MouseEvent) {
      if (rootRef.current && !rootRef.current.contains(event.target as Node)) setOpen(false);
    }
    function onKey(event: KeyboardEvent) {
      if (event.key === "Escape") setOpen(false);
    }
    document.addEventListener("mousedown", onPointer);
    document.addEventListener("keydown", onKey);
    return () => {
      document.removeEventListener("mousedown", onPointer);
      document.removeEventListener("keydown", onKey);
    };
  }, [open, loadFeed]);

  async function markRead(item: NotificationItem) {
    if (item.isRead) return;
    setFeed((current) =>
      current
        ? {
            unreadCount: Math.max(0, current.unreadCount - 1),
            items: current.items.map((entry) => (entry.id === item.id ? { ...entry, isRead: true } : entry)),
          }
        : current,
    );
    setUnread((value) => Math.max(0, value - 1));
    try {
      await api(`/api/v1/notifications/${item.id}/read`, { method: "POST" });
    } catch {
      void loadFeed();
    }
  }

  async function markAllRead() {
    setBusy(true);
    try {
      await api("/api/v1/notifications/read-all", { method: "POST" });
      setFeed((current) =>
        current
          ? { unreadCount: 0, items: current.items.map((entry) => ({ ...entry, isRead: true })) }
          : current,
      );
      setUnread(0);
    } finally {
      setBusy(false);
    }
  }

  const items = feed?.items ?? [];

  return (
    <div className="relative" ref={rootRef}>
      <button
        type="button"
        aria-label={unread > 0 ? `Notifications, ${unread} unread` : "Notifications"}
        title="Notifications"
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
        className={cn(
          "relative flex h-9 w-9 items-center justify-center rounded-lg text-muted transition-colors hover:bg-surface-sunken hover:text-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand/40",
          open && "bg-surface-sunken text-ink",
        )}
      >
        <Icon name="bell" size={17} />
        {unread > 0 && (
          <span className="absolute right-1 top-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-brand px-1 text-[10px] font-semibold leading-none text-white ring-2 ring-canvas">
            {unread > 9 ? "9+" : unread}
          </span>
        )}
      </button>

      {open && (
        <div className="absolute right-0 top-11 z-40 w-[360px] max-w-[calc(100vw-2rem)] overflow-hidden rounded-xl border border-line bg-surface shadow-xl">
          <div className="flex items-center justify-between gap-2 border-b border-line px-4 py-3">
            <div>
              <p className="text-[13px] font-semibold tracking-tight">Notifications</p>
              <p className="mt-0.5 text-[12px] text-muted">
                {unread > 0 ? `${unread} unread` : "You are all caught up"}
              </p>
            </div>
            <div className="flex items-center gap-1">
              <button
                type="button"
                onClick={() => void loadFeed()}
                aria-label="Refresh notifications"
                title="Refresh"
                className="flex h-7 w-7 items-center justify-center rounded-md text-muted transition-colors hover:bg-surface-sunken hover:text-ink"
              >
                <Icon name="refresh" size={14} />
              </button>
              <button
                type="button"
                onClick={() => void markAllRead()}
                disabled={busy || unread === 0}
                className="rounded-md px-2 py-1 text-[12px] font-medium text-brand transition-colors hover:bg-brand-soft disabled:opacity-40"
              >
                Mark all read
              </button>
            </div>
          </div>

          <div className="max-h-[360px] overflow-y-auto">
            {loading && !feed ? (
              <div className="flex items-center justify-center gap-2 px-4 py-10 text-xs text-muted">
                <Spinner size={14} /> Loading notifications…
              </div>
            ) : items.length === 0 ? (
              <div className="px-5 py-10 text-center">
                <span className="mx-auto flex h-9 w-9 items-center justify-center rounded-lg bg-surface-sunken text-muted">
                  <Icon name="bell" size={17} />
                </span>
                <p className="mt-2 text-[12px] font-medium text-ink">Nothing new</p>
                <p className="mt-0.5 text-[12px] text-muted">Low stock and order alerts will appear here.</p>
              </div>
            ) : (
              <ul className="divide-y divide-line-faint">
                {items.map((item) => {
                  const content = (
                    <div className="flex items-start gap-2.5">
                      <span
                        className={cn(
                          "mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-lg",
                          item.kind === "warning"
                            ? "bg-amber-50 text-amber-700"
                            : item.kind === "error"
                              ? "bg-rose-50 text-rose-700"
                              : "bg-sky-50 text-sky-700",
                        )}
                      >
                        <Icon
                          name={item.kind === "info" ? "orders" : "alert"}
                          size={14}
                          className={item.kind === "error" ? "text-rose-700" : undefined}
                        />
                      </span>
                      <span className="min-w-0 flex-1">
                        <span className={cn("block text-[12px] leading-snug", item.isRead ? "text-ink-soft" : "font-medium text-ink")}>
                          {item.title}
                        </span>
                        {item.body && <span className="mt-0.5 block text-[12px] leading-relaxed text-muted">{item.body}</span>}
                        <span className="mt-1 block text-[11px] text-muted">{relative(item.createdAtUtc)}</span>
                      </span>
                      {!item.isRead && <span className="mt-1.5 h-1.5 w-1.5 shrink-0 rounded-full bg-brand" />}
                    </div>
                  );
                  return (
                    <li key={item.id} className="transition-colors hover:bg-surface-hover">
                      {item.link ? (
                        <Link href={item.link} onClick={() => void markRead(item)} className="block px-4 py-3">
                          {content}
                        </Link>
                      ) : (
                        <button
                          type="button"
                          onClick={() => void markRead(item)}
                          className="block w-full px-4 py-3 text-left"
                        >
                          {content}
                        </button>
                      )}
                    </li>
                  );
                })}
              </ul>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
