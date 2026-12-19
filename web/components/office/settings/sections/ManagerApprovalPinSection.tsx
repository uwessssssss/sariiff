"use client";

import { useEffect, useState } from "react";
import { KeyRound, Loader2, ShieldCheck } from "lucide-react";
import { toast } from "sonner";
import { getManagerPinStatus, setManagerPin } from "@/lib/api";

/**
 * The manager's approval PIN (owner, 18 Dec 2026): typed on a cashier's screen to let one posting
 * take a client past their credit limit. Apart from the transaction PIN cashiers use every day.
 * Setting it takes the bureau's login password, so a cashier at an open screen can't set one.
 */
export function ManagerApprovalPinSection() {
  const [isSet, setIsSet] = useState<boolean | null>(null);
  const [open, setOpen] = useState(false);
  const [pin, setPin] = useState("");
  const [again, setAgain] = useState("");
  const [password, setPassword] = useState("");
  const [saving, setSaving] = useState(false);

  useEffect(() => { getManagerPinStatus().then((r) => setIsSet(r.success ? r.data === true : null)); }, []);

  const shapeOk = /^\d{4}$/.test(pin);
  const matches = pin === again;
  const canSave = shapeOk && matches && password.length > 0 && !saving;

  const save = async () => {
    if (!canSave) return;
    setSaving(true);
    try {
      const r = await setManagerPin(pin, password);
      if (!r.success) { toast.error(r.message || "Couldn't save the approval PIN"); return; }
      toast.success("Approval PIN saved");
      setIsSet(true); setOpen(false); setPin(""); setAgain(""); setPassword("");
    } finally { setSaving(false); }
  };

  const input = "w-full rounded-lg border border-slate-200 bg-white px-4 py-2.5 text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-4 focus:ring-blue-500/10";
  return (
    <div className="bg-white border border-slate-200 p-6 shadow-sm rounded-xl">
      <div className="flex items-center gap-3">
        <div className="w-10 h-10 rounded-lg bg-[#E9EEF6] flex items-center justify-center"><KeyRound className="w-5 h-5 text-[#0F172A]" /></div>
        <div className="flex-1">
          <h3 className="text-lg font-semibold text-slate-900">Manager approval PIN</h3>
          <p className="text-sm text-slate-600">You type it on a cashier&apos;s screen to let a client go past their credit limit, once.</p>
        </div>
        {isSet !== null && (
          <span className={`rounded-full px-2.5 py-1 text-xs font-semibold ring-1 ${isSet ? "bg-emerald-50 text-emerald-700 ring-emerald-200" : "bg-amber-50 text-amber-800 ring-amber-200"}`}>
            {isSet ? "Set" : "Not set"}
          </span>
        )}
      </div>

      {!open ? (
        <button type="button" onClick={() => setOpen(true)}
          className="mt-5 inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-4 py-2 text-sm font-semibold text-white hover:bg-blue-700">
          <ShieldCheck className="h-4 w-4" />{isSet ? "Change PIN" : "Set a PIN"}
        </button>
      ) : (
        <div className="mt-5 grid grid-cols-1 gap-4 md:grid-cols-3">
          <div>
            <label htmlFor="mgr-pin" className="mb-1.5 block text-sm font-semibold text-slate-700">New PIN (4 digits)</label>
            <input id="mgr-pin" type="password" inputMode="numeric" maxLength={4} value={pin} onChange={(e) => setPin(e.target.value.replace(/\D/g, ""))} className={input} />
          </div>
          <div>
            <label htmlFor="mgr-pin-again" className="mb-1.5 block text-sm font-semibold text-slate-700">Type it again</label>
            <input id="mgr-pin-again" type="password" inputMode="numeric" maxLength={4} value={again} onChange={(e) => setAgain(e.target.value.replace(/\D/g, ""))}
              aria-invalid={again.length === 4 && !matches} className={`${input} ${again.length === 4 && !matches ? "border-red-400" : ""}`} />
            {again.length === 4 && !matches && <p className="mt-1 text-xs text-red-600">The two PINs differ</p>}
          </div>
          <div>
            <label htmlFor="mgr-pin-password" className="mb-1.5 block text-sm font-semibold text-slate-700">Bureau login password</label>
            <input id="mgr-pin-password" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} className={input} />
          </div>
          <div className="md:col-span-3 flex items-center gap-2">
            <button type="button" onClick={save} disabled={!canSave}
              className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-4 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-50">
              {saving && <Loader2 className="h-4 w-4 animate-spin" />}Save PIN
            </button>
            <button type="button" onClick={() => { setOpen(false); setPin(""); setAgain(""); setPassword(""); }}
              className="rounded-lg px-4 py-2 text-sm font-semibold text-slate-600 hover:bg-slate-100">Cancel</button>
            <p className="ml-auto text-xs text-slate-500">Keep it to yourself, and make it differ from the transaction PIN.</p>
          </div>
        </div>
      )}
    </div>
  );
}
