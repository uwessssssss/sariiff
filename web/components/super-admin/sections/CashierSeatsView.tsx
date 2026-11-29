"use client";

import { useCallback, useEffect, useState } from "react";
import { Loader2 } from "lucide-react";
import { toast } from "sonner";
import { getCashierSeats, setCashierSeats, type CashierSeatUsageDto } from "@/lib/api";

/**
 * Cashier seats per bureau: how many each pays for, how many are switched on now, and the most
 * at once this and last month. Bill on the most at once: switching cashiers off before the
 * billing date doesn't lower it.
 */
export function CashierSeatsView() {
  const [rows, setRows] = useState<CashierSeatUsageDto[] | null>(null);
  const [failed, setFailed] = useState(false);
  const [draft, setDraft] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState<string | null>(null);

  const load = useCallback(async () => {
    setFailed(false);
    try {
      const r = await getCashierSeats();
      if (r.success && r.data) setRows(r.data); else setFailed(true);
    } catch { setFailed(true); }
  }, []);
  useEffect(() => { load(); }, [load]);

  const save = async (row: CashierSeatUsageDto) => {
    const n = Number(draft[row.companyId]);
    if (!Number.isInteger(n) || n < 0) { toast.error("Seats must be a whole number, 0 or more"); return; }
    setSaving(row.companyId);
    try {
      const r = await setCashierSeats(row.companyId, n);
      if (r.success) {
        toast.success(`${row.companyName}: ${n} cashier seat${n === 1 ? "" : "s"}`);
        setDraft((d) => { const x = { ...d }; delete x[row.companyId]; return x; });
        await load();
      } else toast.error(r.message || "Not saved");
    } finally { setSaving(null); }
  };

  const totals = (rows || []).reduce((t, r) => ({ seats: t.seats + r.seats, active: t.active + r.active, peak: t.peak + r.peakThisMonth, last: t.last + r.peakLastMonth }), { seats: 0, active: 0, peak: 0, last: 0 });

  return (
    <div className="space-y-5">
      <div>
        <h2 className="text-2xl font-semibold text-slate-900">Cashier seats</h2>
        <p className="mt-1 max-w-3xl text-sm text-slate-500">
          Each bureau&apos;s manager adds their own cashiers, up to the seats set here. Bill on <strong className="font-semibold text-slate-700">most at once</strong>:
          switching a cashier off before the billing date doesn&apos;t lower it.
        </p>
      </div>
      {failed ? (
        <p className="text-sm text-red-700">Couldn&apos;t load the seats. <button type="button" className="underline" onClick={load}>Try again</button></p>
      ) : !rows ? (
        <p className="flex items-center gap-2 text-sm text-slate-500"><Loader2 className="h-4 w-4 animate-spin" /> Loading…</p>
      ) : (
        <div className="overflow-x-auto rounded-2xl border border-slate-200 bg-white">
          <table className="w-full min-w-[760px] text-sm">
            <thead>
              <tr className="border-b border-slate-200 text-left text-xs font-semibold text-slate-600">
                <th scope="col" className="px-5 py-2">Bureau</th>
                <th scope="col" className="py-2 pr-3 text-right">Seats paid</th>
                <th scope="col" className="py-2 pr-3 text-right">Switched on now</th>
                <th scope="col" className="py-2 pr-3 text-right">All cashiers</th>
                <th scope="col" className="py-2 pr-3 text-right">Most at once, this month</th>
                <th scope="col" className="py-2 pr-3 text-right">Most at once, last month</th>
                <th scope="col" className="py-2 pr-5"><span className="sr-only">Change seats</span></th>
              </tr>
            </thead>
            <tbody className="tabular-nums text-slate-900">
              {rows.map((r) => (
                <tr key={r.companyId} className="border-b border-slate-100" data-bureau={r.companyCode}>
                  <th scope="row" className="px-5 py-2 text-left font-medium">{r.companyName} <span className="font-normal text-slate-500">{r.companyCode}</span></th>
                  <td className="py-2 pr-3 text-right">{r.seats}</td>
                  <td className="py-2 pr-3 text-right">{r.active}</td>
                  <td className="py-2 pr-3 text-right">{r.total}</td>
                  <td className="py-2 pr-3 text-right font-semibold">{r.peakThisMonth}</td>
                  <td className="py-2 pr-3 text-right">{r.peakLastMonth}</td>
                  <td className="py-2 pr-5">
                    <div className="flex items-center justify-end gap-2">
                      <label htmlFor={`seats-${r.companyId}`} className="sr-only">Seats for {r.companyName}</label>
                      <input id={`seats-${r.companyId}`} inputMode="numeric" value={draft[r.companyId] ?? String(r.seats)}
                        onChange={(e) => setDraft((d) => ({ ...d, [r.companyId]: e.target.value }))}
                        className="w-16 rounded-lg border border-slate-300 px-2 py-1.5 text-right text-sm text-slate-900" />
                      <button type="button" onClick={() => save(r)} disabled={saving === r.companyId || (draft[r.companyId] ?? String(r.seats)) === String(r.seats)}
                        className="rounded-lg bg-emerald-700 px-3 py-1.5 text-sm font-semibold text-white hover:bg-emerald-800 disabled:opacity-50">Save</button>
                    </div>
                  </td>
                </tr>
              ))}
              <tr className="font-semibold">
                <th scope="row" className="px-5 py-2 text-left">All bureaus</th>
                <td className="py-2 pr-3 text-right">{totals.seats}</td>
                <td className="py-2 pr-3 text-right">{totals.active}</td>
                <td className="py-2 pr-3 text-right" />
                <td className="py-2 pr-3 text-right">{totals.peak}</td>
                <td className="py-2 pr-3 text-right">{totals.last}</td>
                <td />
              </tr>
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
