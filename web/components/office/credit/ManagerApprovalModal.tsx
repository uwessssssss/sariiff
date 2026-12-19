"use client";

import { useEffect, useRef, useState } from "react";
import { AlertTriangle, Loader2, ShieldCheck, X } from "lucide-react";
import { type CreditLimitRefusal, creditUse, currencyCode, formatMoney } from "@/lib/api";

/**
 * Past a client's credit limit (owner, 18 Dec 2026): the cashier sees what the client would owe,
 * their limit and how far over, and the manager types their approval PIN on this screen. The
 * posting is then sent again with it. Nothing is posted until the server accepts the PIN.
 */
export function ManagerApprovalModal({ refusal, message, onApprove, onClose }: {
  refusal: CreditLimitRefusal | null;
  /** The server's words for a wrong or locked PIN, shown under the boxes. */
  message?: string;
  onApprove: (pin: string) => Promise<void>;
  onClose: () => void;
}) {
  const [digits, setDigits] = useState(["", "", "", ""]);
  const [sending, setSending] = useState(false);
  const refs = [useRef<HTMLInputElement>(null), useRef<HTMLInputElement>(null), useRef<HTMLInputElement>(null), useRef<HTMLInputElement>(null)];
  const open = !!refusal;

  useEffect(() => {
    if (!open) return;
    setDigits(["", "", "", ""]); setSending(false);
    setTimeout(() => refs[0].current?.focus(), 50);
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") onClose(); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, refusal]);

  if (!refusal) return null;
  const home = refusal.currency;
  const { ratio } = creditUse(refusal.wouldOwe, refusal.limit);
  const unvalued = refusal.unvalued?.length > 0;

  const type = async (i: number, v: string) => {
    if (!/^\d?$/.test(v) || sending) return;
    const next = [...digits]; next[i] = v; setDigits(next);
    if (v && i < 3) refs[i + 1].current?.focus();
    if (v && i === 3 && next.every(Boolean)) {
      setSending(true);
      try { await onApprove(next.join("")); } finally { setSending(false); setDigits(["", "", "", ""]); setTimeout(() => refs[0].current?.focus(), 50); }
    }
  };

  return (
    <div className="fixed inset-0 z-[200] flex items-center justify-center bg-black/50 p-4 backdrop-blur-sm" role="dialog" aria-modal="true" aria-labelledby="approval-title">
      <div className="w-full max-w-md overflow-hidden rounded-2xl bg-white shadow-2xl">
        <div className="flex items-start justify-between gap-3 bg-amber-50 px-6 py-4">
          <div className="flex items-start gap-3">
            <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-amber-100"><AlertTriangle className="h-5 w-5 text-amber-700" /></span>
            <div>
              <h2 id="approval-title" className="text-base font-semibold text-slate-900">Past {refusal.clientName}&apos;s credit limit</h2>
              <p className="mt-0.5 text-sm text-slate-700">The manager can approve this one with their PIN.</p>
            </div>
          </div>
          <button type="button" aria-label="Close" onClick={onClose} className="rounded-lg p-1.5 hover:bg-amber-100"><X className="h-4 w-4 text-slate-600" /></button>
        </div>

        <div className="px-6 py-5">
          {unvalued ? (
            <p className="rounded-lg bg-slate-50 px-3 py-2.5 text-sm text-slate-700">
              They would owe {refusal.unvalued.map(currencyCode).join(" and ")}, which has no rate set today, so it can&apos;t be checked against their limit of {formatMoney(refusal.limit, home)}.
            </p>
          ) : (
            <>
              <dl className="grid grid-cols-3 gap-2 text-center">
                <div className="rounded-lg bg-slate-50 px-2 py-2.5">
                  <dt className="text-xs text-slate-500">Would owe</dt>
                  <dd className="text-sm font-semibold tabular-nums text-slate-900">{formatMoney(refusal.wouldOwe, home)}</dd>
                </div>
                <div className="rounded-lg bg-slate-50 px-2 py-2.5">
                  <dt className="text-xs text-slate-500">Limit</dt>
                  <dd className="text-sm font-semibold tabular-nums text-slate-900">{formatMoney(refusal.limit, home)}</dd>
                </div>
                <div className="rounded-lg bg-red-50 px-2 py-2.5">
                  <dt className="text-xs text-red-700">Over by</dt>
                  <dd className="text-sm font-semibold tabular-nums text-red-700">{formatMoney(refusal.over, home)}</dd>
                </div>
              </dl>
              <div className="mt-3 h-2 w-full overflow-hidden rounded-full bg-slate-100" aria-hidden="true">
                <div className="h-full rounded-full bg-red-500" style={{ width: `${Math.round(ratio * 100)}%` }} />
              </div>
            </>
          )}

          {refusal.managerPinSet ? (
            <>
              <p className="mt-5 text-center text-sm font-semibold text-slate-800">Manager&apos;s approval PIN</p>
              <div className="mt-3 flex justify-center gap-3">
                {digits.map((d, i) => (
                  <input key={i} ref={refs[i]} type="password" inputMode="numeric" maxLength={1} value={d} disabled={sending}
                    aria-label={`PIN digit ${i + 1}`}
                    onChange={(e) => type(i, e.target.value)}
                    onKeyDown={(e) => { if (e.key === "Backspace" && !digits[i] && i > 0) refs[i - 1].current?.focus(); }}
                    className="h-14 w-14 rounded-xl border-2 border-slate-200 bg-slate-50 text-center text-2xl font-bold outline-none transition-all focus:border-amber-500 focus:ring-2 focus:ring-amber-200 disabled:opacity-50" />
                ))}
              </div>
              <div className="mt-3 min-h-[1.25rem] text-center text-sm">
                {sending ? <span className="inline-flex items-center gap-1.5 text-amber-700"><Loader2 className="h-4 w-4 animate-spin" />Checking…</span>
                  : message ? <span className="font-medium text-red-600">{message}</span> : null}
              </div>
            </>
          ) : (
            <p className="mt-5 flex gap-2 rounded-lg border border-slate-200 px-3 py-2.5 text-sm text-slate-700">
              <ShieldCheck className="h-4 w-4 shrink-0 text-slate-500" />
              The manager hasn&apos;t set an approval PIN yet. They can post this themselves, or set one in Settings.
            </p>
          )}

          <p className="mt-4 text-center text-xs text-slate-500">
            For a regular who borrows often, the manager can raise their limit once on the client&apos;s page.
          </p>
          <button type="button" onClick={onClose} className="mt-4 w-full rounded-lg bg-slate-100 px-4 py-2.5 text-sm font-semibold text-slate-700 hover:bg-slate-200">Cancel</button>
        </div>
      </div>
    </div>
  );
}
