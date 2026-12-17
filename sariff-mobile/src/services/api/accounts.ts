import { BankAccountDto, CashAccountDto, MpesaAgentDto } from "../../types";
import { apiRequest } from "./core";

// ==================== BANK ACCOUNTS ====================
export const getBankAccounts = () => apiRequest<BankAccountDto[]>("/api/bank");
/** "?startDate=…&endDate=…&take=…" for a statement period (all of it without dates) and its newest lines. */
const period = (from?: string, to?: string, take?: number) => {
  const p: string[] = [];
  if (from) p.push(`startDate=${from}`, `endDate=${to ?? from}`);
  if (take) p.push(`take=${take}`);
  return p.length ? `?${p.join('&')}` : '';
};
export const getBankStatement = (id: string, from?: string, to?: string, take?: number) =>
  apiRequest<any>(`/api/bank/${id}/statement${period(from, to, take)}`);
// ==================== MPESA ====================
export const getMpesaAgents = () => apiRequest<MpesaAgentDto[]>("/api/mpesa");
export const getMpesaStatement = (id: string, from?: string, to?: string, take?: number) =>
  apiRequest<any>(`/api/mpesa/${id}/statement${period(from, to, take)}`);
// ==================== CASH ====================
export const getCashAccounts = () => apiRequest<CashAccountDto[]>("/api/cash");
export const getCashStatement = (currency: number, from?: string, to?: string, take?: number) =>
  apiRequest<any>(`/api/cash/statement/${currency}${period(from, to, take)}`);
// ==================== BANK ACCOUNTS (CRUD) ====================
export const createBankAccount = (dto: any) =>
  apiRequest<BankAccountDto>('/api/bank', { method: 'POST', body: JSON.stringify(dto) });
export const updateBankAccount = (id: string, dto: any) =>
  apiRequest<BankAccountDto>(`/api/bank/${id}`, { method: 'PUT', body: JSON.stringify(dto) });
export const deleteBankAccount = (id: string) =>
  apiRequest<boolean>(`/api/bank/${id}`, { method: 'DELETE' });
export const getBankAccountById = (id: string) =>
  apiRequest<BankAccountDto>(`/api/bank/${id}`);
export const getBankAccountStatement = (id: string, from?: string, to?: string) => {
  let url = `/api/bank/${id}/statement`;
  const p: string[] = [];
  if (from) p.push(`startDate=${from}`);
  if (to) p.push(`endDate=${to}`);
  if (p.length) url += `?${p.join('&')}`;
  return apiRequest<any>(url);
};
export const getBankStats = () => apiRequest<any>('/api/bank/stats');
// ==================== MPESA (CRUD) ====================
export const createMpesaAgent = (dto: any) =>
  apiRequest<MpesaAgentDto>('/api/mpesa', { method: 'POST', body: JSON.stringify(dto) });
export const updateMpesaAgent = (id: string, dto: any) =>
  apiRequest<MpesaAgentDto>(`/api/mpesa/${id}`, { method: 'PUT', body: JSON.stringify(dto) });
export const deleteMpesaAgent = (id: string) =>
  apiRequest<boolean>(`/api/mpesa/${id}`, { method: 'DELETE' });
export const getMpesaAgentById = (id: string) =>
  apiRequest<MpesaAgentDto>(`/api/mpesa/${id}`);
export const getMpesaAgentStatement = (id: string, from?: string, to?: string) => {
  let url = `/api/mpesa/${id}/statement`;
  const p: string[] = [];
  if (from) p.push(`startDate=${from}`);
  if (to) p.push(`endDate=${to}`);
  if (p.length) url += `?${p.join('&')}`;
  return apiRequest<any>(url);
};
export const getMpesaStats = () => apiRequest<any>('/api/mpesa/stats');
// ==================== CASH (CRUD) ====================
export const createCashAccount = (dto: any) =>
  apiRequest<CashAccountDto>('/api/cash', { method: 'POST', body: JSON.stringify(dto) });
export const updateCashAccount = (id: string, dto: any) =>
  apiRequest<CashAccountDto>(`/api/cash/${id}`, { method: 'PUT', body: JSON.stringify(dto) });
export const deleteCashAccount = (id: string) =>
  apiRequest<boolean>(`/api/cash/${id}`, { method: 'DELETE' });
export const getCashAccountById = (id: string) =>
  apiRequest<CashAccountDto>(`/api/cash/${id}`);
export const getCashAccountStatement = (currency: number, from?: string, to?: string) => {
  let url = `/api/cash/statement/${currency}`;
  const p: string[] = [];
  if (from) p.push(`startDate=${from}`);
  if (to) p.push(`endDate=${to}`);
  if (p.length) url += `?${p.join('&')}`;
  return apiRequest<any>(url);
};
export const getCashStats = () => apiRequest<any>('/api/cash/stats');

// The bureau's own income accounts and income received into them (Dr till/bank/wallet, Cr the income account).
export const getIncomeAccounts = () => apiRequest<{ id: string; name: string; isActive: boolean }[]>('/api/income/accounts');
export const recordIncome = (dto: { incomeAccountId: string; destAccountType: number; destAccountId: string; currency: number; amount: number; description?: string; reference?: string }) =>
  apiRequest<any>('/api/income', { method: 'POST', body: JSON.stringify(dto) });
export const createIncomeAccount = (dto: { name: string; description?: string }) =>
  apiRequest<any>('/api/income/accounts', { method: 'POST', body: JSON.stringify(dto) });
export const updateIncomeAccount = (id: string, dto: { name?: string; description?: string; isActive?: boolean }) =>
  apiRequest<any>(`/api/income/accounts/${id}`, { method: 'PUT', body: JSON.stringify(dto) });
export const getIncomeStatement = (id: string, startDate?: string, endDate?: string) => {
  const q = [startDate ? `startDate=${startDate}` : '', endDate ? `endDate=${endDate}` : ''].filter(Boolean).join('&');
  return apiRequest<any>(`/api/income/accounts/${id}/statement${q ? `?${q}` : ''}`);
};
