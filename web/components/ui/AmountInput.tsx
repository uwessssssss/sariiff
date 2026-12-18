"use client";

import * as React from "react";
import { currencyCode } from "@/lib/api";

/**
 * One amount box for the web (M24, audit 16 Dec 2026). A number box took "e" (1e5), changed the
 * amount when the mouse wheel moved over it, and offered ".00" for Ugandan shillings.
 * This box takes digits and one point only, and as many decimals as the currency has: none for UGX,
 * 2 for the others. The value stays a plain string such as "1500.5" that callers parse as before.
 */
export function amountDecimals(currency?: number | string | null): number {
  if (currency === undefined || currency === null || currency === "") return 2;
  return currencyCode(currency as number | string) === "UGX" ? 0 : 2;
}

/** Keep digits and one point, with at most `dp` decimals ("1,500.567" → "1500.56"; "1e5" → "15"). */
export function cleanAmount(raw: string, dp: number): string {
  let s = String(raw ?? "").replace(/[^\d.]/g, "");
  const dot = s.indexOf(".");
  if (dot >= 0) {
    const whole = s.slice(0, dot);
    const frac = s.slice(dot + 1).replace(/\./g, "");
    s = dp === 0 ? whole : `${whole}.${frac.slice(0, dp)}`;
  }
  return s;
}

type Props = Omit<React.InputHTMLAttributes<HTMLInputElement>, "type" | "value" | "onChange"> & {
  value: string | number;
  onValueChange: (value: string) => void;
  currency?: number | string | null;
};

export const AmountInput = React.forwardRef<HTMLInputElement, Props>(function AmountInput(
  { value, onValueChange, currency, placeholder, ...rest },
  ref,
) {
  const dp = amountDecimals(currency);
  return (
    <input
      ref={ref}
      type="text"
      inputMode={dp === 0 ? "numeric" : "decimal"}
      autoComplete="off"
      value={value ?? ""}
      onChange={(e) => onValueChange(cleanAmount(e.target.value, dp))}
      placeholder={placeholder ?? (dp === 0 ? "0" : "0.00")}
      {...rest}
    />
  );
});
