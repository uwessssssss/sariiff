import { StyleSheet } from "react-native";
import { colors, spacing, borderRadius, fontSize, fontWeight, fonts } from "../../theme";

// The office dashboard's styles, split out of OfficeDashboardScreen.tsx (audit L19); unchanged.
export const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.background },

  // Header
  header: {
    paddingHorizontal: spacing.lg,
    paddingTop: spacing.md,
    paddingBottom: spacing.xl,
    borderBottomLeftRadius: borderRadius.xl,
    borderBottomRightRadius: borderRadius.xl,
  },
  headerRow: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
  },
  greeting: {
    fontSize: fontSize.sm,
    color: "#94A3B8",
    fontWeight: fontWeight.medium,
  },
  userName: {
    fontSize: fontSize.xl,
    color: "#F1F5F9",
    fontWeight: fontWeight.extrabold,
    marginTop: 2,
  },
  headerActions: { flexDirection: "row", gap: spacing.sm },
  headerBtn: {
    width: 38,
    height: 38,
    borderRadius: borderRadius.sm,
    backgroundColor: "rgba(255,255,255,0.1)",
    alignItems: "center",
    justifyContent: "center",
    borderWidth: 1,
    borderColor: "rgba(255,255,255,0.15)",
  },

  scroll: { paddingHorizontal: spacing.lg, paddingTop: spacing.lg },
  heroFigure: { fontSize: 34, color: colors.text, fontFamily: fonts.display, fontWeight: "700", letterSpacing: -0.6 },
  summaryFigure: { fontSize: 22, color: colors.text, fontFamily: fonts.display, fontWeight: "700", letterSpacing: -0.3 },

  // Balance Cards
  cardRow: { flexDirection: "row", gap: spacing.sm, marginBottom: spacing.sm },
  halfCard: { flex: 1 },
  balanceCard: {
    borderRadius: borderRadius.lg,
    padding: spacing.lg,
    overflow: "hidden",
    minHeight: 120,
    justifyContent: "flex-end",
  },
  decorCircle1: {
    position: "absolute",
    top: -20,
    right: -20,
    width: 80,
    height: 80,
    borderRadius: 40,
    backgroundColor: "rgba(255,255,255,0.08)",
  },
  decorCircle2: {
    position: "absolute",
    bottom: -15,
    left: -15,
    width: 60,
    height: 60,
    borderRadius: 30,
    backgroundColor: colors.borderLight,
  },
  cardInner: { position: "relative" },
  cardHeader: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    marginBottom: spacing.sm,
  },
  glassIcon: {
    width: 36,
    height: 36,
    borderRadius: borderRadius.sm,
    backgroundColor: "rgba(255,255,255,0.2)",
    alignItems: "center",
    justifyContent: "center",
    borderWidth: 1,
    borderColor: "rgba(255,255,255,0.3)",
  },
  cardLabel: {
    fontSize: 10,
    fontWeight: fontWeight.bold,
    color: "rgba(255,255,255,0.8)",
    letterSpacing: 1.5,
  },
  cardValue: {
    fontSize: fontSize.xl,
    fontWeight: fontWeight.extrabold,
    fontFamily: fonts.display,
    color: "#FFF",
    marginBottom: 2,
  },
  cardSub: {
    fontSize: fontSize.xs,
    color: "rgba(255,255,255,0.65)",
    fontWeight: fontWeight.medium,
  },

  // Bank Cards (glass, dark)
  bankCard: {
    backgroundColor: colors.glass,
    borderRadius: borderRadius.lg,
    padding: spacing.lg,
    borderWidth: 1,
    borderColor: colors.border,
  },
  bankIcon: {
    width: 40,
    height: 40,
    borderRadius: borderRadius.sm,
    alignItems: "center",
    justifyContent: "center",
    marginBottom: spacing.sm,
  },
  bankLabel: {
    fontSize: fontSize.sm,
    fontWeight: fontWeight.bold,
    color: colors.textSecondary,
    marginBottom: 4,
  },
  bankValue: {
    fontSize: fontSize.xl,
    fontWeight: fontWeight.extrabold,
    fontFamily: fonts.display,
  },

  // Daily Activity Section
  dailySection: {
    backgroundColor: colors.glass,
    borderRadius: borderRadius.lg,
    padding: spacing.lg,
    borderWidth: 1,
    borderColor: colors.border,
    marginTop: spacing.md,
    marginBottom: spacing.lg,
  },
  dailyHeader: {
    flexDirection: "row",
    alignItems: "center",
    gap: spacing.sm,
    marginBottom: 2,
  },
  dailyTitle: {
    fontSize: fontSize.lg,
    fontWeight: fontWeight.bold,
    color: colors.text,
  },
  dailyDate: {
    fontSize: fontSize.xs,
    color: colors.textTertiary,
    marginBottom: spacing.lg,
  },

  currencyTag: {
    fontSize: fontSize.xs,
    fontWeight: fontWeight.bold,
    color: colors.textSecondary,
    letterSpacing: 1,
    textTransform: "uppercase",
    marginBottom: spacing.sm,
    flexDirection: "row",
    alignItems: "center",
  },
  tagDot: { width: 6, height: 6, borderRadius: 3, display: "flex" },

  flowRow: { flexDirection: "row", gap: spacing.sm, marginBottom: spacing.sm },
  flowCard: {
    flex: 1,
    borderRadius: borderRadius.md,
    padding: spacing.md,
    borderWidth: 2,
  },
  flowCardHead: {
    flexDirection: "row",
    alignItems: "center",
    gap: 4,
    marginBottom: spacing.xs,
  },
  flowLabel: { fontSize: 9, fontWeight: fontWeight.bold, letterSpacing: 0.5 },
  flowValue: { fontSize: fontSize.lg, fontWeight: fontWeight.extrabold },

  netRow: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
    borderRadius: borderRadius.md,
    padding: spacing.md,
    borderWidth: 2,
  },
  netLabel: {
    fontSize: fontSize.sm,
    fontWeight: fontWeight.bold,
    color: colors.textSecondary,
  },
  netValue: { fontSize: fontSize.lg, fontWeight: fontWeight.extrabold },

  // Quick Stats
  quickStatsRow: {
    flexDirection: "row",
    backgroundColor: colors.glass,
    borderRadius: borderRadius.lg,
    padding: spacing.lg,
    marginBottom: spacing.lg,
    borderWidth: 1,
    borderColor: colors.border,
  },
  quickStat: { flex: 1, alignItems: "center" },
  quickStatValue: {
    fontSize: fontSize.xxl,
    fontWeight: fontWeight.extrabold,
    fontFamily: fonts.display,
    color: colors.gold,
  },
  quickStatLabel: {
    fontSize: fontSize.xs,
    color: colors.textSecondary,
    fontWeight: fontWeight.semibold,
    marginTop: 2,
  },
  quickStatDivider: {
    width: 1,
    backgroundColor: colors.border,
    marginHorizontal: spacing.sm,
  },
});
