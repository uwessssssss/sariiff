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
/** The signed-in manager or cashier changes their own password; every session of that login ends. */
export const changeOwnPassword = (currentPassword: string, newPassword: string, confirmPassword: string) =>
  apiRequest<boolean>("/api/staff/me/change-password", { method: "POST", body: JSON.stringify({ currentPassword, newPassword, confirmPassword }) });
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

// ==================== THE MANAGER'S ALERTS (push + this list; no SMS) ====================
export interface OfficeAlertDto { id: string; at: string; kind: string; title: string; body: string; isRead: boolean; }
export interface OfficeAlertPageDto { items: OfficeAlertDto[]; totalCount: number; unread: number; page: number; pageSize: number; }
export const getStaffAlerts = (page = 1, pageSize = 30) => apiRequest<OfficeAlertPageDto>(`/api/staff/alerts?page=${page}&pageSize=${pageSize}`);
export const getStaffAlertsUnread = () => apiRequest<number>("/api/staff/alerts/unread-count");
export const markStaffAlertRead = (id: string) => apiRequest<number>(`/api/staff/alerts/${id}/read`, { method: "POST" });
export const markAllStaffAlertsRead = () => apiRequest<number>("/api/staff/alerts/read-all", { method: "POST" });
