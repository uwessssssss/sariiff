"use client";

import { useCallback, useEffect, useState } from "react";
import { AlertTriangle, CheckCircle2, Loader2, RefreshCw } from "lucide-react";
import { formatMoney, getTrialBalance, type TrialBalance as TrialBalanceData } from "@/lib/api";

/**
 * The trial balance (owner, 18 Dec 2026: "In and out must be equal when everything is posted
 * correctly. The difference must be zero."). Every posting has two sides; added up over every
 * account, debits equal credits in each currency. Each account must also hold what its opening
 * and postings make. Anything else is listed in plain words.
 */
export function TrialBalance() {
  const [data, setData] = useState<TrialBalanceData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const load = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      const r = await getTrialBalance();
      if (r.success && r.data) setData(r.data);
      else setError(r.message || "Couldn't load the trial balance.");
    } catch {
      setError("Couldn't load the trial balance.");
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => { load(); }, [load]);

  const amount = (n: number | null | undefined, cur: number) => (n == null ? "" : formatMoney(n, cur).replace(/^[A-Z]{3} /, ""));

  return (
    <section aria-labelledby="trial-balance-title" className="rounded-xl border border-slate-200 bg-white">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-200 p-4">
        <div>
          <h3 id="trial-balance-title" className="text-base font-semibold text-slate-900">Trial balance</h3>
          <p className="mt-0.5 text-sm text-slate-600">
            Every posting has two sides. Added up over every account, debits must equal credits in each currency, and each account must hold what its opening and postings make. All time, as of now.
          </p>
        </div>
        <button type="button" onClick={load} disabled={busy}
          className="inline-flex min-h-[40px] items-center gap-2 rounded-lg border border-slate-300 px-3 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60">
          {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <RefreshCw className="h-4 w-4" aria-hidden />}
          Check again
        </button>
      </div>

      {error && <p role="alert" className="m-4 rounded-lg bg-red-50 px-4 py-3 text-sm text-red-700">{error}</p>}
      {!data && !error && (
        <p className="flex items-center gap-2 p-4 text-sm text-slate-600"><Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Adding up every posting…</p>
      )}

      {data && (
        <div className="space-y-4 p-4">
          {data.ok ? (
            <p role="status" className="flex items-start gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800">
              <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
              Balanced. Debits equal credits in every currency (difference 0), and every account holds what its postings say.
            </p>
          ) : (
            <div role="alert" className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
              <p className="flex items-center gap-2 font-semibold"><AlertTriangle className="h-4 w-4 shrink-0" aria-hidden /> Not balanced</p>
              <ul className="mt-2 list-disc space-y-1 pl-6">
                {data.problems.map((p, i) => <li key={i}>{p}</li>)}
              </ul>
            </div>
          )}

          {data.currencies.map((c) => (
            <div key={c.currency} className="overflow-x-auto">
              <table className="w-full min-w-[640px] text-sm">
                <caption className="pb-2 text-left font-semibold text-slate-900">
                  {c.code}{" "}
                  <span className={c.ok ? "text-emerald-700" : "text-red-700"}>
                    {c.ok ? "· balanced" : `· difference ${amount(c.difference, c.currency)}`}
                  </span>
                </caption>
                <thead>
                  <tr className="border-b border-slate-200 text-left text-xs uppercase tracking-wide text-slate-500">
                    <th scope="col" className="py-2 pr-3">Account</th>
                    <th scope="col" className="py-2 pr-3 text-right">Debit</th>
                    <th scope="col" className="py-2 pr-3 text-right">Credit</th>
                    <th scope="col" className="py-2 pr-3 text-right">Holds</th>
                    <th scope="col" className="py-2 text-right">Not explained</th>
                  </tr>
                </thead>
                <tbody>
                  {c.lines.map((l, i) => {
                    const off = l.mismatch != null && Math.abs(l.mismatch) >= 0.01;
                    return (
                      <tr key={i} className={`border-b border-slate-100 ${off ? "bg-red-50" : ""}`}>
                        <th scope="row" className="py-2 pr-3 text-left font-normal">
                          <span className="text-slate-900">{l.name}</span>
                          {l.group !== l.name && <span className="block text-xs text-slate-500">{l.group}</span>}
                        </th>
                        <td className="py-2 pr-3 text-right tabular-nums">{amount(l.debit, c.currency)}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{amount(l.credit, c.currency)}</td>
                        <td className="py-2 pr-3 text-right tabular-nums text-slate-600">{amount(l.held, c.currency)}</td>
                        <td className={`py-2 text-right tabular-nums ${off ? "font-semibold text-red-700" : "text-slate-400"}`}>
                          {l.mismatch == null ? "" : off ? amount(l.mismatch, c.currency) : "0"}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
                <tfoot>
                  <tr className="font-semibold text-slate-900">
                    <th scope="row" className="py-2 pr-3 text-left">Total</th>
                    <td className="py-2 pr-3 text-right tabular-nums">{amount(c.totalDebit, c.currency)}</td>
                    <td className="py-2 pr-3 text-right tabular-nums">{amount(c.totalCredit, c.currency)}</td>
                    <td colSpan={2} className={`py-2 text-right ${c.ok ? "text-emerald-700" : "text-red-700"}`}>
                      Difference {amount(c.difference, c.currency)}
                    </td>
                  </tr>
                </tfoot>
              </table>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
