"use client";

import { AccountType, Currency, currencyCode, currencyDecimals } from "@/lib/api";

export interface TransactionFormProps {
  onClose: () => void;
  onSuccess?: () => void;
}
// Combined account interface for unified selection
export interface AccountOption {
  id: string;
  name: string;
  type: AccountType;
  currency: Currency;
  balance: number;
  isActive: boolean;
  accountNumber?: string;
  agentNumber?: string;
  clientId?: string;
  currencyType?: string;
}
// ============================================================
// CURRENCY CONVERSION (any pair)
// When one side is the bureau's home currency (KES in Kenya, UGX in Uganda) the
// rate is "home per 1 unit of the other currency" (how bureaus quote). For two
// foreign currencies (e.g. USD → EUR) the rate is "units of the receiving
// currency per 1 unit of the giving currency".
// ============================================================
export function convertAmount(amount: number, from: number, to: number, rate: number, base: number): number {
  if (from === to) return amount;
  // home → foreign divides; foreign → home and foreign → foreign multiply
  const exact = from === base ? amount / rate : amount * rate;
  // Rounded to the decimals the money is kept in (UGX none, others 2). It was sent as worked out,
  // USD 33.33 = UGX 119,424.72299999998, and the server refused it (stress test 23 Dec 2026, S2).
  const places = 10 ** currencyDecimals(to);
  return Math.round(exact * places * (1 + Number.EPSILON)) / places;
}
export function rateLabel(base: number, from?: number, to?: number): string {
  if (from === undefined || to === undefined) return "rate";
  if (from === base) return `1 ${currencyCode(to)} = ? ${currencyCode(base)}`;
  if (to === base) return `1 ${currencyCode(from)} = ? ${currencyCode(base)}`;
  return `1 ${currencyCode(from)} = ? ${currencyCode(to)}`;
}
// ============================================================
// TRADITIONAL ACCOUNTING RULES
// ============================================================
// ASSET accounts (Cash, Bank, M-Pesa):
//   - DEBIT = Balance INCREASES (money comes IN)
//   - CREDIT = Balance DECREASES (money goes OUT)
//
// LIABILITY accounts (Client - we hold their money):
//   - DEBIT = Balance DECREASES (client withdraws)
//   - CREDIT = Balance INCREASES (client deposits)
// ============================================================

export const isAssetAccount = (accountType: AccountType): boolean => {
  return (
    accountType === AccountType.Cash ||
    accountType === AccountType.Bank ||
    accountType === AccountType.Mpesa
  );
};
