/**
 * M26 (audit 16 Dec 2026): a screen's catch showed the raw exception ("undefined is not an object
 * (evaluating 'r.data.items')", "Network request failed") to the bureau. The API calls never throw
 * (they answer { success: false, message }), so anything caught here is the app's own fault or the
 * network: the person sees plain wording, and the detail goes to the log.
 */
export const PLAIN_ERROR = 'Something went wrong. Please try again.';
export function plainError(e: unknown, fallback: string = PLAIN_ERROR): string {
  try { console.warn('[sarif]', e instanceof Error ? `${e.name}: ${e.message}` : e); } catch {}
  return fallback;
}
