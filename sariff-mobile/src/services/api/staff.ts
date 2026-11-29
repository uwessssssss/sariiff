import { apiRequest } from "./core";

// ==================== CASHIERS (each with their own login) ====================
export interface StaffMemberDto { id: string; fullName: string; phoneNumber: string; isActive: boolean; lastLoginAt?: string | null; createdAt: string; }
export interface StaffOverviewDto { seats: number; active: number; peakThisMonth: number; cashiers: StaffMemberDto[]; }
export interface StaffAuditEntryDto { at: string; userId?: string | null; who: string; whoRole: string; action: string; entityType: string; entityId?: string | null; details?: string | null; ipAddress?: string | null; }
export interface StaffAuditPageDto { items: StaffAuditEntryDto[]; totalCount: number; page: number; pageSize: number; people: { id: string; name: string; role: string }[]; }

export const getStaffMe = () => apiRequest<{ role: "Manager" | "Cashier"; name: string; bureau: string; rateLocked: boolean }>("/api/staff/me");
export const getStaff = () => apiRequest<StaffOverviewDto>("/api/staff");
export const createStaff = (dto: { fullName: string; phoneNumber: string; password: string }) =>
  apiRequest<StaffMemberDto>("/api/staff", { method: "POST", body: JSON.stringify(dto) });
export const updateStaff = (id: string, dto: { fullName?: string; phoneNumber?: string; isActive?: boolean; newPassword?: string }) =>
  apiRequest<StaffMemberDto>(`/api/staff/${id}`, { method: "PUT", body: JSON.stringify(dto) });
export const deleteStaff = (id: string) => apiRequest<boolean>(`/api/staff/${id}`, { method: "DELETE" });
export const setRateLock = (locked: boolean) =>
  apiRequest<boolean>("/api/staff/rate-lock", { method: "PUT", body: JSON.stringify({ locked }) });
export const getStaffAudit = (q: { userId?: string; page?: number; pageSize?: number } = {}) => {
  const p = new URLSearchParams();
  if (q.userId) p.set("userId", q.userId);
  p.set("page", String(q.page ?? 1));
  p.set("pageSize", String(q.pageSize ?? 50));
  return apiRequest<StaffAuditPageDto>(`/api/staff/audit?${p.toString()}`);
};
