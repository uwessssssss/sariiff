"use client";

import type { LucideIcon } from "lucide-react";

/**
 * One compact row of filter tabs with counts (All / With credit / With debit …).
 * Replaces the big separate buttons that wrapped onto three lines on a phone (owner, 7 Dec 2026:
 * "could you improve the design of the circle part"). The selected tab is a white chip on a grey
 * track; the count's colour says what it counts (green credit, red owing).
 */
export type FilterTab<T extends string> = {
  id: T;
  label: string;
  /** Shorter label for a phone, so three tabs fit one row without "With cr…". */
  short?: string;
  count: number;
  icon?: LucideIcon;
  tone?: "neutral" | "good" | "bad";
};

const countTone = {
  neutral: "bg-slate-200 text-slate-700",
  good: "bg-emerald-100 text-emerald-800",
  bad: "bg-red-100 text-red-700",
};

export function FilterTabs<T extends string>({
  tabs,
  active,
  onChange,
  label,
}: {
  tabs: FilterTab<T>[];
  active: T;
  onChange: (id: T) => void;
  label: string;
}) {
  return (
    <div role="tablist" aria-label={label} className="flex w-full rounded-lg bg-slate-100 p-1 sm:inline-flex sm:w-auto">
      {tabs.map(({ id, label: name, short, count, icon: Icon, tone = "neutral" }) => {
        const on = id === active;
        return (
          <button
            key={id}
            type="button"
            role="tab"
            aria-selected={on}
            onClick={() => onChange(id)}
            className={`flex min-w-0 flex-auto items-center justify-center gap-1.5 rounded-md px-3 py-2 text-sm font-semibold transition-colors sm:flex-none sm:px-4 ${
              on ? "bg-white text-slate-900 shadow-sm" : "text-slate-600 hover:text-slate-900"
            }`}
          >
            {Icon && <Icon className="hidden h-4 w-4 shrink-0 sm:block" aria-hidden="true" />}
            <span className="truncate sm:hidden">{short ?? name}</span>
            <span className="hidden truncate sm:inline">{name}</span>
            <span className={`shrink-0 rounded-full px-1.5 text-xs font-semibold tabular-nums ${countTone[tone]}`}>{count}</span>
          </button>
        );
      })}
    </div>
  );
}
