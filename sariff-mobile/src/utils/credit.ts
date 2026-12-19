import { Currency } from '../types';

/**
 * Client credit limits (owner, 18 Dec 2026), as on the web (web/lib/api/credit.ts): KES 100,000 by
 * default (UGX 2,800,000 in Uganda), the manager may set up to KES 1,000,000 (UGX 28,000,000).
 */
export interface CreditLimitRefusal {
  code: 'CREDIT_LIMIT';
  clientId: string;
  clientName: string;
  currency: number;
  wouldOwe: number;
  limit: number;
  over: number;
  unvalued: number[];
  managerPinSet: boolean;
  managerPinRejected: boolean;
}

export const isCreditLimitRefusal = (d: unknown): d is CreditLimitRefusal =>
  !!d && typeof d === 'object' && (d as { code?: unknown }).code === 'CREDIT_LIMIT';

const scale = (home: number) => (home === Currency.UGX ? 28 : 1);
export const creditDefault = (home: number) => 100_000 * scale(home);
export const creditMax = (home: number) => 1_000_000 * scale(home);
export const creditPresets = (home: number) => [100_000, 250_000, 500_000, 1_000_000].map((k) => k * scale(home));

export function creditUse(owed: number, limit: number): { ratio: number; tone: 'ok' | 'near' | 'over' } {
  if (limit <= 0) return { ratio: owed > 0 ? 1 : 0, tone: owed > 0 ? 'over' : 'ok' };
  const ratio = owed / limit;
  return { ratio: Math.min(1, ratio), tone: ratio > 1 ? 'over' : ratio >= 0.8 ? 'near' : 'ok' };
}

/** "100k", "2.8M": the short label on a one-tap limit. */
export const shortAmount = (n: number) => (n >= 1_000_000 ? `${(n / 1_000_000).toLocaleString('en-US')}M` : `${(n / 1_000).toLocaleString('en-US')}k`);
