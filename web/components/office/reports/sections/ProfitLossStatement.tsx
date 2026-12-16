"use client";

import { type ReactNode, useEffect, useState } from "react";
import { AlertTriangle, CheckCircle2 } from "lucide-react";
import { toast } from "sonner";
import { currencyCode, formatMoney, getOfficialRates, setOfficialRate, type ProfitLossLine } from "@/lib/api";
import { useAuth } from "@/providers/AuthProvider";
import { type ReportsVM } from "../useReports";

/**
 * The profit and loss statement the server works out (16 Dec 2026): realised exchange profit
 * and other income, less expenses, gives operating profit (what may be settled out); the
 * period's revaluation of foreign stock gives profit including revaluation (never settled).
 */
export function ProfitLossStatement({ vm }: { vm: ReportsVM }) {
  const s = vm.profitLossData?.statement;
  const { user } = useAuth();
  const isManager = user?.staffRole !== "Cashier";
  const [official, setOfficial] = useState<Record<number, string>>({});
  const [saving, setSaving] = useState<number | null>(null);

  useEffect(() => {
    if (!s) return;
    getOfficialRates(s.to.slice(0, 10)).then((r) => {
      const next: Record<number, string> = {};
      for (const o of r.data || []) next[o.currency] = String(o.rate);
      setOfficial(next);
    }).catch(() => {});
  }, [s]);

  if (!s) return null;
  const home = s.homeCurrency;
  const money = (n: number) => formatMoney(n, home);
  const to = s.to.slice(0, 10);

  const saveOfficial = async (currency: number) => {
    const rate = Number(official[currency] || 0);
    if (!(rate >= 0)) { toast.error("Enter a rate, or 0 to remove it"); return; }
    setSaving(currency);
    try {
      const r = await setOfficialRate(to, currency, rate);
      if (r.success) { toast.success(r.message); await vm.fetchProfitLoss(); }
      else toast.error(r.message || "Couldn't save the official rate");
    } finally { setSaving(null); }
  };

  const many = (n: number, one: string, more: string) => `${n} ${n === 1 ? one : more}`;
  const Lines = ({ lines, unit }: { lines: ProfitLossLine[]; unit: [string, string] }) => (
    <>
      {lines.map((l) => (
        <tr key={l.name} className="border-t border-slate-100">
          <td className="py-2 pl-3 pr-2 text-slate-700 sm:pl-6">
            {l.name} <span className="text-xs text-slate-500">· {many(l.count, unit[0], unit[1])}</span>
          </td>
          <td className="whitespace-nowrap py-2 text-right tabular-nums text-slate-900">{money(l.amount)}</td>
        </tr>
      ))}
    </>
  );
  const Total = ({ label, value, strong = false, hint }: { label: string; value: number; strong?: boolean; hint?: string }) => (
    <tr className={`border-t-2 border-slate-300 ${strong ? "bg-slate-50" : ""}`}>
      <td className={`py-2.5 ${strong ? "font-semibold text-slate-900" : "font-medium text-slate-800"}`}>
        {label}{hint && <span className="ml-2 text-xs font-normal text-slate-500">{hint}</span>}
      </td>
      <td className={`whitespace-nowrap py-2.5 text-right tabular-nums ${strong ? "font-semibold" : "font-medium"} ${value < 0 ? "text-red-700" : "text-slate-900"}`}>{money(value)}</td>
    </tr>
  );
  const Heading = ({ children }: { children: ReactNode }) => (
    <tr><td colSpan={2} className="pb-1 pt-4 text-xs font-semibold uppercase tracking-wide text-slate-600">{children}</td></tr>
  );

  return (
    <div className="space-y-4">
      {s.check.ok ? (
        <p className="flex items-center gap-2 rounded-lg bg-emerald-50 px-3 py-2 text-sm text-emerald-800">
          <CheckCircle2 className="h-4 w-4 shrink-0" aria-hidden="true" /> {s.check.message}
        </p>
      ) : (
        <div role="alert" className="flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800">
          <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" /> {s.check.message}
        </div>
      )}

      <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-6">
        <div className="mb-2 flex flex-wrap items-baseline justify-between gap-2">
          <h3 className="text-lg font-semibold text-slate-900">Profit and loss</h3>
          <span className="text-sm text-slate-600">{s.from.slice(0, 10)} to {to} · {currencyCode(home)}</span>
        </div>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <tbody>
              <Heading>Revenue</Heading>
              <tr><td className="py-2 font-medium text-slate-800">Realised exchange profit</td><td className="whitespace-nowrap py-2 text-right tabular-nums text-slate-900">{money(s.totalExchangeProfit)}</td></tr>
              <Lines lines={s.exchangeProfit} unit={["trade", "trades"]} />
              {(s.currencySpread ?? []).length > 0 && (
                <>
                  <tr className="border-t border-slate-100">
                    <td className="py-2 pr-2 font-medium text-slate-800">
                      Spread on cross-currency postings
                      <span className="block text-xs font-normal text-slate-500">Client money taken in one currency and booked in another, against the mid rate</span>
                    </td>
                    <td className="whitespace-nowrap py-2 text-right tabular-nums text-slate-900">{money(s.totalCurrencySpread ?? 0)}</td>
                  </tr>
                  <Lines lines={s.currencySpread ?? []} unit={["posting", "postings"]} />
                </>
              )}
              <tr className="border-t border-slate-100"><td className="py-2 font-medium text-slate-800">Other income</td><td className="whitespace-nowrap py-2 text-right tabular-nums text-slate-900">{money(s.totalOtherIncome)}</td></tr>
              <Lines lines={s.otherIncome} unit={["entry", "entries"]} />
              <Total label="Total revenue" value={s.totalRevenue} />

              <Heading>Expenses</Heading>
              {s.expenses.length === 0 && <tr><td className="py-2 pl-3 text-slate-500 sm:pl-6" colSpan={2}>No expenses in this period</td></tr>}
              <Lines lines={s.expenses} unit={["entry", "entries"]} />
              <Total label="Total expenses" value={s.totalExpenses} />

              <Total label="Operating profit" value={s.operatingProfit} strong hint="can be settled out" />

              <Heading>Revaluation of foreign stock</Heading>
              {s.revaluation.available ? (
                <tr><td className="py-2 text-slate-700">Change in unrealised gain this period</td><td className={`whitespace-nowrap py-2 text-right tabular-nums ${(s.revaluation.periodChange || 0) < 0 ? "text-red-700" : "text-slate-900"}`}>{money(s.revaluation.periodChange || 0)}</td></tr>
              ) : (
                <tr><td colSpan={2} className="py-2 text-slate-600">{s.revaluation.reason}</td></tr>
              )}
              {s.profitIncludingRevaluation !== null && (
                <Total label="Profit including revaluation" value={s.profitIncludingRevaluation} strong hint="shown, never settled" />
              )}
            </tbody>
          </table>
        </div>
      </div>

      {s.revaluation.lines.length > 0 && (
        <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-6">
          <h3 className="mb-1 text-base font-semibold text-slate-900">Foreign stock at {to}</h3>
          <p className="mb-3 text-sm text-slate-600">
            Valued at the official rate when one is entered for the day, otherwise the bureau&apos;s own mid (buy + sell) ÷ 2.
          </p>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <thead>
                <tr className="text-left text-xs uppercase tracking-wide text-slate-600">
                  <th className="pb-2">Currency</th>
                  <th className="pb-2 text-right">Held</th>
                  <th className="pb-2 text-right">Average cost</th>
                  <th className="pb-2 text-right">Rate</th>
                  <th className="pb-2 text-right">Market value</th>
                  <th className="pb-2 text-right">Unrealised</th>
                  <th className="pb-2 text-right">This period</th>
                </tr>
              </thead>
              <tbody>
                {s.revaluation.lines.map((l) => (
                  <tr key={l.currency} className="border-t border-slate-100">
                    <td className="py-2 font-medium text-slate-900">{currencyCode(l.currency)}</td>
                    <td className="py-2 text-right tabular-nums">{formatMoney(l.quantity, l.currency)}</td>
                    <td className="py-2 text-right tabular-nums">{l.averageCost.toLocaleString("en-US", { maximumFractionDigits: 4 })}</td>
                    <td className="py-2 text-right tabular-nums">
                      {l.rate.toLocaleString("en-US", { maximumFractionDigits: 4 })}
                      <span className="block text-xs text-slate-500">{l.rateSource}</span>
                    </td>
                    <td className="py-2 text-right tabular-nums">{money(l.marketValue)}</td>
                    <td className={`py-2 text-right tabular-nums ${l.unrealised < 0 ? "text-red-700" : ""}`}>{money(l.unrealised)}</td>
                    <td className="py-2 text-right tabular-nums">{l.change === null ? "—" : money(l.change)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          {isManager && (
            <div className="mt-4 border-t border-slate-200 pt-4">
              <p className="mb-2 text-sm font-medium text-slate-800">Official rate on {to} (central bank mean or mid rate)</p>
              <div className="flex flex-wrap gap-3">
                {s.revaluation.lines.map((l) => (
                  <label key={l.currency} className="flex items-center gap-2 text-sm text-slate-700">
                    <span className="w-10 font-medium">{currencyCode(l.currency)}</span>
                    <input
                      type="number" inputMode="decimal" min="0" step="any"
                      value={official[l.currency] ?? ""}
                      onChange={(e) => setOfficial((o) => ({ ...o, [l.currency]: e.target.value }))}
                      placeholder="not set"
                      aria-label={`Official ${currencyCode(l.currency)} rate on ${to}`}
                      className="w-32 rounded-lg border border-slate-200 px-3 py-2 tabular-nums outline-none focus:border-blue-500"
                    />
                    <button
                      type="button"
                      onClick={() => saveOfficial(l.currency)}
                      disabled={saving === l.currency}
                      className="rounded-lg bg-blue-600 px-3 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-60"
                    >
                      {saving === l.currency ? "Saving…" : "Save"}
                    </button>
                  </label>
                ))}
              </div>
              <p className="mt-2 text-xs text-slate-500">Leave it empty or save 0 to use the bureau&apos;s own mid.</p>
            </div>
          )}
        </div>
      )}

      {(s.revaluation.otherBalances ?? []).length > 0 && (
        <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-6">
          <h3 className="mb-1 text-base font-semibold text-slate-900">Other foreign balances at {to}</h3>
          <p className="mb-3 text-sm text-slate-600">
            Tills, banks and mobile money held in a foreign currency, less what clients are owed in it. Revalued at the same rate as the stock.
          </p>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[420px] text-sm">
              <thead>
                <tr className="text-left text-xs uppercase tracking-wide text-slate-600">
                  <th className="pb-2">Currency</th>
                  <th className="pb-2 text-right">Net held</th>
                  <th className="pb-2 text-right">Rate</th>
                  <th className="pb-2 text-right">This period</th>
                </tr>
              </thead>
              <tbody>
                {(s.revaluation.otherBalances ?? []).map((l) => (
                  <tr key={l.currency} className="border-t border-slate-100">
                    <td className="py-2 font-medium text-slate-900">{currencyCode(l.currency)}</td>
                    <td className={`py-2 text-right tabular-nums ${l.netHeld < 0 ? "text-red-700" : ""}`}>{formatMoney(l.netHeld, l.currency)}</td>
                    <td className="py-2 text-right tabular-nums">
                      {l.rate.toLocaleString("en-US", { maximumFractionDigits: 4 })}
                      <span className="block text-xs text-slate-500">{l.rateSource}</span>
                    </td>
                    <td className="py-2 text-right tabular-nums">{l.change === null ? "—" : money(l.change)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {s.netWorth && (
        <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm sm:p-6">
          <h3 className="mb-1 text-base font-semibold text-slate-900">Net worth check</h3>
          {!s.netWorth.available ? (
            <p className="text-sm text-slate-600">{s.netWorth.reason}</p>
          ) : (
            <>
              <p className="mb-3 text-sm text-slate-600">Everything the bureau holds at the valuation rate, less what clients are owed.</p>
              <table className="w-full text-sm">
                <tbody>
                  {([
                    ["Net worth at the start", s.netWorth.opening],
                    ["Net worth at the end", s.netWorth.closing],
                    ["Change", s.netWorth.change],
                    ["Explained by operating profit", s.netWorth.operatingProfit],
                    ["Explained by revaluation", s.netWorth.revaluation],
                    ["Explained by opening balances", s.netWorth.openingBalances],
                    ...(s.netWorth.corrections ? [["Explained by corrections to earlier records", s.netWorth.corrections]] : []),
                    ["Not explained", s.netWorth.difference],
                  ] as [string, number][]).map(([label, value]) => (
                    <tr key={label} className="border-t border-slate-100">
                      <td className="py-2 pr-2 text-slate-700">{label}</td>
                      <td className={`whitespace-nowrap py-2 text-right tabular-nums ${label === "Not explained" && Math.abs(value) > 1 ? "font-semibold text-red-700" : "text-slate-900"}`}>{money(value)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              <p
                role={s.netWorth.ok ? undefined : "alert"}
                className={`mt-3 flex items-start gap-2 rounded-lg px-3 py-2 text-sm ${s.netWorth.ok ? "bg-emerald-50 text-emerald-800" : "border border-red-200 bg-red-50 text-red-800"}`}
              >
                {s.netWorth.ok ? <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" /> : <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />}
                {s.netWorth.message}
              </p>
            </>
          )}
        </div>
      )}

      {s.notes.length > 0 && (
        <ul className="space-y-1 rounded-lg bg-amber-50 px-4 py-3 text-sm text-amber-900">
          {s.notes.map((n) => <li key={n}>{n}</li>)}
        </ul>
      )}
    </div>
  );
}
