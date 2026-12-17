"use client";

import { useState } from "react";
import { PinModal, checkPinStatus } from "@/components/ui/PinModal";

/**
 * Ask for the transaction PIN when the bureau has one switched on, then run the action.
 * `modal` must be rendered by the caller (it is the PIN pop-up).
 */
export function usePinGate() {
  const [pending, setPending] = useState<null | (() => void)>(null);
  const gate = async (action: () => void) => {
    const pin = await checkPinStatus();
    if (pin.isEnabled && pin.hasPin) setPending(() => action);
    else action();
  };
  const modal = (
    <PinModal isOpen={!!pending} onClose={() => setPending(null)} onVerified={() => { const a = pending; setPending(null); a?.(); }} title="Enter Transaction PIN" />
  );
  return { gate, modal };
}

/** True for a cashier's login; the bureau's own login is the manager. */
export function isCashierRole(user: { staffRole?: string | null } | null | undefined) {
  return user?.staffRole === "Cashier";
}
