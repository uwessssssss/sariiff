// A statement's lines as the pop-up shows them (moved out of StatementModal.tsx, which must stay
// under 800 lines). isAsset: tills, banks and wallets, where a debit is money in.
import { currencyCode, currencyDecimals } from "@/lib/api";

export interface Line {
  id: string;
  code: string;
  date: string;
  reference: string;
  description: string;
  counterparty: string;
  moneyIn: number;
  moneyOut: number;
  balance: number;
  rateNote: string;
  reversed: boolean;
  reversal: boolean;
  hasRelated: boolean;
  raw: any;
}

export function statementLines(d: any, isAsset: boolean): Line[] {
  return (Array.isArray(d?.transactions) ? d.transactions : []).map((t: any, i: number) => {
    const dr = t.debit ?? 0;
    const cr = t.credit ?? 0;
    const rel = t.relatedAccount;
    const rateNote =
      t.exchangeRate && t.counterAmount && t.counterCurrency != null && t.counterCurrency !== t.currency
        ? `${currencyCode(t.counterCurrency)} ${Number(t.counterAmount).toLocaleString("en-US", {
            maximumFractionDigits: currencyDecimals(t.counterCurrency),
          })} @ ${t.exchangeRate}`
        : "";
    return {
      id: t.transactionId || t.id || String(i),
      code: t.transactionCode || t.code || "",
      date: t.date || t.transactionDate || t.createdAt || "",
      reference: t.reference || t.transactionCode || "",
      description: t.description || "—",
      counterparty: rel?.accountName ? `${rel.accountName}${rel.clientCode ? ` (${rel.clientCode})` : ""}` : "",
      moneyIn: isAsset ? dr : cr,
      moneyOut: isAsset ? cr : dr,
      balance: t.balanceAfter ?? 0,
      rateNote,
      reversed: !!t.isReversed,
      reversal: !!t.isReversal,
      hasRelated: !!rel,
      raw: t,
    } as Line;
  });
}
