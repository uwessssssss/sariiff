using SARIFF.Core.Enums;

namespace SARIFF.Core.DTOs;

// ==================== CASHIERS (staff logins under a bureau) ====================

public record StaffMemberDto(Guid Id, string FullName, string PhoneNumber, bool IsActive, DateTime? LastLoginAt, DateTime CreatedAt);

/// <summary>Created by the manager. The cashier signs in with the bureau's code, this phone and this password.</summary>
public record CreateStaffDto(string FullName, string PhoneNumber, string Password);

public record UpdateStaffDto(string? FullName = null, string? PhoneNumber = null, bool? IsActive = null, string? NewPassword = null);

/// <summary>The manager's view: the bureau's cashiers and its seats.</summary>
public record StaffOverviewDto(int Seats, int Active, int PeakThisMonth, List<StaffMemberDto> Cashiers);

/// <summary>The super admin's view of one bureau's cashier seats, for billing.</summary>
public record CashierSeatUsageDto(Guid CompanyId, string CompanyName, string CompanyCode, int Seats, int Active, int Total, int PeakThisMonth, int PeakLastMonth);

public record SetCashierSeatsDto(int Seats);

/// <summary>One line of the manager's audit: who did what, when, from where.</summary>
public record StaffAuditEntryDto(DateTime At, Guid? UserId, string Who, string WhoRole, string Action, string EntityType, Guid? EntityId, string? Details, string? IpAddress);

public record StaffAuditPageDto(List<StaffAuditEntryDto> Items, int TotalCount, int Page, int PageSize, List<StaffPersonDto> People);

/// <summary>Someone who can appear in the audit: the manager (the bureau's login) or a cashier.</summary>
public record StaffPersonDto(Guid Id, string Name, string Role);

/// <summary>One of the manager's alerts: something a cashier did (big rate move, reversal, voided exchange).</summary>
public record OfficeAlertDto(Guid Id, DateTime At, string Kind, string Title, string Body, bool IsRead);

public record OfficeAlertPageDto(List<OfficeAlertDto> Items, int TotalCount, int Unread, int Page, int PageSize);
