"use client";

import { useState } from "react";
import { Wrench } from "lucide-react";
import { toast } from "sonner";
import { correctAccountExchanges, type AccountExchangeCorrection as Row } from "@/lib/api";
import { confirmAction } from "@/lib/confirm";

/**
 * One-off correction (16 Dec 2026). Exchanges inside a client's account used to move the float
 * too, so the bureau's currency was on the books twice. Preview lists every bureau's affected
 * exchanges and what changes; nothing is written until Apply.
 */
export function AccountExchangeCorrection() {
  const [rows, setRows] = useState<Row[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [applied, setApplied] = useState(false);

  const run = async (apply: boolean) => {
    if (apply) {
      const ok = await confirmAction({
        title: "Apply the correction?",
        message: "Every listed exchange is taken out of its bureau's float and its profit re-booked as the spread against mid. Client balances do not change.",
        confirmLabel: "Apply correction",
        tone: "danger",
      });
      if (!ok) return;
    }
    setBusy(true);
    try {
      const r = await correctAccountExchanges(apply);
      if (!r.success) { toast.error(r.message || "The correction failed"); return; }
      setRows(r.data || []);
      if (apply) { setApplied(true); toast.success("Correction applied"); }
    } finally { setBusy(false); }
  };

  const total = (rows || []).reduce((n, r) => n + r.exchangesCorrected, 0);
  const fmt = (n: number) => n.toLocaleString("en-US", { maximumFractionDigits: 2 });

  return (
    <div className="rounded-xl border border-slate-200 bg-white p-6">
      <div className="mb-2 flex items-center gap-2">
        <Wrench className="h-5 w-5 text-blue-600" aria-hidden="true" />
        <h2 className="text-lg font-semibold text-slate-900">Correction: client-account exchanges in the float</h2>
      </div>
      <p className="mb-4 text-sm text-slate-600">
        Before 16 Dec 2026, an exchange inside a client&apos;s account also moved the float, so the same currency was counted in the till and in the float.
        Preview shows what would change; nothing is written until you apply it.
      </p>
      <div className="flex flex-wrap gap-2">
        <button type="button" onClick={() => run(false)} disabled={busy}
          className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-semibold text-slate-800 hover:bg-slate-50 disabled:opacity-60">
          {busy && !applied ? "Working…" : "Preview"}
        </button>
        {rows && total > 0 && !applied && (
          <button type="button" onClick={() => run(true)} disabled={busy}
            className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-60">
            Apply correction ({total} exchange{total === 1 ? "" : "s"})
          </button>
        )}
      </div>

      {rows && rows.length === 0 && (
        <p className="mt-4 rounded-lg bg-emerald-50 px-3 py-2 text-sm text-emerald-800">Nothing to correct: no client-account exchange moves a float.</p>
      )}
      {rows && rows.length > 0 && (
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[640px] text-sm">
            <thead>
              <tr className="text-left text-xs uppercase tracking-wide text-slate-600">
                <th className="pb-2">Bureau</th>
                <th className="pb-2 text-right">Exchanges</th>
                <th className="pb-2 text-right">Profit before → after</th>
                <th className="pb-2 text-right">Float home money</th>
                <th className="pb-2">Float stock</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.companyId} className="border-t border-slate-100 align-top">
                  <td className="py-2 font-medium text-slate-900">
                    {r.companyName}
                    <span className="block text-xs font-normal text-slate-500">{r.codes.join(", ")}</span>
                    {r.warning && <span role="alert" className="mt-1 block text-xs font-normal text-red-700">{r.warning}</span>}
                  </td>
                  <td className="py-2 text-right tabular-nums">{r.exchangesCorrected}</td>
                  <td className="py-2 text-right tabular-nums">{fmt(r.profitBefore)} → {fmt(r.profitAfter)}</td>
                  <td className="py-2 text-right tabular-nums">{r.floatHomeChange >= 0 ? "+" : ""}{fmt(r.floatHomeChange)}</td>
                  <td className="py-2 text-slate-700">{r.foreignStockChange}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {applied && <p className="mt-3 text-sm text-emerald-800">Applied. Run Preview again to confirm nothing is left.</p>}
        </div>
      )}
    </div>
  );
}
