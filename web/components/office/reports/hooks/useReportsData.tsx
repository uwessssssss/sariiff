"use client";

import { Activity, ArrowLeftRight, BarChart3, Building2, TrendingUp, Users, Wallet } from "lucide-react";
import { toKes } from "../helpers";
import { getProfitLoss } from "@/lib/api";
import { useAuth } from "@/providers/AuthProvider";
import { inDateRange, rangeBounds } from "@/lib/dates";
import { toast } from "sonner";
import { useCallback, useState } from "react";
import { type useReportsState } from "./useReportsState";

/** Reports: data (part 2 of 3 of useReports). */
export function useReportsData(prev: ReturnType<typeof useReportsState>) {
  // Profit and loss is for managers only (owner, 16 Dec 2026); the server refuses cashiers too.
  const { user } = useAuth();
  const isCashier = user?.staffRole === "Cashier";
  const { accountSummary, baseCode, clientBalances, currencyFilter, dateFrom, dateRange, dateTo, currentPage, dailyReport, exchangeSummary, fetchAccountSummary, fetchClientBalances, fetchDailyReport, fetchExchangeSummary, fetchTransactions, itemsPerPage, profitLossData, reportType, searchTerm, selectedDate, setCurrentPage, setLoading, setProfitLossData, statistics, transactionTypeFilter, transactions } = prev;
  // Fetch profit and loss data
  // Profit and loss for the chosen period, worked out by the server (16 Dec 2026). It used to
  // be put together here from this month's trades and EXP- postings only: income accounts
  // never reached it, past months moved with today's rate, and no other period was possible.
  const fetchProfitLoss = useCallback(async () => {
    if (isCashier) { setProfitLossData(null); return; }
    try {
      const { from, to } = rangeBounds(dateRange, dateFrom, dateTo);
      const res = await getProfitLoss(from, to);
      if (!res.success || !res.data) {
        toast.error(res.message || "Failed to load profit & loss");
        setProfitLossData(null);
        return;
      }
      const s = res.data;
      const colors = ["#10B981", "#3B82F6", "#8B5CF6", "#F59E0B", "#EF4444", "#EC4899", "#06B6D4"];
      setProfitLossData({
        period: `${from} to ${to}`,
        exchangeProfit: s.totalExchangeProfit,
        totalIncome: s.totalRevenue,
        totalExpenses: s.totalExpenses,
        netProfit: s.operatingProfit,
        profitByCategory: [
          ...s.exchangeProfit.map((l) => ({ category: l.name, amount: l.amount })),
          ...(s.currencySpread ?? []).map((l) => ({ category: `Spread: ${l.name}`, amount: l.amount })),
          ...s.otherIncome.map((l) => ({ category: l.name, amount: l.amount })),
          ...s.expenses.map((l) => ({ category: l.name, amount: -l.amount })),
        ].map((x, i) => ({ ...x, color: colors[i % colors.length] })),
        dailyProfits: s.trend.map((p) => {
          const d = new Date(p.date.slice(0, 10) + "T00:00:00");
          return {
            date: s.trendByMonth
              ? d.toLocaleDateString("en-KE", { month: "short", year: "2-digit" })
              : d.toLocaleDateString("en-KE", { day: "numeric", month: "short" }),
            profit: p.profit,
          };
        }),
        statement: s,
      });
    } catch (error) {
      console.error("Error fetching profit/loss data:", error);
      toast.error("Failed to load profit & loss data");
    }
  }, [dateRange, dateFrom, dateTo, setProfitLossData, isCashier]);
  // Main fetch function
  const fetchReportData = useCallback(async () => {
    setLoading(true);
    try {
      switch (reportType) {
        case "daily":
          await fetchDailyReport(selectedDate);
          break;
        case "transactions":
          await fetchTransactions();
          break;
        case "clients":
          await fetchClientBalances();
          break;
        case "accounts":
          await fetchAccountSummary();
          break;
        case "cashflow":
          await Promise.all([fetchAccountSummary(), fetchTransactions()]);
          break;
        case "exchange":
          await fetchExchangeSummary();
          break;
        case "profit":
          await Promise.all([fetchProfitLoss(), fetchExchangeSummary()]);
          break;
        default:
          await Promise.all([
            fetchDailyReport(selectedDate),
            fetchTransactions(),
            fetchClientBalances(),
            fetchAccountSummary(),
          ]);
      }
    } catch (error) {
      console.error("Error fetching report data:", error);
      toast.error("Failed to load report data");
    } finally {
      setLoading(false);
    }
  }, [
    reportType,
    selectedDate,
    fetchDailyReport,
    fetchTransactions,
    fetchClientBalances,
    fetchAccountSummary,
    fetchExchangeSummary,
    fetchProfitLoss,
  ]);
  const allReportCards = [
    {
      id: "daily" as const,
      title: "Daily Summary",
      description: "Today's activity overview",
      icon: Activity,
      gradient: "bg-red-600",
      count: dailyReport
        ? `${dailyReport.transactionSummary.transactionCount} transactions`
        : "Daily report",
      bgColor: "bg-red-50",
      borderColor: "border-red-200",
    },
    {
      id: "transactions" as const,
      title: "Transaction Report",
      description: "All debit & credit transactions",
      icon: ArrowLeftRight,
      gradient: "bg-blue-600",
      count: `${statistics.totalTransactions} transactions`,
      bgColor: "bg-slate-50",
      borderColor: "border-blue-200",
    },
    {
      id: "clients" as const,
      title: "Client Balances",
      description: "Client account balances",
      icon: Users,
      gradient: "bg-blue-600",
      count: `${statistics.totalClients} clients`,
      bgColor: "bg-slate-50",
      borderColor: "border-slate-200",
    },
    {
      id: "accounts" as const,
      title: "Account Summary",
      description: "All account balances",
      icon: Building2,
      gradient: "bg-blue-600",
      count: `${statistics.activeAccounts} accounts`,
      bgColor: "bg-slate-50",
      borderColor: "border-slate-200",
    },
    {
      id: "cashflow" as const,
      title: "Cash Flow Report",
      description: "Money in vs money out",
      icon: Wallet,
      gradient: "bg-amber-600",
      count:
        statistics.totalRevenue >= 0
          ? `+${baseCode} ${Math.round(statistics.totalRevenue).toLocaleString()}`
          : `-${baseCode} ${Math.round(Math.abs(statistics.totalRevenue)).toLocaleString()}`,
      bgColor: "bg-amber-50",
      borderColor: "border-amber-200",
    },
    {
      id: "exchange" as const,
      title: "Exchange Summary",
      description: "Currency exchange analysis",
      icon: TrendingUp,
      gradient: "bg-emerald-600",
      count: exchangeSummary
        ? `${exchangeSummary.totalExchanges} exchanges`
        : "Exchange data",
      bgColor: "bg-emerald-50",
      borderColor: "border-emerald-200",
    },
    {
      id: "profit" as const,
      title: "Profit & Loss",
      description: "Revenue and expenses",
      icon: BarChart3,
      gradient: "bg-emerald-600",
      count: profitLossData
        ? `${
            profitLossData.netProfit >= 0 ? "+" : ""
          }${baseCode} ${profitLossData.netProfit.toLocaleString()}`
        : "P&L Statement",
      bgColor: "bg-emerald-50",
      borderColor: "border-green-200",
    },
  ];
  const reportCards = allReportCards.filter((c) => !(isCashier && c.id === "profit"));
  // Filter transactions
  const filteredTransactions = transactions.filter((txn) => {
    const matchesSearch =
      txn.description?.toLowerCase().includes(searchTerm.toLowerCase()) ||
      txn.id?.toLowerCase().includes(searchTerm.toLowerCase()) ||
      txn.reference?.toLowerCase().includes(searchTerm.toLowerCase());
    const matchesCurrency =
      currencyFilter === "all" || txn.currency === currencyFilter;
    const matchesType =
      transactionTypeFilter === "all" || txn.type === transactionTypeFilter;
    // The "Date Range" picker (Today by default) filtered nothing: every transaction ever
    // was listed and exported under it.
    const matchesDate = inDateRange(txn.date, dateRange, dateFrom, dateTo);

    return matchesSearch && matchesCurrency && matchesType && matchesDate;
  });
  // Currencies any client holds (KES and USD always shown)
  const clientCurrencies: number[] = (() => {
    const set = new Set<number>([0, 1]);
    for (const c of clientBalances) for (const [k, v] of Object.entries(c.balances)) if (v) set.add(Number(k));
    return [...set].sort((a, b) => a - b);
  })();
  // Today's rates for home-currency charts (re-render once loaded)
  const [, setRatesLoaded] = useState(0);
  // Pagination logic
  const totalPages = Math.ceil(filteredTransactions.length / itemsPerPage);
  const indexOfLastItem = currentPage * itemsPerPage;
  const indexOfFirstItem = indexOfLastItem - itemsPerPage;
  const currentItems = filteredTransactions.slice(
    indexOfFirstItem,
    indexOfLastItem,
  );
  const handlePageChange = (pageNumber: number) => {
    setCurrentPage(pageNumber);
    window.scrollTo({ top: 0, behavior: "smooth" });
  };
  // Prepare chart data from real data
  const transactionChartData = (() => {
    const days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    const chartData = days.map((day) => ({ name: day, debits: 0, credits: 0 }));

    transactions.forEach((txn) => {
      const date = new Date(txn.date);
      const dayIndex = date.getDay();
      // Different currencies are converted to KES, never added raw
      const kes = toKes(txn.amount, txn.currency);
      if (kes === null) return;
      if (txn.type === "debit") {
        chartData[dayIndex].debits += kes;
      } else if (txn.type === "credit") {
        chartData[dayIndex].credits += kes; // transfers between tills are neither
      }
    });

    return chartData;
  })();
  const accountTypeData = (() => {
    const data: { name: string; value: number }[] = [];
    if (accountSummary) {
      if (accountSummary.cashAccounts.length > 0) {
        data.push({ name: "Cash", value: accountSummary.cashAccounts.length });
      }
      if (accountSummary.bankAccounts.length > 0) {
        data.push({ name: "Bank", value: accountSummary.bankAccounts.length });
      }
      if (accountSummary.mpesaAgents.length > 0) {
        data.push({ name: "Mobile money", value: accountSummary.mpesaAgents.length });
      }
    }
    return data;
  })();

  return {
    fetchProfitLoss,
    fetchReportData,
    reportCards,
    filteredTransactions,
    clientCurrencies,
    setRatesLoaded,
    totalPages,
    indexOfLastItem,
    indexOfFirstItem,
    currentItems,
    handlePageChange,
    transactionChartData,
    accountTypeData,
  };
}
