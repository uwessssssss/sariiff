"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { AlertTriangle, CheckCircle2, CircleDashed, Download, Loader2, RefreshCw, XCircle } from "lucide-react";
import { currencyCode, formatMoney, getTrialBalance, type TrialBalance as TrialBalanceData } from "@/lib/api";
import { localDate } from "@/lib/dates";

/**
 * The trial balance (owner, 18 Dec 2026: "In and out must be equal when everything is posted
 * correctly. The difference must be zero."). Rebuilt 19 Dec 2026 (fix list TB1–TB8):
 *  - at the end of any day, each account's closing balance in one column, debits equal to credits;
 *  - the same in the home currency, where exchange profit, spread, income, expenses and
 *    revaluation explain the net assets, and "not explained" must be 0;
 *  - checks that can fail on their own (accounts, the float from 0, fundings, exchange legs);
 *  - a CSV of it all.
 */
export function TrialBalance() {
  const today = localDate();
  const [asOf, setAsOf] = useState(today);
  const [data, setData] = useState<TrialBalanceData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const seq = useRef(0);   // only the latest day asked for fills the screen

  const load = useCallback(async () => {
    const mine = ++seq.current;
    setBusy(true);
    setError(null);
    try {
      const r = await getTrialBalance(asOf === today ? undefined : asOf);
      if (mine !== seq.current) return;
      if (r.success && r.data) setData(r.data);
      else { setData(null); setError(r.message || "Couldn't load the trial balance."); }
    } catch {
      if (mine === seq.current) setError("Couldn't load the trial balance.");
    } finally {
      if (mine === seq.current) setBusy(false);
    }
  }, [asOf, today]);

  useEffect(() => { load(); }, [load]);

  const amount = (n: number | null | undefined, cur: number) => (n == null ? "" : formatMoney(n, cur).replace(/^-?[A-Z]{3} /, (m) => (m.startsWith("-") ? "-" : "")));
  const blank = (n: number, cur: number) => (n ? amount(n, cur) : "");

  const downloadCsv = () => {
    if (!data) return;
    const q = (v: string | number | null | undefined) => `"${String(v ?? "").replace(/"/g, '""')}"`;
    const rows: (string | number | null | undefined)[][] = [["Trial balance at the end of", data.asOf.slice(0, 10)], []];
    for (const c of data.currencies) {
      rows.push([c.code], ["Group", "Account", "Debit", "Credit", "Holds", "Not explained"]);
      for (const l of c.lines) rows.push([l.group, l.count ? `${l.name} (${l.count})` : l.name, l.debit || "", l.credit || "", l.held ?? "", l.mismatch ?? ""]);
      rows.push(["", "Total", c.totalDebit, c.totalCredit, "", `Difference ${c.difference}`], []);
    }
    if (data.home.available) {
      rows.push([`In ${currencyCode(data.homeCurrency)} at the valuation rate`], ["", "Line", "Debit", "Credit"]);
      for (const l of data.home.lines) rows.push(["", l.name, l.debit || "", l.credit || ""]);
      rows.push(["", "Total", data.home.totalDebit, data.home.totalCredit], []);
    }
    rows.push(["Check", "Result", "Detail"]);
    for (const c of data.checks) rows.push([c.name, c.ok == null ? "Not run" : c.ok ? "Passed" : "Failed", c.detail]);
    const blob = new Blob([rows.map((r) => r.map(q).join(",")).join("\n")], { type: "text/csv" });
    const a = document.createElement("a");
    a.href = URL.createObjectURL(blob);
    a.download = `trial-balance-${data.asOf.slice(0, 10)}.csv`;
    a.click();
    URL.revokeObjectURL(a.href);
  };

  return (
    <section aria-labelledby="trial-balance-title" className="rounded-xl border border-slate-200 bg-white">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-200 p-4">
        <div className="max-w-2xl">
          <h3 id="trial-balance-title" className="text-base font-semibold text-slate-900">Trial balance</h3>
          <p className="mt-0.5 text-sm text-slate-600">
            Each account&apos;s balance at the end of the day, debit or credit. In each currency, debits must equal credits. In {data ? currencyCode(data.homeCurrency) : "the home currency"}, profit, income, expenses and revaluation must explain everything the bureau holds.
          </p>
        </div>
        <div className="flex flex-wrap items-end gap-2">
          <label className="text-xs font-medium text-slate-600">
            At the end of
            <input type="date" value={asOf} max={today} onChange={(e) => setAsOf(e.target.value || today)}
              className="mt-1 block min-h-[40px] rounded-lg border border-slate-300 px-2 text-sm text-slate-900" />
          </label>
          <button type="button" onClick={load} disabled={busy}
            className="inline-flex min-h-[40px] items-center gap-2 rounded-lg border border-slate-300 px-3 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60">
            {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <RefreshCw className="h-4 w-4" aria-hidden />}
            Check again
          </button>
          <button type="button" onClick={downloadCsv} disabled={!data}
            className="inline-flex min-h-[40px] items-center gap-2 rounded-lg border border-slate-300 px-3 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60">
            <Download className="h-4 w-4" aria-hidden /> CSV
          </button>
        </div>
      </div>

      {error && <p role="alert" className="m-4 rounded-lg bg-red-50 px-4 py-3 text-sm text-red-700">{error}</p>}
      {!data && !error && (
        <p className="flex items-center gap-2 p-4 text-sm text-slate-600"><Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Adding up every posting…</p>
      )}

      {data && (
        <div className="space-y-5 p-4">
          {data.ok ? (
            <p role="status" className="flex items-start gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800">
              <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
              {data.isToday
                ? "Balanced. Debits equal credits in every currency, nothing is unexplained in the home currency, and every check passed."
                : "Balanced at the end of that day: debits equal credits in every currency, and nothing is unexplained in the home currency."}
            </p>
          ) : (
            <div role="alert" className="rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800">
              <p className="flex items-center gap-2 font-semibold"><AlertTriangle className="h-4 w-4 shrink-0" aria-hidden /> Not balanced</p>
              <ul className="mt-2 list-disc space-y-1 pl-6">
                {data.problems.map((p, i) => <li key={i}>{p}</li>)}
              </ul>
            </div>
          )}

          <ul aria-label="Checks" className="grid gap-2 sm:grid-cols-2">
            {data.checks.map((c) => (
              <li key={c.name} className="flex items-start gap-2 rounded-lg border border-slate-200 px-3 py-2 text-sm">
                {c.ok == null ? <CircleDashed className="mt-0.5 h-4 w-4 shrink-0 text-slate-400" aria-label="Not run" />
                  : c.ok ? <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-600" aria-label="Passed" />
                  : <XCircle className="mt-0.5 h-4 w-4 shrink-0 text-red-600" aria-label="Failed" />}
                <span>
                  <span className="block font-medium text-slate-900">{c.name}</span>
                  <span className="block text-slate-600">{c.detail}</span>
                </span>
              </li>
            ))}
          </ul>

          {data.home.available && (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[560px] text-sm">
                <caption className="pb-2 text-left font-semibold text-slate-900">
                  In {currencyCode(data.homeCurrency)}, at the valuation rate{" "}
                  <span className={data.home.ok ? "text-emerald-700" : "text-red-700"}>
                    {data.home.ok ? "· nothing unexplained" : `· ${amount(data.home.notExplained, data.homeCurrency)} not explained`}
                  </span>
                </caption>
                <thead>
                  <tr className="border-b border-slate-200 text-left text-xs uppercase tracking-wide text-slate-500">
                    <th scope="col" className="py-2 pr-3">Line</th>
                    <th scope="col" className="py-2 pr-3 text-right">Debit</th>
                    <th scope="col" className="py-2 text-right">Credit</th>
                  </tr>
                </thead>
                <tbody>
                  {data.home.lines.map((l) => {
                    const off = l.name === "Not explained";
                    return (
                      <tr key={l.name} className={`border-b border-slate-100 ${off ? "bg-red-50" : ""}`}>
                        <th scope="row" className="py-2 pr-3 text-left font-normal">
                          <span className={off ? "font-semibold text-red-700" : "text-slate-900"}>{l.name}</span>
                          {l.note && <span className="block text-xs text-slate-500">{l.note}</span>}
                        </th>
                        <td className="py-2 pr-3 text-right tabular-nums">{blank(l.debit, data.homeCurrency)}</td>
                        <td className="py-2 text-right tabular-nums">{blank(l.credit, data.homeCurrency)}</td>
                      </tr>
                    );
                  })}
                </tbody>
                <tfoot>
                  <tr className="font-semibold text-slate-900">
                    <th scope="row" className="py-2 pr-3 text-left">Total</th>
                    <td className="py-2 pr-3 text-right tabular-nums">{amount(data.home.totalDebit, data.homeCurrency)}</td>
                    <td className="py-2 text-right tabular-nums">{amount(data.home.totalCredit, data.homeCurrency)}</td>
                  </tr>
                </tfoot>
              </table>
            </div>
          )}
          {!data.home.available && data.home.reason && (
            <p className="rounded-lg bg-slate-50 px-4 py-3 text-sm text-slate-600">Home-currency total: {data.home.reason}</p>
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
                    {data.isToday && <th scope="col" className="py-2 pr-3 text-right">Holds</th>}
                    {data.isToday && <th scope="col" className="py-2 text-right">Not explained</th>}
                  </tr>
                </thead>
                <tbody>
                  {c.lines.map((l, i) => {
                    const off = l.mismatch != null && Math.abs(l.mismatch) >= 0.01;
                    return (
                      <tr key={i} className={`border-b border-slate-100 ${off ? "bg-red-50" : ""}`}>
                        <th scope="row" className="py-2 pr-3 text-left font-normal">
                          <span className="text-slate-900">{l.name}{l.count ? ` · ${l.count}` : ""}</span>
                          {l.group !== l.name && <span className="block text-xs text-slate-500">{l.group}</span>}
                        </th>
                        <td className="py-2 pr-3 text-right tabular-nums">{blank(l.debit, c.currency)}</td>
                        <td className="py-2 pr-3 text-right tabular-nums">{blank(l.credit, c.currency)}</td>
                        {data.isToday && <td className="py-2 pr-3 text-right tabular-nums text-slate-600">{amount(l.held, c.currency)}</td>}
                        {data.isToday && (
                          <td className={`py-2 text-right tabular-nums ${off ? "font-semibold text-red-700" : "text-slate-500"}`}>
                            {l.mismatch == null ? "" : off ? amount(l.mismatch, c.currency) : "0"}
                          </td>
                        )}
                      </tr>
                    );
                  })}
                </tbody>
                <tfoot>
                  <tr className="font-semibold text-slate-900">
                    <th scope="row" className="py-2 pr-3 text-left">Total</th>
                    <td className="py-2 pr-3 text-right tabular-nums">{amount(c.totalDebit, c.currency)}</td>
                    <td className="py-2 pr-3 text-right tabular-nums">{amount(c.totalCredit, c.currency)}</td>
                    {data.isToday ? (
                      <td colSpan={2} className={`py-2 text-right ${c.ok ? "text-emerald-700" : "text-red-700"}`}>
                        Difference {amount(c.difference, c.currency)}
                      </td>
                    ) : null}
                  </tr>
                  {!data.isToday && (
                    <tr><td colSpan={3} className={`pb-2 text-right text-sm font-semibold ${c.ok ? "text-emerald-700" : "text-red-700"}`}>Difference {amount(c.difference, c.currency)}</td></tr>
                  )}
                </tfoot>
              </table>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}
