// Super admin API types and DTOs, split out of superadmin-api.ts (audit L19: files over 800 lines).
// Unchanged; superadmin-api.ts re-exports them, so imports elsewhere stay the same.

// ==================== TYPES ====================

export interface ApiResponse<T> {
  success: boolean;
  message: string;
  data: T;
}

export interface PagedResult<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
  totalPages: number;
}

// Enums
export enum SubscriptionPlan {
  Free = "Free",
  Starter = "Starter",
  Professional = "Professional",
  Enterprise = "Enterprise",
}

export enum SubscriptionStatus {
  Active = "Active",
  Trial = "Trial",
  Expired = "Expired",
  Cancelled = "Cancelled",
  Suspended = "Suspended",
}

export enum SecurityAlertType {
  FailedLogin = "FailedLogin",
  SuspiciousActivity = "SuspiciousActivity",
  UnauthorizedAccess = "UnauthorizedAccess",
  IPBlocked = "IPBlocked",
  AccountLocked = "AccountLocked",
  PasswordReset = "PasswordReset",
  NewDevice = "NewDevice",
  RateLimitExceeded = "RateLimitExceeded",
}

// Dashboard
export interface SuperAdminDashboard {
  totalCompanies: number;
  activeCompanies: number;
  trialCompanies: number;
  expiredCompanies: number;
  suspendedCompanies: number;
  companiesGrowth: number;
  totalUsers: number;
  totalClients: number;
  activeUsersToday: number;
  usersGrowth: number;
  monthlyRecurringRevenue: number;
  totalRevenue: number;
  pendingPayments: number;
  revenueGrowth: number;
  totalTransactionsVolume: number;
  monthlyTransactionsVolume: number;
  totalTransactionsCount: number;
  monthlyTransactionsCount: number;
  volumeGrowth: number;
  systemStatus: string;
  errorsLast24h: number;
  securityAlertsActive: number;
  topCompaniesByVolume: CompanyRank[];
  topCompaniesByTransactions: CompanyRank[];
  recentSignups: CompanyStats[];
  expiringSubscriptions: CompanyStats[];
  recentErrors: SystemLog[];
  companies: CompanySummary[];
  /** Platform volume per currency — never added across currencies */
  totalVolumeByCurrency?: CurrencyAmount[];
  monthlyVolumeByCurrency?: CurrencyAmount[];
  /** Bureaus per home currency, e.g. KES: 5, UGX: 3 */
  companiesByBaseCurrency?: { currency: number; count: number }[];
}

export interface CurrencyAmount {
  currency: number;
  currencyCode: string;
  amount: number;
}

export interface CompanyRank {
  id: string;
  name: string;
  code: string;
  value: number;
  rank: number;
  baseCurrency?: number;
  transactionCount?: number;
  volumeByCurrency?: CurrencyAmount[];
}

export interface CompanySummary {
  id: string;
  code: string;
  name: string;
  ownerName: string;
  totalClients: number;
  totalTransactions: number;
  totalBalanceKES: number;
  totalBalanceUSD: number;
  isActive: boolean;
}

// Company
export interface CompanyStats {
  id: string;
  code: string;
  name: string;
  ownerName: string;
  email: string | null;
  whatsAppNumber: string;
  isActive: boolean;
  createdAt: string;
  lastLoginAt: string | null;
  subscriptionPlan: SubscriptionPlan;
  subscriptionStatus: SubscriptionStatus;
  subscriptionStartDate: string | null;
  subscriptionExpiresAt: string | null;
  monthlyFee: number;
  totalPaid: number;
  lastPaymentDate: string | null;
  totalUsers: number;
  activeUsers: number;
  totalClients: number;
  activeClients: number;
  totalTransactions: number;
  monthlyTransactions: number;
  totalVolume: number;
  monthlyVolume: number;
  lastActivityAt: string | null;
  errorCount: number;
  totalVolumeByCurrency?: CurrencyAmount[];
  monthlyVolumeByCurrency?: CurrencyAmount[];
  /** Home currency: 0 = KES, 2 = UGX */
  baseCurrency?: number;
}

export interface CompanyDetail extends CompanyStats {
  logoUrl: string | null;
  taxId: string | null;
  website: string | null;
  address: string | null;
  bankAccountsCount: number;
  mpesaAgentsCount: number;
  totalCashBalanceKES: number;
  totalCashBalanceUSD: number;
  totalBankBalanceKES: number;
  totalBankBalanceUSD: number;
  totalMpesaBalance: number;
  totalClientBalanceKES: number;
  totalClientBalanceUSD: number;
  otherCurrencyHoldings?: CurrencyHolding[];
  recentTransactions: RecentTransaction[];
  recentLogins: LoginHistory[];
  unreconciledCount: number;
  /** Home currency (0 = KES, 2 = UGX) and whether it can still change */
  baseCurrency?: number;
  canChangeBaseCurrency?: boolean;
}

export interface CurrencyHolding {
  currency: number;
  currencyCode: string;
  cashBalance: number;
  bankBalance: number;
  clientBalance: number;
}

export interface RecentTransaction {
  id: string;
  code: string;
  description: string;
  amount: number;
  currency: string;
  transactionType: string;
  transactionDate: string;
}

// System Health
export interface SystemHealth {
  overallStatus: string;
  apiStatus: string;
  apiResponseTimeMs: number;
  apiRequestsPerMinute: number;
  apiErrorRate: number;
  databaseStatus: string;
  databaseLatencyMs: number;
  databaseConnections: number;
  serverCpuUsage: number;
  serverMemoryUsage: number;
  serverDiskUsage: number;
  activeWebSockets: number;
  uptimeSeconds: number;
  lastCheckedAt: string;
  errorsLast24h: number;
  warningsLast24h: number;
  criticalAlertsLast24h: number;
  /** Why the status isn't Healthy, in plain words. */
  reasons?: string[];
}

// Security
export interface SecurityOverview {
  failedLoginsLast24h: number;
  failedLoginsLast7d: number;
  lockedAccounts: number;
  suspiciousActivities: number;
  blockedIPs: number;
  activeAlerts: number;
  recentAlerts: SecurityAlert[];
  recentFailedLogins: LoginHistory[];
}

export interface SecurityAlert {
  id: string;
  alertType: SecurityAlertType;
  severity: string;
  message: string;
  companyId: string | null;
  companyName: string | null;
  ipAddress: string | null;
  isResolved: boolean;
  createdAt: string;
  resolvedAt: string | null;
}

export interface BlockedIP {
  id: string;
  ipAddress: string;
  reason: string;
  blockedUntil: string | null;
  isActive: boolean;
  createdAt: string;
}

export interface IPWhitelist {
  id: string;
  ipAddress: string;
  description: string | null;
  isActive: boolean;
  createdAt: string;
}

// Financial
export interface FinancialOverview {
  totalRevenue: number;
  monthlyRevenue: number;
  yearlyRevenue: number;
  pendingPayments: number;
  revenueGrowth: number;
  revenueByPlan: RevenueByPlan[];
  totalTransactionsVolume: number;
  monthlyTransactionsVolume: number;
  avgTransactionSize: number;
  transactionsByType: TransactionTypeStats[];
  totalVolumeByCurrency?: CurrencyAmount[];
  monthlyVolumeByCurrency?: CurrencyAmount[];
}

export interface RevenueByPlan {
  plan: string;
  revenue: number;
  companyCount: number;
  percentage: number;
}

export interface TransactionTypeStats {
  type: string;
  count: number;
  volume: number;
}

export interface PaymentHistory {
  id: string;
  companyId: string;
  companyName: string;
  amount: number;
  currency: string;
  paymentMethod: string;
  status: string;
  reference: string | null;
  paidAt: string | null;
  periodStart: string;
  periodEnd: string;
}

// Analytics
export interface AnalyticsOverview {
  dailyActiveUsers: number;
  weeklyActiveUsers: number;
  monthlyActiveUsers: number;
  avgSessionDurationSeconds: number;
  featureUsage: FeatureUsage[];
  userGrowth: GrowthDataPoint[];
  transactionGrowth: GrowthDataPoint[];
  revenueGrowth: GrowthDataPoint[];
}

export interface FeatureUsage {
  feature: string;
  totalUses: number;
  uniqueUsers: number;
}

export interface GrowthDataPoint {
  period: string;
  value: number;
}

// Audit & Logs
export interface AuditLog {
  id: string;
  companyId: string | null;
  companyName: string | null;
  userId: string | null;
  userName: string | null;
  action: string;
  entityType: string;
  entityId: string | null;
  oldValues: string | null;
  newValues: string | null;
  ipAddress: string | null;
  createdAt: string;
}

export interface LoginHistory {
  id: string;
  companyId: string | null;
  companyName: string | null;
  userId: string | null;
  userName: string | null;
  userRole: string;
  ipAddress: string;
  location: string | null;
  isSuccessful: boolean;
  failureReason: string | null;
  loginAt: string;
}

export interface SystemLog {
  id: string;
  level: string;
  source: string;
  message: string;
  stackTrace: string | null;
  companyId: string | null;
  createdAt: string;
  /** Set once a super admin marks the cause fixed. */
  resolvedAt?: string | null;
}

// ==================== DTOs ====================

export interface UpdateCompanyDto {
  name?: string;
  ownerName?: string;
  email?: string;
  logoUrl?: string;
  taxId?: string;
  website?: string;
  address?: string;
}

export interface UpdateSubscriptionDto {
  plan: string;
  status: string;
  monthlyFee: number;
  expiresAt?: string;
}
