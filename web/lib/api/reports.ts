import { type ApiResponse, apiRequest } from "./core";

// ==============================================
// Report API Functions
// ==============================================

export async function getDailyReport(date: string): Promise<ApiResponse<any>> {
  return apiRequest(`/api/report/daily?date=${date}`);
}
export async function getMonthlyReport(
  year: number,
  month: number,
): Promise<ApiResponse<any>> {
  // Backend has no monthly endpoint. Use transaction report with month date range.
  const startDate = `${year}-${String(month).padStart(2, "0")}-01`;
  const lastDay = new Date(year, month, 0).getDate();
  const endDate = `${year}-${String(month).padStart(2, "0")}-${lastDay}`;
  return apiRequest(
    `/api/report/transactions?startDate=${startDate}&endDate=${endDate}`,
  );
}
export async function getClientStatementReport(
  clientId: string,
  startDate: string,
  endDate: string,
): Promise<ApiResponse<any>> {
  // Backend has no /api/report/client-statement. Use the client statement endpoint.
  return apiRequest(
    `/api/client/${clientId}/statement?startDate=${startDate}&endDate=${endDate}`,
  );
}

// ---------------- Profit and loss (server, 16 Dec 2026) ----------------

export interface ProfitLossLine { name: string; amount: number; count: number }
export interface RevaluationLine {
  currency: number;
  quantity: number;
  averageCost: number;
  rate: number;
  rateSource: string;
  marketValue: number;
  unrealised: number;
  openingUnrealised: number | null;
  change: number | null;
}
export interface ProfitLossStatement {
  from: string;
  to: string;
  homeCurrency: number;
  exchangeProfit: ProfitLossLine[];
  totalExchangeProfit: number;
  currencySpread: ProfitLossLine[];
  totalCurrencySpread: number;
  otherIncome: ProfitLossLine[];
  totalOtherIncome: number;
  totalRevenue: number;
  expenses: ProfitLossLine[];
  totalExpenses: number;
  operatingProfit: number;
  revaluation: {
    available: boolean; reason: string | null; closingUnrealised: number; periodChange: number | null; lines: RevaluationLine[];
    otherBalances?: { currency: number; netHeld: number; rate: number; rateSource: string; change: number | null }[];
  };
  profitIncludingRevaluation: number | null;
  check: { ok: boolean; storedUnsettled: number; expectedUnsettled: number; difference: number; message: string };
  notes: string[];
  trend: { date: string; profit: number }[];
  trendByMonth: boolean;
  netWorth?: {
    available: boolean; reason: string | null; opening: number; closing: number; change: number;
    operatingProfit: number; revaluation: number; openingBalances: number; corrections?: number; difference: number; ok: boolean; message: string;
  };
}
export interface OfficialRate { date: string; currency: number; rate: number }

/** Profit and loss for bureau-local dates (YYYY-MM-DD), both included. */
export async function getProfitLoss(from: string, to: string): Promise<ApiResponse<ProfitLossStatement>> {
  return apiRequest<ProfitLossStatement>(`/api/report/profit-loss?from=${from}&to=${to}`);
}
/** One account (or the bureau's clients together) on the trial balance, in one currency. */
export interface TrialBalanceLine {
  group: string;
  name: string;
  debit: number;
  credit: number;
  /** Opening + postings, in the account's own sense (null where no balance is kept). */
  byPostings: number | null;
  held: number | null;
  /** held − byPostings: must be 0. */
  mismatch: number | null;
  /** Client lines: how many clients. */
  count?: number | null;
}
export interface TrialBalanceCurrency {
  currency: number;
  code: string;
  lines: TrialBalanceLine[];
  totalDebit: number;
  totalCredit: number;
  /** Debits − credits: must be 0. */
  difference: number;
  ok: boolean;
}
/** One check; ok is null when it didn't run (a past day). */
export interface TrialBalanceCheck { name: string; ok: boolean | null; detail: string }
export interface TrialBalanceHomeLine { name: string; debit: number; credit: number; note: string | null }
/** The home-currency total at the valuation rate; "not explained" must be 0. */
export interface TrialBalanceHome {
  available: boolean;
  reason: string | null;
  from: string;
  lines: TrialBalanceHomeLine[];
  totalDebit: number;
  totalCredit: number;
  notExplained: number;
  ok: boolean;
}
export interface TrialBalance {
  generatedAt: string;
  homeCurrency: number;
  ok: boolean;
  currencies: TrialBalanceCurrency[];
  problems: string[];
  /** The bureau-local day the balances are at the end of. */
  asOf: string;
  isToday: boolean;
  checks: TrialBalanceCheck[];
  home: TrialBalanceHome;
}
/** Manager only: closing balances per currency at the end of a day (YYYY-MM-DD; today when omitted), the home-currency total and the checks. */
export async function getTrialBalance(asOf?: string): Promise<ApiResponse<TrialBalance>> {
  return apiRequest<TrialBalance>(`/api/report/trial-balance${asOf ? `?asOf=${asOf}` : ""}`);
}
export async function getOfficialRates(date: string): Promise<ApiResponse<OfficialRate[]>> {
  return apiRequest<OfficialRate[]>(`/api/report/official-rates?date=${date}`);
}
/** Manager only. Rate 0 removes the day's official rate. */
export async function setOfficialRate(date: string, currency: number, rate: number): Promise<ApiResponse<OfficialRate>> {
  return apiRequest<OfficialRate>("/api/report/official-rates", {
    method: "PUT",
    body: JSON.stringify({ date, currency, rate }),
  });
}
