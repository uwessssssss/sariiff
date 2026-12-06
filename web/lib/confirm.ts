// One Sarif confirmation pop-up for the whole web app, instead of the browser's own grey
// confirm() box (owner, 6 Dec 2026). Call it from anywhere, including hooks:
//
//   if (!(await confirmAction({ title: "Remove the alert?", message: "...", confirmLabel: "Remove", tone: "danger" }))) return;
//
// <ConfirmHost /> (mounted once in app/layout.tsx) draws it. Where no host is mounted
// (a test harness, a page outside the layout) it falls back to window.confirm, so the
// question is never skipped and the answer is never assumed.

export type ConfirmTone = "danger" | "primary";
export interface ConfirmRequest {
  title: string;
  message?: string;
  confirmLabel?: string;
  cancelLabel?: string;
  tone?: ConfirmTone;
}
type Pending = ConfirmRequest & { resolve: (ok: boolean) => void };
type Listener = (req: Pending | null) => void;

let listener: Listener | null = null;
let current: Pending | null = null;

/** The host registers itself; returns the unregister function. */
export function registerConfirmHost(l: Listener): () => void {
  listener = l;
  return () => {
    if (listener === l) listener = null;
  };
}

export function confirmAction(req: ConfirmRequest): Promise<boolean> {
  if (!listener) {
    const text = req.message ? `${req.title}\n\n${req.message}` : req.title;
    try {
      return Promise.resolve(typeof window !== "undefined" && typeof window.confirm === "function" ? !!window.confirm(text) : false);
    } catch {
      return Promise.resolve(false);
    }
  }
  // A second question while one is open: the first is answered "no" (never silently "yes").
  if (current) current.resolve(false);
  return new Promise<boolean>((resolve) => {
    current = { ...req, resolve: (ok) => { current = null; listener?.(null); resolve(ok); } };
    listener!(current);
  });
}
