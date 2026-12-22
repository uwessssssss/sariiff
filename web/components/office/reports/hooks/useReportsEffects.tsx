"use client";

import { ExportFormat, loadKesRates, resetRatesLoaded } from "../helpers";
import { useEffect } from "react";
import { type useReportsState } from "./useReportsState";
import { type useReportsData } from "./useReportsData";
import { exportReport } from "./reportExport";

/** Reports: effects (part 3 of 3 of useReports). */
export function useReportsEffects(prev: ReturnType<typeof useReportsState> & ReturnType<typeof useReportsData>) {
  const { base, currencyFilter, dateFrom, dateRange, dateTo, dailyReport, fetchReportData, reportType, searchTerm, setCurrentPage, setDailyShown, setRatesLoaded, transactionTypeFilter } = prev;
  const COLORS = [
    "#3b82f6",
    "#10b981",
    "#f59e0b",
    "#ef4444",
    "#8b5cf6",
    "#ec4899",
  ];
  const handleExport = (format: ExportFormat) => exportReport(format, prev);
  const handlePrint = () => {
    window.print();
  };
  useEffect(() => { setDailyShown(50); }, [dailyReport]);
  useEffect(() => {
    fetchReportData();
  }, [fetchReportData]);
  useEffect(() => {
    resetRatesLoaded();
    loadKesRates(base).then(() => setRatesLoaded((n) => n + 1)).catch(() => {});
  }, [base]);
  // Reset to page 1 when filters change
  useEffect(() => {
    setCurrentPage(1);
  }, [searchTerm, currencyFilter, transactionTypeFilter, reportType, dateRange, dateFrom, dateTo]);

  return {
    COLORS,
    handleExport,
    handlePrint,
  };
}
