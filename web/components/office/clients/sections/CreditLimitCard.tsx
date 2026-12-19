"use client";

import { useEffect, useState } from "react";
import { CreditCard, Loader2, ShieldCheck } from "lucide-react";
import { toast } from "sonner";
import { type ClientDto, creditDefault, creditMax, creditPresets, creditUse, currencyCode, formatMoney, updateClient } from "@/lib/api";
import { usePinGate } from "@/lib/usePinGate";

/**
 * A client's credit (owner, 18 Dec 2026): what they owe the bureau now, their limit and the room
 * left, on a meter that turns amber from 80% and red past the limit. The manager raises or lowers
 * the limit here in one tap (with the transaction PIN when the bureau has one), so a regular who
 * borrows every day gets a bigger limit once instead of an approval each time.
 */
export function CreditLimitCard({ client, homeCurrency, isManager, onSaved }: {
  client: ClientDto;
  homeCurrency: number;
  isManager: boolean;
  onSaved: (updated: ClientDto) => void;
}) {
  const limit = client.creditLimit ?? creditDefault(homeCurrency);
  const owed = client.creditOwed ?? 0;
  const { ratio, tone } = creditUse(owed, limit);
  const room = Math.max(0, limit - owed);
  const code = currencyCode(homeCurrency);
  const max = creditMax(homeCurrency);

  const [editing, setEditing] = useState(false);
  const [value, setValue] = useState(String(limit));
  const [saving, setSaving] = useState(false);
  const { gate, modal } = usePinGate();
  useEffect(() => { setValue(String(limit)); setEditing(false); }, [client.id, limit]);

  const typed = Number(value.replace(/[^0-9.]/g, ""));
  const invalid = !value.trim() || !Number.isFinite(typed) || typed < 0 || typed > max;

  const save = (next: number) => gate(async () => {
    setSaving(true);
    try {
      const r = await updateClient(client.id, { whatsAppNumber: client.whatsAppNumber, creditLimit: next });
      if (!r.success || !r.data) { toast.error(r.message || "Couldn't change the limit"); return; }
      toast.success(`${client.fullName} can now owe up to ${formatMoney(next, homeCurrency)}`);
      setEditing(false);
      onSaved(r.data);
    } finally { setSaving(false); }
  });

  const bar = tone === "over" ? "bg-red-500" : tone === "near" ? "bg-amber-500" : "bg-emerald-500";
  const badge = tone === "over"
    ? "bg-red-50 text-red-700 ring-red-200"
    : tone === "near" ? "bg-amber-50 text-amber-800 ring-amber-200" : "bg-emerald-50 text-emerald-700 ring-emerald-200";
  const status = tone === "over" ? "Over the limit" : tone === "near" ? "Near the limit" : owed > 0 ? "Within the limit" : "Owes nothing";

  return (
    <section aria-labelledby="credit-title" className="rounded-xl border border-slate-200 p-4">
      {modal}
      <div className="flex items-start justify-between gap-3">
        <div className="flex items-center gap-2">
          <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-blue-50"><CreditCard className="h-4 w-4 text-blue-600" /></span>
          <div>
            <h3 id="credit-title" className="text-sm font-semibold text-slate-900">Credit</h3>
            <p className="text-xs text-slate-600">
              Limit {formatMoney(limit, homeCurrency)}{client.creditLimitIsDefault !== false ? " (bureau default)" : ""}
            </p>
          </div>
        </div>
        <span className={`rounded-full px-2.5 py-1 text-xs font-semibold ring-1 ${badge}`}>{status}</span>
      </div>

      <div className="mt-4" role="meter" aria-label="Credit used" aria-valuemin={0} aria-valuemax={limit} aria-valuenow={Math.min(owed, limit)}
        aria-valuetext={`${formatMoney(owed, homeCurrency)} owed of ${formatMoney(limit, homeCurrency)}`}>
        <div className="h-2.5 w-full overflow-hidden rounded-full bg-slate-100">
          <div className={`h-full rounded-full transition-all ${bar}`} style={{ width: `${Math.round(ratio * 100)}%` }} />
        </div>
      </div>
      <dl className="mt-3 grid grid-cols-2 gap-3">
        <div>
          <dt className="text-xs text-slate-500">Owes the bureau</dt>
          <dd className={`text-base font-semibold tabular-nums ${owed > 0 ? "text-slate-900" : "text-slate-500"}`}>{formatMoney(owed, homeCurrency)}</dd>
        </div>
        <div className="text-right">
          <dt className="text-xs text-slate-500">{tone === "over" ? "Over by" : "Room left"}</dt>
          <dd className={`text-base font-semibold tabular-nums ${tone === "over" ? "text-red-600" : "text-emerald-700"}`}>
            {formatMoney(tone === "over" ? owed - limit : room, homeCurrency)}
          </dd>
        </div>
      </dl>
      {client.creditUnvalued && (
        <p className="mt-2 text-xs text-amber-800">They also owe a currency with no rate set today, which isn&apos;t counted here.</p>
      )}

      {isManager ? (
        !editing ? (
          <div className="mt-4 flex flex-wrap items-center gap-2">
            <span className="text-xs font-medium text-slate-600">Set limit:</span>
            {creditPresets(homeCurrency).map((p) => (
              <button key={p} type="button" disabled={saving || p === limit} onClick={() => save(p)}
                className={`rounded-full px-3 py-1 text-xs font-semibold ring-1 transition-colors disabled:cursor-default ${p === limit ? "bg-blue-600 text-white ring-blue-600" : "bg-white text-slate-700 ring-slate-300 hover:bg-slate-50"}`}>
                {(p / (code === "UGX" ? 1_000_000 : 1_000)).toLocaleString("en-US")}{code === "UGX" ? "M" : "k"}
              </button>
            ))}
            <button type="button" onClick={() => setEditing(true)} className="text-xs font-semibold text-blue-700 hover:underline">Other amount</button>
            {saving && <Loader2 className="h-4 w-4 animate-spin text-blue-600" aria-label="Saving" />}
          </div>
        ) : (
          // A div, not a form: this card sits inside the client's edit form.
          <div className="mt-4 flex items-start gap-2">
            <div className="flex-1">
              <label htmlFor="credit-limit-input" className="sr-only">Credit limit in {code}</label>
              <div className="flex items-center rounded-lg border border-slate-300 bg-white focus-within:border-blue-500 focus-within:ring-4 focus-within:ring-blue-500/10">
                <span className="pl-3 text-sm font-semibold text-slate-500">{code}</span>
                <input id="credit-limit-input" inputMode="numeric" autoFocus value={value}
                  onChange={(e) => setValue(e.target.value)} aria-invalid={invalid}
                  onKeyDown={(e) => { if (e.key === "Enter") { e.preventDefault(); if (!invalid) save(Math.round(typed)); } }}
                  className="w-full bg-transparent px-2 py-2 text-sm font-semibold tabular-nums text-slate-900 outline-none" />
              </div>
              <p className={`mt-1 text-xs ${invalid ? "text-red-600" : "text-slate-500"}`}>From 0 (no credit) up to {formatMoney(max, homeCurrency)}.</p>
            </div>
            <button type="button" onClick={() => save(Math.round(typed))} disabled={invalid || saving}
              className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-3 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-50">
              {saving ? <Loader2 className="h-4 w-4 animate-spin" /> : <ShieldCheck className="h-4 w-4" />}Save
            </button>
            <button type="button" onClick={() => { setEditing(false); setValue(String(limit)); }} className="rounded-lg px-3 py-2 text-sm font-semibold text-slate-600 hover:bg-slate-100">Cancel</button>
          </div>
        )
      ) : (
        <p className="mt-3 text-xs text-slate-500">Past the limit, the manager approves with their PIN. Only the manager can change the limit.</p>
      )}
    </section>
  );
}
