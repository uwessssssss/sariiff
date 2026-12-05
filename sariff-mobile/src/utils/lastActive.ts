// The last time someone used Sarif on this phone, kept on disk so it survives the app
// being closed. Reopening the app after the idle limit must ask for a sign-in, the same
// as returning from the background does (owner, 5 Dec 2026).
import AsyncStorage from "@react-native-async-storage/async-storage";
import { UserRole } from "../types";

export const LAST_ACTIVE_KEY = "sariff_last_active";
export const OFFICE_TIMEOUT_MS = 3 * 60 * 1000;   // office/admin: shared devices
export const CLIENT_TIMEOUT_MS = 15 * 60 * 1000;  // clients: their own phone

export const timeoutFor = (role: number | undefined) =>
  role === UserRole.Client ? CLIENT_TIMEOUT_MS : OFFICE_TIMEOUT_MS;

/** A saved sign-in found at start-up is usable only if the app was used within the limit. */
export function expiredOnReturn(lastActive: number | null | undefined, role: number | undefined, now = Date.now()): boolean {
  if (!lastActive || !Number.isFinite(lastActive) || lastActive <= 0) return true;
  if (lastActive > now + 60_000) return true;
  return now - lastActive >= timeoutFor(role);
}

let lastWritten = 0;
/** Records activity on disk, at most every 5 seconds (or at once with force, e.g. going to the background). */
export function saveLastActive(at = Date.now(), force = false): void {
  if (!force && at - lastWritten < 5000) return;
  lastWritten = at;
  AsyncStorage.setItem(LAST_ACTIVE_KEY, String(at)).catch(() => {});
}

export async function readLastActive(): Promise<number | null> {
  try {
    const v = Number(await AsyncStorage.getItem(LAST_ACTIVE_KEY));
    return Number.isFinite(v) && v > 0 ? v : null;
  } catch {
    return null;
  }
}
