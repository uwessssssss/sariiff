using SARIFF.Core.Enums;
using System.ComponentModel.DataAnnotations;

namespace SARIFF.Core.Entities;

/// <summary>
/// Company/Office User entity (PDF Section 2.2)
/// Represents a business subscribing to the platform
/// </summary>
public class Company : BaseEntity
{
    public string Code { get; set; } = string.Empty; // FB-2026-0001
    public string CodePrefix { get; set; } = string.Empty; // FB, AFB, SE (2-3 chars)
    public string Name { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string WhatsAppNumber { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    
    // Company branding for invoices (PDF Section 5.9)
    public string? LogoUrl { get; set; }
    public string? TaxId { get; set; }
    public string? Website { get; set; }
    public string? Address { get; set; }
    
    public bool IsActive { get; set; } = true;
    public int FailedLoginAttempts { get; set; } = 0;
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    // Subscription fields for SuperAdmin billing
    public SubscriptionPlan SubscriptionPlan { get; set; } = SubscriptionPlan.Free;
    public SubscriptionStatus SubscriptionStatus { get; set; } = SubscriptionStatus.Trial;
    public DateTime? SubscriptionStartDate { get; set; }
    public DateTime? SubscriptionExpiresAt { get; set; }
    public decimal MonthlyFee { get; set; } = 0;
    public decimal TotalPaid { get; set; } = 0;
    public DateTime? LastPaymentDate { get; set; }
    
    // Transaction PIN — set by SuperAdmin, verified by office users
    public string? TransactionPinHash { get; set; }
    public bool IsTransactionPinEnabled { get; set; } = false;

    // Cashiers: their own logins under this bureau. The bureau's own login is the manager.
    /// <summary>Cashier seats the bureau pays for, set by the super admin. The manager can't switch on more.</summary>
    public int CashierSeats { get; set; } = 0;
    /// <summary>The manager can lock today's rate: cashiers then can't change it.</summary>
    public bool IsRateLocked { get; set; } = false;
    // Wrong transaction-PIN tries, for the lockout (kept here, not in server memory,
    // so it holds across restarts and across more than one API instance).
    public int PinFailedAttempts { get; set; }
    public DateTime? PinFailuresSince { get; set; }

    // The manager's own approval PIN (owner, 18 Dec 2026): typed on a cashier's screen to let one
    // posting take a client past their credit limit. Set by the manager, never by a cashier or
    // the super admin, and apart from the transaction PIN that cashiers type every day.
    public string? ManagerPinHash { get; set; }
    public int ManagerPinFailedAttempts { get; set; }
    public DateTime? ManagerPinFailuresSince { get; set; }

    /// <summary>
    /// The bureau's home currency: rates are quoted as "base per 1 foreign",
    /// profit is booked in it (mobile money wallets hold their network's currency). KES for Kenyan
    /// bureaus, UGX for Ugandan ones. Set by the super admin; it can only be
    /// changed while the company has no exchange history.
    /// </summary>
    public Currency BaseCurrency { get; set; } = Currency.KES;
}

/// <summary>
/// Subscription Payment entity for tracking company payments to platform
/// </summary>
public class SubscriptionPayment : BaseEntity
{
    public Guid CompanyId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "KES";
    public string PaymentMethod { get; set; } = string.Empty; // M-Pesa, Bank Transfer, etc.
    public string Status { get; set; } = "Pending"; // Pending, Completed, Failed, Refunded
    public string? Reference { get; set; }
    public string? MpesaReceiptNumber { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// A cashier: a person with their own login under a bureau (bureau code + their phone +
/// their password, and their own SMS code). Everything they do is stamped with this id,
/// so the manager's audit shows who did it. Created and switched off by the manager.
/// </summary>
public class StaffMember : BaseEntity
{
    public Guid CompanyId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    public DateTime? LastLoginAt { get; set; }
    // Stress test F2 (22 Dec 2026): this cashier's own wrong transaction PINs. They used to be
    // counted on the bureau, so one cashier's guesses locked everyone, the manager included.
    public int PinFailedAttempts { get; set; }
    public DateTime? PinFailuresSince { get; set; }
}

/// <summary>
/// Each time a cashier is switched on or off. Billing uses the most cashiers that were
/// active at any one time in the month, so switching off before the billing date saves nothing.
/// </summary>
public class StaffSeatEvent : BaseEntity
{
    public Guid CompanyId { get; set; }
    public Guid StaffMemberId { get; set; }
    public bool Active { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Something a cashier did that the manager should hear about at once (a big rate move, a reversal,
/// a voided exchange). Kept for the manager's alerts list and sent as a push to the manager's phone.
/// No SMS: it would cost the bureau money on every alert.
/// </summary>
public class OfficeAlert : BaseEntity
{
    public Guid CompanyId { get; set; }
    public string Kind { get; set; } = string.Empty;   // "Rate", "Reversal", "Void"
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public Guid? StaffMemberId { get; set; }
    public Guid? EntityId { get; set; }
    public DateTime? ReadAt { get; set; }
}
