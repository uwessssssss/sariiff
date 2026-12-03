import { type ApiResponse, apiRequest } from "./core";

// ==============================================
// Cashiers: each with their own login under the bureau (bureau code + their phone + their
// password + their own SMS code). The bureau's own login is the manager. The manager adds
// and switches off cashiers, locks the rate, and reads the audit of who did what.
// ==============================================

export interface StaffMemberDto { id: string; fullName: string; phoneNumber: string; isActive: boolean; lastLoginAt?: string | null; createdAt: string }
export interface StaffOverviewDto { seats: number; active: number; peakThisMonth: number; cashiers: StaffMemberDto[] }
export interface StaffMeDto { role: "Manager" | "Cashier"; name: string; bureau: string; rateLocked: boolean }
export interface StaffAuditEntryDto { at: string; userId?: string | null; who: string; whoRole: string; action: string; entityType: string; entityId?: string | null; details?: string | null; ipAddress?: string | null }
export interface StaffPersonDto { id: string; name: string; role: string }
export interface StaffAuditPageDto { items: StaffAuditEntryDto[]; totalCount: number; page: number; pageSize: number; people: StaffPersonDto[] }
export interface CashierSeatUsageDto { companyId: string; companyName: string; companyCode: string; seats: number; active: number; total: number; peakThisMonth: number; peakLastMonth: number }

export async function getStaffMe(): Promise<ApiResponse<StaffMeDto>> {
  return apiRequest("/api/staff/me");
}
export async function getStaff(): Promise<ApiResponse<StaffOverviewDto>> {
  return apiRequest("/api/staff");
}
export async function createStaff(dto: { fullName: string; phoneNumber: string; password: string }): Promise<ApiResponse<StaffMemberDto>> {
  return apiRequest("/api/staff", { method: "POST", body: JSON.stringify(dto) });
}
export async function updateStaff(id: string, dto: { fullName?: string; phoneNumber?: string; isActive?: boolean; newPassword?: string }): Promise<ApiResponse<StaffMemberDto>> {
  return apiRequest(`/api/staff/${id}`, { method: "PUT", body: JSON.stringify(dto) });
}
export async function deleteStaff(id: string): Promise<ApiResponse<boolean>> {
  return apiRequest(`/api/staff/${id}`, { method: "DELETE" });
}
export async function setRateLock(locked: boolean): Promise<ApiResponse<boolean>> {
  return apiRequest("/api/staff/rate-lock", { method: "PUT", body: JSON.stringify({ locked }) });
}
export async function getStaffAudit(f: { userId?: string; startDate?: string; endDate?: string; entityType?: string; page?: number; pageSize?: number }): Promise<ApiResponse<StaffAuditPageDto>> {
  const p = new URLSearchParams();
  if (f.userId) p.append("userId", f.userId);
  if (f.startDate) p.append("startDate", f.startDate);
  if (f.endDate) p.append("endDate", f.endDate);
  if (f.entityType) p.append("entityType", f.entityType);
  p.append("page", String(f.page ?? 1));
  p.append("pageSize", String(f.pageSize ?? 50));
  return apiRequest(`/api/staff/audit?${p.toString()}`);
}

// Super admin: cashier seats per bureau (what to bill).
export async function getCashierSeats(): Promise<ApiResponse<CashierSeatUsageDto[]>> {
  return apiRequest("/api/admin/cashier-seats");
}
export async function setCashierSeats(companyId: string, seats: number): Promise<ApiResponse<CashierSeatUsageDto>> {
  return apiRequest(`/api/admin/companies/${companyId}/cashier-seats`, { method: "PUT", body: JSON.stringify({ seats }) });
}

// ==================== THE MANAGER'S ALERTS (push + this list; no SMS) ====================
export interface OfficeAlertDto { id: string; at: string; kind: "Rate" | "Reversal" | "Void" | string; title: string; body: string; isRead: boolean; }
export interface OfficeAlertPageDto { items: OfficeAlertDto[]; totalCount: number; unread: number; page: number; pageSize: number; }

export const getStaffAlerts = (page = 1, pageSize = 30) =>
  apiRequest<OfficeAlertPageDto>(`/api/staff/alerts?page=${page}&pageSize=${pageSize}`);
export const getStaffAlertsUnread = () => apiRequest<number>("/api/staff/alerts/unread-count");
export const markStaffAlertRead = (id: string) => apiRequest<number>(`/api/staff/alerts/${id}/read`, { method: "POST" });
export const markAllStaffAlertsRead = () => apiRequest<number>("/api/staff/alerts/read-all", { method: "POST" });
