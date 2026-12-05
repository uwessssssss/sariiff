// How long a sign-in may sit untouched before it ends: office and super admin 3 minutes
// (shared counter computers), clients 15 minutes (their own device). The same rule as the
// phone app. The last-activity time is kept in localStorage so it also holds after the
// browser was closed: reopening it a day later must ask for a sign-in (owner, 5 Dec 2026).
import { UserRole } from "@/lib/api/enums";

export const LAST_ACTIVE_KEY = "sariff_last_active";
export const OFFICE_IDLE_MS = 3 * 60 * 1000;
export const CLIENT_IDLE_MS = 15 * 60 * 1000;

export const idleLimitFor = (roleNum: number | undefined) =>
  roleNum === UserRole.Client ? CLIENT_IDLE_MS : OFFICE_IDLE_MS;

/**
 * A saved sign-in found on page load: still usable only if someone used Sarif within the
 * role's idle limit. No recorded activity at all (older sessions, cleared storage) counts
 * as expired: asking once too often is cheaper than letting a stranger in.
 */
export function expiredOnReturn(lastActive: number | null | undefined, roleNum: number | undefined, now = Date.now()): boolean {
  if (!lastActive || !Number.isFinite(lastActive) || lastActive <= 0) return true;
  if (lastActive > now + 60_000) return true;   // a clock set into the future can't keep a session alive
  return now - lastActive >= idleLimitFor(roleNum);
}

export function readLastActive(): number | null {
  try {
    const v = Number(localStorage.getItem(LAST_ACTIVE_KEY));
    return Number.isFinite(v) && v > 0 ? v : null;
  } catch {
    return null;
  }
}
