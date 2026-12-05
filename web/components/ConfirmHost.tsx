"use client";

import { useEffect, useRef, useState } from "react";
import { AlertTriangle, HelpCircle, X } from "lucide-react";
import { registerConfirmHost, type ConfirmRequest } from "@/lib/confirm";

type Pending = ConfirmRequest & { resolve: (ok: boolean) => void };

/**
 * Draws the questions asked through confirmAction(): Sarif's own pop-up in the shared
 * style (white header, square box with shadow, colour only on the main button: red to
 * delete or remove, blue otherwise). Escape and the backdrop answer "no".
 */
export function ConfirmHost() {
  const [req, setReq] = useState<Pending | null>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);

  useEffect(() => registerConfirmHost(setReq), []);
  useEffect(() => {
    if (!req) return;
    // Focus "Cancel" first: Enter on an unread question must not delete anything.
    const t = setTimeout(() => cancelRef.current?.focus(), 30);
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") { e.stopPropagation(); req.resolve(false); } };
    window.addEventListener("keydown", onKey, true);
    return () => { clearTimeout(t); window.removeEventListener("keydown", onKey, true); };
  }, [req]);

  if (!req) return null;
  const danger = (req.tone ?? "danger") === "danger";
  return (
    <div className="fixed inset-0 z-[70] flex items-center justify-center bg-slate-900/50 p-4" onMouseDown={(e) => { if (e.target === e.currentTarget) req.resolve(false); }}>
      <div role="alertdialog" aria-modal="true" aria-labelledby="sarif-confirm-title" aria-describedby={req.message ? "sarif-confirm-text" : undefined}
        className="w-full max-w-md bg-white" data-testid="confirm-dialog">
        <div className="flex items-start justify-between gap-3 border-b border-slate-200 px-6 py-4">
          <div className="flex items-start gap-3">
            <span className={`mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-full ${danger ? "bg-red-50 text-red-700" : "bg-blue-50 text-blue-700"}`} aria-hidden="true">
              {danger ? <AlertTriangle className="h-4 w-4" /> : <HelpCircle className="h-4 w-4" />}
            </span>
            <h2 id="sarif-confirm-title" className="pt-1 text-base font-semibold text-slate-900">{req.title}</h2>
          </div>
          <button type="button" onClick={() => req.resolve(false)} aria-label="Close" className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900">
            <X className="h-5 w-5" />
          </button>
        </div>
        {req.message && <p id="sarif-confirm-text" className="px-6 py-4 text-sm leading-relaxed text-slate-700">{req.message}</p>}
        <div className="flex justify-end gap-3 border-t border-slate-200 px-6 py-4">
          <button ref={cancelRef} type="button" onClick={() => req.resolve(false)}
            className="h-10 rounded-lg border border-slate-300 bg-white px-4 text-sm font-medium text-slate-700 hover:bg-slate-50">
            {req.cancelLabel ?? "Cancel"}
          </button>
          <button type="button" onClick={() => req.resolve(true)}
            className={`h-10 rounded-lg px-4 text-sm font-semibold text-white ${danger ? "bg-red-600 hover:bg-red-700" : "bg-blue-600 hover:bg-blue-700"}`}>
            {req.confirmLabel ?? (danger ? "Delete" : "Continue")}
          </button>
        </div>
      </div>
    </div>
  );
}
