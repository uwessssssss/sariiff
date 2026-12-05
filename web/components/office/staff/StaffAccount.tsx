"use client";

import { useCallback, useEffect, useState } from "react";
import { Bell, KeyRound, Loader2, Lock, LockOpen, Pencil, Plus, Power, Trash2, X } from "lucide-react";
import { toast } from "sonner";
import {
  createStaff, deleteStaff, getStaff, getStaffAlerts, getStaffAudit, getStaffMe, markAllStaffAlertsRead, markStaffAlertRead, setRateLock, updateStaff,
  type OfficeAlertPageDto, type StaffAuditPageDto, type StaffMemberDto, type StaffOverviewDto,
} from "@/lib/api";
import { confirmAction } from "@/lib/confirm";

const fmtWhen = (s?: string | null) =>
  s ? new Date(s).toLocaleString("en-GB", { day: "2-digit", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" }) : "Never";
const pad = (n: number) => String(n).padStart(2, "0");
const today = () => { const d = new Date(); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; };
const weekAgo = () => { const d = new Date(Date.now() - 6 * 864e5); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; };

/** What the audit's "kind" filter offers: the server's entity names, in words. */
export const AUDIT_KINDS: { value: string; label: string }[] = [
  { value: "", label: "Everything" },
  { value: "SignIn", label: "Sign-ins" },
  { value: "Transaction", label: "Postings" },
  { value: "ExchangeTransaction", label: "Exchanges" },
  { value: "ExchangeRate", label: "Rates" },
  { value: "Expense", label: "Expenses" },
  { value: "User", label: "Clients" },
  { value: "StaffMember", label: "Cashiers" },
  { value: "Company", label: "Bureau settings" },
  { value: "MpesaAgent", label: "Mobile money" },
  { value: "BankAccount", label: "Bank accounts" },
  { value: "CashAccount", label: "Cash accounts" },
  { value: "IncomeAccount", label: "Income accounts" },
];
const kindLabel = (t: string) => AUDIT_KINDS.find((k) => k.value === t)?.label ?? t;
const actionLabel = (a: string) => ({ Create: "Created", Update: "Changed", Delete: "Deleted or reversed", SignIn: "Signed in" } as Record<string, string>)[a] ?? a;

/**
 * The manager's page: the bureau's cashiers (each with their own login), the seats Sarif bills for,
 * the rate lock, and the audit of who did what.
 */
export function StaffAccount() {
  const [data, setData] = useState<StaffOverviewDto | null>(null);
  const [rateLocked, setRateLocked] = useState(false);
  const [failed, setFailed] = useState(false);
  const [editing, setEditing] = useState<StaffMemberDto | "new" | null>(null);
  const [version, setVersion] = useState(0);
  const refresh = () => setVersion((v) => v + 1);

  useEffect(() => {
    let live = true;
    (async () => {
      try {
        const [o, me] = await Promise.all([getStaff(), getStaffMe()]);
        if (!live) return;
        if (!o.success || !o.data) throw new Error(o.message);
        setData(o.data);
        setRateLocked(!!me.data?.rateLocked);
        setFailed(false);
      } catch { if (live) setFailed(true); }
    })();
    return () => { live = false; };
  }, [version]);

  const free = data ? Math.max(0, data.seats - data.active) : 0;

  const toggle = async (c: StaffMemberDto) => {
    if (c.isActive && !(await confirmAction({ title: `Switch off ${c.fullName}?`, message: "They're signed out at once and can't sign in until you switch them on again. Their seat is freed.", confirmLabel: "Switch off" }))) return;
    const r = await updateStaff(c.id, { isActive: !c.isActive });
    if (r.success) { toast.success(`${c.fullName} switched ${c.isActive ? "off: signed out now" : "on"}`); refresh(); }
    else toast.error(r.message || "Not changed");
  };
  const remove = async (c: StaffMemberDto) => {
    if (!(await confirmAction({ title: `Remove ${c.fullName}?`, message: "Their login is deleted. Their name stays on everything they did, in the audit and on postings.", confirmLabel: "Remove cashier" }))) return;
    const r = await deleteStaff(c.id);
    if (r.success) { toast.success(`${c.fullName} removed. Their name stays on what they did.`); refresh(); }
    else toast.error(r.message || "Not removed");
  };
  const lock = async () => {
    const r = await setRateLock(!rateLocked);
    if (r.success) { setRateLocked(!rateLocked); toast.success(!rateLocked ? "Rate locked: cashiers can't change it" : "Rate unlocked: cashiers can set it"); }
    else toast.error(r.message || "Not changed");
  };

  return (
    <div className="min-w-0 space-y-6">
      <div className="flex flex-col gap-4 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <h2 className="text-2xl font-semibold text-slate-900">Cashiers &amp; audit</h2>
          <p className="mt-1 max-w-2xl text-sm text-slate-500">
            Each cashier signs in with the bureau code, their own phone and password, and their own SMS code. Everything they do is
            recorded under their name.
          </p>
        </div>
        <button type="button" onClick={() => setEditing("new")} disabled={!data || free === 0}
          title={data && free === 0 ? "All cashier seats are in use" : undefined}
          className="inline-flex h-10 shrink-0 items-center gap-2 rounded-lg bg-blue-600 px-4 text-sm font-semibold text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-50">
          <Plus className="h-4 w-4" /> Add cashier
        </button>
      </div>

      {failed ? (
        <p className="text-sm text-red-700">Couldn&apos;t load the cashiers. <button type="button" className="underline" onClick={refresh}>Try again</button></p>
      ) : !data ? (
        <p className="flex items-center gap-2 text-sm text-slate-500"><Loader2 className="h-4 w-4 animate-spin" /> Loading…</p>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-3" data-testid="seats">
            <div className="rounded-2xl border border-slate-200 bg-white p-5">
              <p className="text-sm text-slate-600">Cashier seats</p>
              <p className="mt-1 text-2xl font-semibold tabular-nums text-slate-900">{data.active} of {data.seats} in use</p>
              <p className="mt-1 text-xs text-slate-500">{data.seats === 0 ? "Ask Sarif to add cashier seats." : free === 0 ? "All in use. Ask Sarif for another seat." : `${free} free`}</p>
            </div>
            <div className="rounded-2xl border border-slate-200 bg-white p-5">
              <p className="text-sm text-slate-600">Most at once this month</p>
              <p className="mt-1 text-2xl font-semibold tabular-nums text-slate-900">{data.peakThisMonth}</p>
              <p className="mt-1 text-xs text-slate-500">What Sarif bills for this month.</p>
            </div>
            <div className="rounded-2xl border border-slate-200 bg-white p-5">
              <p className="text-sm text-slate-600">Today&apos;s rate</p>
              <p className="mt-1 text-2xl font-semibold text-slate-900">{rateLocked ? "Locked" : "Cashiers can set it"}</p>
              <button type="button" onClick={lock} className="mt-2 inline-flex items-center gap-1.5 text-sm font-medium text-blue-700 hover:underline">
                {rateLocked ? <LockOpen className="h-4 w-4" /> : <Lock className="h-4 w-4" />} {rateLocked ? "Unlock the rate" : "Lock the rate"}
              </button>
              <p className="mt-1 text-xs text-slate-500">A cashier moving the rate more than 2% sends you an alert.</p>
            </div>
          </div>

          <StaffAlerts />

          <section aria-labelledby="cashiers" className="rounded-2xl border border-slate-200 bg-white">
            <h3 id="cashiers" className="border-b border-slate-200 px-5 py-3 text-base font-semibold text-slate-900">Cashiers</h3>
            {data.cashiers.length === 0 ? (
              <p className="px-5 py-6 text-sm text-slate-500">No cashiers yet.{data.seats > 0 ? " Add one: they get their own login." : ""}</p>
            ) : (
              <ul className="divide-y divide-slate-100">
                {data.cashiers.map((c) => (
                  <li key={c.id} data-cashier={c.fullName} className="flex flex-col gap-3 px-5 py-4 md:flex-row md:items-center md:justify-between">
                    <div className="min-w-0">
                      <p className="flex flex-wrap items-center gap-2 text-sm font-semibold text-slate-900">
                        {c.fullName}
                        {!c.isActive && <span className="rounded-full bg-slate-100 px-2 py-0.5 text-xs font-medium text-slate-600">Switched off</span>}
                      </p>
                      <p className="mt-0.5 text-sm text-slate-600">{c.phoneNumber} · last signed in: {fmtWhen(c.lastLoginAt)}</p>
                    </div>
                    <div className="flex shrink-0 flex-wrap gap-1">
                      <button type="button" onClick={() => setEditing(c)} aria-label={`Edit ${c.fullName}`} className="inline-flex h-9 items-center gap-1.5 rounded-lg px-3 text-sm font-medium text-slate-700 hover:bg-slate-100">
                        <Pencil className="h-4 w-4" /> Edit
                      </button>
                      <button type="button" onClick={() => toggle(c)} disabled={!c.isActive && free === 0} aria-label={`${c.isActive ? "Switch off" : "Switch on"} ${c.fullName}`}
                        title={!c.isActive && free === 0 ? "No free seat" : undefined}
                        className="inline-flex h-9 items-center gap-1.5 rounded-lg px-3 text-sm font-medium text-slate-700 hover:bg-slate-100 disabled:opacity-50">
                        <Power className="h-4 w-4" /> {c.isActive ? "Switch off" : "Switch on"}
                      </button>
                      <button type="button" onClick={() => remove(c)} aria-label={`Remove ${c.fullName}`} className="inline-flex h-9 items-center gap-1.5 rounded-lg px-3 text-sm font-medium text-red-700 hover:bg-red-50">
                        <Trash2 className="h-4 w-4" /> Remove
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </section>

          <StaffAudit key={version} />
        </>
      )}

      {editing && <CashierModal cashier={editing === "new" ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); refresh(); }} />}
    </div>
  );
}

/** Add a cashier, or change their name, phone or password. */
export function CashierModal({ cashier, onClose, onSaved }: { cashier: StaffMemberDto | null; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(cashier?.fullName ?? "");
  const [phone, setPhone] = useState(cashier?.phoneNumber ?? "");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const isNew = !cashier;
  const ok = name.trim().length >= 2 && /^\+?\d[\d\s]{7,}$/.test(phone.trim()) && (isNew ? password.length >= 8 : password === "" || password.length >= 8);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape" && !busy) onClose(); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [busy, onClose]);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!ok) return;
    setBusy(true);
    try {
      const r = isNew
        ? await createStaff({ fullName: name.trim(), phoneNumber: phone.trim(), password })
        : await updateStaff(cashier!.id, {
            fullName: name.trim() !== cashier!.fullName ? name.trim() : undefined,
            phoneNumber: phone.trim() !== cashier!.phoneNumber ? phone.trim() : undefined,
            newPassword: password || undefined,
          });
      if (r.success) { toast.success(isNew ? r.message || `${name.trim()} added` : "Cashier updated"); onSaved(); }
      else toast.error(r.message || "Not saved");
    } catch (err: any) { toast.error(err?.message || "Not saved"); } finally { setBusy(false); }
  };

  const field = "mt-1 w-full rounded-lg border border-slate-300 px-3 py-2.5 text-sm text-slate-900 placeholder:text-slate-500";
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4" role="dialog" aria-modal="true" aria-labelledby="cashier-title">
      <form onSubmit={submit} className="w-full max-w-md rounded-2xl bg-white shadow-xl">
        <div className="flex items-start justify-between border-b border-slate-200 px-6 py-4">
          <h2 id="cashier-title" className="text-lg font-semibold text-slate-900">{isNew ? "Add cashier" : `Edit ${cashier!.fullName}`}</h2>
          <button type="button" onClick={onClose} aria-label="Close" className="rounded-lg p-2 text-slate-500 hover:bg-slate-100"><X className="h-5 w-5" /></button>
        </div>
        <div className="space-y-4 px-6 py-5">
          <div>
            <label htmlFor="cashier-name" className="block text-sm font-medium text-slate-700">Full name</label>
            <input id="cashier-name" required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} className={field} />
          </div>
          <div>
            <label htmlFor="cashier-phone" className="block text-sm font-medium text-slate-700">Their own phone (for their SMS code)</label>
            <input id="cashier-phone" required inputMode="tel" value={phone} onChange={(e) => setPhone(e.target.value)} placeholder="+2547…" className={field} />
          </div>
          <div>
            <label htmlFor="cashier-password" className="block text-sm font-medium text-slate-700">
              {isNew ? "Password" : "New password"} {!isNew && <span className="font-normal text-slate-500">(leave empty to keep)</span>}
            </label>
            <input id="cashier-password" type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)}
              placeholder="At least 8 characters" className={field} />
            <p className="mt-1 flex items-center gap-1 text-xs text-slate-500"><KeyRound className="h-3.5 w-3.5" /> Give it to them yourself. A new password signs them out.</p>
          </div>
        </div>
        <div className="flex justify-end gap-3 border-t border-slate-200 px-6 py-4">
          <button type="button" onClick={onClose} className="h-10 rounded-lg border border-slate-300 bg-white px-4 text-sm font-medium text-slate-700 hover:bg-slate-50">Cancel</button>
          <button type="submit" disabled={!ok || busy} className="inline-flex h-10 items-center gap-2 rounded-lg bg-blue-600 px-4 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-50">
            {busy && <Loader2 className="h-4 w-4 animate-spin" />} {isNew ? "Add" : "Save"}
          </button>
        </div>
      </form>
    </div>
  );
}

/** Who did what: every change and sign-in, newest first. */
export function StaffAudit() {
  const [who, setWho] = useState("");
  const [kind, setKind] = useState("");
  const [from, setFrom] = useState(weekAgo());
  const [to, setTo] = useState(today());
  const [page, setPage] = useState(1);
  const [data, setData] = useState<StaffAuditPageDto | null>(null);
  const [failed, setFailed] = useState(false);

  const load = useCallback(async () => {
    setFailed(false);
    try {
      const r = await getStaffAudit({ userId: who || undefined, entityType: kind || undefined, startDate: from || undefined, endDate: to || undefined, page, pageSize: 50 });
      if (r.success && r.data) setData(r.data); else setFailed(true);
    } catch { setFailed(true); }
  }, [who, kind, from, to, page]);
  useEffect(() => { load(); }, [load]);

  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1;
  const sel = "mt-1 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900";

  return (
    <section aria-labelledby="audit" className="rounded-2xl border border-slate-200 bg-white">
      <div className="flex flex-wrap items-end gap-3 border-b border-slate-200 px-5 py-3">
        <h3 id="audit" className="mr-auto text-base font-semibold text-slate-900">Audit: who did what</h3>
        <div>
          <label htmlFor="audit-who" className="block text-xs font-medium text-slate-600">Person</label>
          <select id="audit-who" value={who} onChange={(e) => { setWho(e.target.value); setPage(1); }} className={sel}>
            <option value="">Everyone</option>
            {(data?.people || []).map((p) => <option key={p.id} value={p.id}>{p.name} ({p.role})</option>)}
          </select>
        </div>
        <div>
          <label htmlFor="audit-kind" className="block text-xs font-medium text-slate-600">What</label>
          <select id="audit-kind" value={kind} onChange={(e) => { setKind(e.target.value); setPage(1); }} className={sel}>
            {AUDIT_KINDS.map((k) => <option key={k.value} value={k.value}>{k.label}</option>)}
          </select>
        </div>
        <div>
          <label htmlFor="audit-from" className="block text-xs font-medium text-slate-600">From</label>
          <input id="audit-from" type="date" value={from} max={to} onChange={(e) => { setFrom(e.target.value); setPage(1); }} className={sel} />
        </div>
        <div>
          <label htmlFor="audit-to" className="block text-xs font-medium text-slate-600">To</label>
          <input id="audit-to" type="date" value={to} min={from} onChange={(e) => { setTo(e.target.value); setPage(1); }} className={sel} />
        </div>
      </div>
      {failed ? (
        <p className="px-5 py-6 text-sm text-red-700">Couldn&apos;t load the audit. <button type="button" className="underline" onClick={load}>Try again</button></p>
      ) : !data ? (
        <p className="flex items-center gap-2 px-5 py-6 text-sm text-slate-500"><Loader2 className="h-4 w-4 animate-spin" /> Loading…</p>
      ) : data.items.length === 0 ? (
        <p className="px-5 py-6 text-sm text-slate-500">Nothing in these dates.</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[760px] text-sm">
            <thead>
              <tr className="border-b border-slate-200 text-left text-xs font-semibold text-slate-600">
                <th scope="col" className="px-5 py-2">When</th>
                <th scope="col" className="py-2 pr-3">Who</th>
                <th scope="col" className="py-2 pr-3">What</th>
                <th scope="col" className="py-2 pr-3">Details</th>
                <th scope="col" className="py-2 pr-5">From</th>
              </tr>
            </thead>
            <tbody className="text-slate-900">
              {data.items.map((i, n) => (
                <tr key={`${i.at}-${n}`} className="border-b border-slate-100" data-who={i.who}>
                  <td className="whitespace-nowrap px-5 py-2 tabular-nums">{fmtWhen(i.at)}</td>
                  <td className="py-2 pr-3">
                    <span className="font-medium">{i.who}</span>
                    <span className={`ml-2 rounded-full px-2 py-0.5 text-xs font-medium ${i.whoRole === "Cashier" ? "bg-amber-50 text-amber-800" : "bg-slate-100 text-slate-700"}`}>{i.whoRole}</span>
                  </td>
                  <td className="py-2 pr-3">{actionLabel(i.action)}{i.entityType !== "SignIn" ? ` · ${kindLabel(i.entityType)}` : ""}</td>
                  <td className="py-2 pr-3 text-slate-700">{i.details || "—"}</td>
                  <td className="whitespace-nowrap py-2 pr-5 text-slate-600">{i.ipAddress || "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between px-5 py-3 text-sm text-slate-600">
            <span>{data.totalCount} line{data.totalCount === 1 ? "" : "s"}</span>
            <div className="flex gap-2">
              <button type="button" disabled={page <= 1} onClick={() => setPage((p) => p - 1)} className="rounded-lg border border-slate-300 px-3 py-1.5 disabled:opacity-50">Newer</button>
              <span className="py-1.5">Page {page} of {pages}</span>
              <button type="button" disabled={page >= pages} onClick={() => setPage((p) => p + 1)} className="rounded-lg border border-slate-300 px-3 py-1.5 disabled:opacity-50">Older</button>
            </div>
          </div>
        </div>
      )}
    </section>
  );
}

/** Tells the menu badge to count again after alerts are read here. */
export const ALERTS_READ_EVENT = "sarif:staff-alerts-read";

/**
 * The manager's alerts: big rate moves, reversals and voided exchanges by cashiers. They also arrive
 * as a push on the manager's phone. No SMS (owner, 30 Nov: cost).
 */
export function StaffAlerts() {
  const [data, setData] = useState<OfficeAlertPageDto | null>(null);
  const [failed, setFailed] = useState(false);

  const load = useCallback(async () => {
    setFailed(false);
    try {
      const r = await getStaffAlerts(1, 30);
      if (r.success && r.data) setData(r.data); else setFailed(true);
    } catch { setFailed(true); }
  }, []);
  useEffect(() => { load(); }, [load]);

  const told = () => { try { window.dispatchEvent(new Event(ALERTS_READ_EVENT)); } catch {} };
  const readOne = async (id: string) => {
    const r = await markStaffAlertRead(id);
    if (r.success) { told(); await load(); }
  };
  const readAll = async () => {
    const r = await markAllStaffAlertsRead();
    if (r.success) { told(); toast.success("All alerts marked read"); await load(); }
    else toast.error(r.message || "Not changed");
  };

  return (
    <section aria-labelledby="alerts" className="rounded-2xl border border-slate-200 bg-white">
      <div className="flex items-center justify-between border-b border-slate-200 px-5 py-3">
        <h3 id="alerts" className="flex items-center gap-2 text-base font-semibold text-slate-900">
          <Bell className="h-4 w-4" /> Alerts
          {!!data?.unread && <span className="rounded-full bg-red-600 px-2 py-0.5 text-xs font-semibold text-white" data-testid="unread">{data.unread} new</span>}
        </h3>
        {!!data?.unread && <button type="button" onClick={readAll} className="text-sm font-medium text-blue-700 hover:underline">Mark all read</button>}
      </div>
      {failed ? (
        <p className="px-5 py-6 text-sm text-red-700">Couldn&apos;t load the alerts. <button type="button" className="underline" onClick={load}>Try again</button></p>
      ) : !data ? (
        <p className="flex items-center gap-2 px-5 py-6 text-sm text-slate-500"><Loader2 className="h-4 w-4 animate-spin" /> Loading…</p>
      ) : data.items.length === 0 ? (
        <p className="px-5 py-6 text-sm text-slate-500">No alerts. You&apos;ll get one here, and on your phone, when a cashier moves the rate more than 2%, reverses a posting or voids an exchange.</p>
      ) : (
        <ul className="divide-y divide-slate-100">
          {data.items.map((a) => (
            <li key={a.id} data-alert={a.kind} className={`flex items-start justify-between gap-3 px-5 py-3 ${a.isRead ? "" : "bg-amber-50/60"}`}>
              <div className="min-w-0">
                <p className="text-sm font-semibold text-slate-900">{a.title}</p>
                <p className="mt-0.5 text-sm text-slate-700">{a.body}</p>
                <p className="mt-0.5 text-xs text-slate-500">{fmtWhen(a.at)}</p>
              </div>
              {!a.isRead && (
                <button type="button" onClick={() => readOne(a.id)} aria-label={`Mark read: ${a.title}`} className="shrink-0 text-sm font-medium text-blue-700 hover:underline">Mark read</button>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
