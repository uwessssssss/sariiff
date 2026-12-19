import { type ApiResponse, apiRequest } from "./core";
import { currencyCode } from "./enums";

/**
 * Client credit limits (owner, 18 Dec 2026). Every client may owe the bureau up to their limit:
 * KES 100,000 by default (UGX 2,800,000 in Uganda); the manager may set up to KES 1,000,000
 * (UGX 28,000,000). Past it a cashier needs the manager's approval PIN.
 */

/** Why the server refused a posting or reversal for a client's credit limit (data.code "CREDIT_LIMIT"). */
export interface CreditLimitRefusal {
  code: "CREDIT_LIMIT";
  clientId: string;
  clientName: string;
  /** The home currency; every amount below is in it. */
  currency: number;
  wouldOwe: number;
  limit: number;
  over: number;
  /** Currencies owed that have no rate set, so they can't be valued. */
  unvalued: number[];
  managerPinSet: boolean;
  managerPinRejected: boolean;
}

export const isCreditLimitRefusal = (d: unknown): d is CreditLimitRefusal =>
  !!d && typeof d === "object" && (d as { code?: unknown }).code === "CREDIT_LIMIT";

/** Size of 1 KES in the home currency, as the server scales defaults (CurrencyInfo.ScaleFromKes). */
const scale = (home: number) => (currencyCode(home) === "UGX" ? 28 : 1);

/** The bureau's default limit and the most a manager may set, in the home currency. */
export const creditDefault = (home: number) => 100_000 * scale(home);
export const creditMax = (home: number) => 1_000_000 * scale(home);

/** One-tap limits for a regular: the default, then up to the maximum. */
export const creditPresets = (home: number) => [100_000, 250_000, 500_000, 1_000_000].map((k) => k * scale(home));

/** How full the client's credit is, for the meter: 0 to 1, and the tone to draw it in. */
export function creditUse(owed: number, limit: number): { ratio: number; tone: "ok" | "near" | "over" } {
  if (limit <= 0) return { ratio: owed > 0 ? 1 : 0, tone: owed > 0 ? "over" : "ok" };
  const ratio = owed / limit;
  return { ratio: Math.min(1, ratio), tone: ratio > 1 ? "over" : ratio >= 0.8 ? "near" : "ok" };
}

export async function getManagerPinStatus(): Promise<ApiResponse<boolean>> {
  return apiRequest("/api/staff/manager-pin");
}

/** Manager only: set or change the approval PIN (4 digits), with the bureau's login password. */
export async function setManagerPin(pin: string, password: string): Promise<ApiResponse<boolean>> {
  return apiRequest("/api/staff/manager-pin", { method: "PUT", body: JSON.stringify({ pin, password }) });
}
