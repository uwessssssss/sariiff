import { CreateExchangeDto, ExchangeFloatDto, ExchangeRateDto, ExchangeTransactionDto, PagedResult } from "../../types";
import { apiRequest } from "./core";

// ==================== EXCHANGE ====================
/** Active rate for a foreign currency (USD by default). */
export const getCurrentExchangeRate = (currency?: number) =>
  apiRequest<ExchangeRateDto>(`/api/exchange/rate${currency !== undefined ? `?currency=${currency}` : ""}`);
/** Rates are per foreign currency (KES per 1 unit); USD when omitted. */
/** confirmLargeMove: the manager confirms a move of more than 10% from the current rate (S1). */
export const setExchangeRate = (buyRate: number, sellRate: number, foreignCurrency?: number, confirmLargeMove?: boolean) =>
  apiRequest<ExchangeRateDto>("/api/exchange/rate", {
    method: "POST",
    body: JSON.stringify(confirmLargeMove ? { buyRate, sellRate, foreignCurrency, confirmLargeMove } : { buyRate, sellRate, foreignCurrency }),
  });
export const getExchangeFloat = () =>
  apiRequest<ExchangeFloatDto>("/api/exchange/float");
export const createExchange = (dto: CreateExchangeDto) =>
  apiRequest<ExchangeTransactionDto>("/api/exchange/transaction", {
    method: "POST",
    body: JSON.stringify(dto),
  });
export const getExchangeTransactions = (page = 1, pageSize = 20) =>
  apiRequest<PagedResult<ExchangeTransactionDto>>(
    `/api/exchange/transactions?page=${page}&pageSize=${pageSize}`
  );
// ==================== EXCHANGE (full operations) ====================
export const voidExchange = (id: string, reason: string) =>
  apiRequest<any>(`/api/exchange/transaction/${id}/void`, { method: 'POST', body: JSON.stringify({ reason }) });
export const fundExchangeFloat = (dto: any) =>
  apiRequest<any>('/api/exchange/float/fund', { method: 'POST', body: JSON.stringify(dto) });
export const withdrawExchangeFloat = (dto: any) =>
  apiRequest<any>('/api/exchange/float/withdraw', { method: 'POST', body: JSON.stringify(dto) });
export const settleExchangeProfit = (dto: any) =>
  apiRequest<any>('/api/exchange/float/settle-profit', { method: 'POST', body: JSON.stringify(dto) });
export const getUsdPosition = () => apiRequest<any>('/api/exchange/position/usd');
// endpoint not available: export const getExchangeAlerts = () => apiRequest<any>('/api/exchange/alerts');
export const getExchangeRateHistory = () => apiRequest<any>('/api/exchange/rate/history');
export const getExchangeById = (id: string) => apiRequest<any>(`/api/exchange/transaction/${id}`);
export const calculateExchange = (direction: number, amount: number, foreignCurrency?: number) =>
  apiRequest<any>('/api/exchange/calculate', { method: 'POST', body: JSON.stringify({ direction, amount, foreignCurrency }) });
// The API reads "from" and "to" (it was sent startDate/endDate, so it saw no range at all).
export const getExchangeDailySummaries = (from: string, to: string) =>
  apiRequest<any>(`/api/exchange/daily/summaries?from=${from}&to=${to}`);
export const getExchangeTodaySummary = () => apiRequest<any>('/api/exchange/daily/today');
export const getExchangeProfitReport = (from: string, to: string) =>
  apiRequest<any>(`/api/exchange/reports/profit?from=${from}&to=${to}`);
export const getFloatMovements = (page = 1, pageSize = 20) =>
  apiRequest<any>(`/api/exchange/float/movements?page=${page}&pageSize=${pageSize}`);
export const recordOpeningFloat = (dto: any) =>
  apiRequest<any>('/api/exchange/daily/opening', { method: 'POST', body: JSON.stringify(dto) });
/** S4: the manager reopens today after it was closed. */
export const reopenDay = () => apiRequest<any>('/api/exchange/daily/reopen', { method: 'POST' });
export const recordClosingFloat = (dto: any) =>
  apiRequest<any>('/api/exchange/daily/closing', { method: 'POST', body: JSON.stringify(dto) });
export const updateExchangeAlertThresholds = (dto: any) =>
  apiRequest<any>('/api/exchange/alerts/thresholds', { method: 'PUT', body: JSON.stringify(dto) });
// ==================== DAILY FLOAT SUMMARIES ====================
export const getTodayFloatSummary = () =>
  apiRequest<any>('/api/exchange/daily/today');
export const getFloatHistory = (from: string, to: string) =>
  apiRequest<any[]>(`/api/exchange/daily/summaries?from=${from}&to=${to}`);
