import { Animated, Text, TouchableOpacity, View } from "react-native";
import { useAuth } from "../../../../hooks/useAuth";
import { Currency, currencyCode, formatCurrency, formatSigned } from "../../../../types";
import { borderRadius, colors, fontSize, fontWeight, shadows, spacing } from "../../../../theme";
import { type ExchangeScreenVM } from "../useExchangeScreen";

export function TodaySummary({ vm }: { vm: ExchangeScreenVM }) {
  const { base, baseCode, makeAnim, todaySummary } = vm;
  const auth = useAuth();
  const isManager = auth?.user?.staffRole !== "Cashier";
  return (
    <>
      {todaySummary && (
        <Animated.View style={[{ marginBottom: spacing.lg }, makeAnim(3)]}>
          <View
            style={[
              {
                backgroundColor: colors.glass,
                borderColor: colors.border,
                borderWidth: 1,
                borderRadius: borderRadius.lg,
                padding: spacing.lg,
              },
              shadows.sm,
            ]}
          >
            <View
              style={{
                flexDirection: "row",
                justifyContent: "space-between",
                alignItems: "center",
                marginBottom: spacing.md,
              }}
            >
              <Text
                style={{
                  fontSize: fontSize.md,
                  fontWeight: fontWeight.bold,
                  color: colors.text,
                }}
              >
                📊 Today's Summary
              </Text>
              <View
                style={{
                  paddingHorizontal: 10,
                  paddingVertical: 4,
                  borderRadius: 12,
                  backgroundColor: todaySummary.isClosed
                    ? "rgba(57,217,176,0.12)"
                    : todaySummary.openingKes > 0
                      ? "rgba(246,180,94,0.12)"
                      : "rgba(255,107,129,0.12)",
                }}
              >
                <Text
                  style={{
                    fontSize: 10,
                    fontWeight: "700" as any,
                    color: todaySummary.isClosed
                      ? "#166534"
                      : todaySummary.openingKes > 0
                        ? "#92400E"
                        : "#991B1B",
                  }}
                >
                  {todaySummary.isClosed
                    ? "✅ Closed"
                    : todaySummary.openingKes > 0
                      ? "☀️ Open"
                      : "⏳ Not Started"}
                </Text>
              </View>
            </View>
            <View style={{ flexDirection: "row", gap: spacing.sm }}>
              <View
                style={{
                  flex: 1,
                  backgroundColor: "rgba(57,217,176,0.12)",
                  borderRadius: borderRadius.md,
                  padding: spacing.sm,
                  alignItems: "center",
                }}
              >
                <Text style={{ fontSize: fontSize.xs, color: colors.success }}>
                  Exchanges
                </Text>
                <Text
                  style={{
                    fontSize: fontSize.lg,
                    fontWeight: fontWeight.bold,
                    color: colors.success,
                  }}
                >
                  {todaySummary.exchangeCount || 0}
                </Text>
              </View>
              <View
                style={{
                  flex: 1,
                  backgroundColor: "rgba(91,156,255,0.12)",
                  borderRadius: borderRadius.md,
                  padding: spacing.sm,
                  alignItems: "center",
                }}
              >
                <Text style={{ fontSize: fontSize.xs, color: colors.primaryLight }}>
                  {baseCode} Profit
                </Text>
                <Text
                  style={{
                    fontSize: fontSize.md,
                    fontWeight: fontWeight.bold,
                    color: colors.primaryLight,
                  }}
                >
                  {formatCurrency(todaySummary.kesProfit || 0, base)}
                </Text>
              </View>
              <View
                style={{
                  flex: 1,
                  backgroundColor: "rgba(154,123,255,0.12)",
                  borderRadius: borderRadius.md,
                  padding: spacing.sm,
                  alignItems: "center",
                }}
              >
                <Text style={{ fontSize: fontSize.xs, color: "#B9A3FF" }}>
                  USD Profit
                </Text>
                <Text
                  style={{
                    fontSize: fontSize.md,
                    fontWeight: fontWeight.bold,
                    color: "#B9A3FF",
                  }}
                >
                  {formatCurrency(todaySummary.usdProfit || 0, Currency.USD)}
                </Text>
              </View>
            </View>
            {(todaySummary.kesVariance != null &&
              todaySummary.kesVariance !== 0) ||
            (todaySummary.usdVariance != null &&
              todaySummary.usdVariance !== 0) ? (
              <View
                style={{
                  flexDirection: "row",
                  gap: spacing.sm,
                  marginTop: spacing.sm,
                  backgroundColor: "rgba(246,180,94,0.12)",
                  borderRadius: borderRadius.md,
                  padding: spacing.sm,
                }}
              >
                <Text
                  style={{ fontSize: fontSize.xs, color: colors.warning, flex: 1 }}
                >
                  ⚠️ Variance: {baseCode}{" "}
                  {(todaySummary.kesVariance || 0).toLocaleString("en-US", {
                    minimumFractionDigits: 2,
                  })}{" "}
                  | USD{" "}
                  {(todaySummary.usdVariance || 0).toLocaleString("en-US", {
                    minimumFractionDigits: 2,
                  })}
                </Text>
              </View>
            ) : null}
            {/* S6: the opening count against the float as the day began */}
            {[[base, todaySummary.openingKesVariance], [Currency.USD, todaySummary.openingUsdVariance]].map(([cur, off]: any) =>
              off != null && off !== 0 ? (
                <Text key={String(cur)} style={{ fontSize: fontSize.xs, color: colors.warning, marginTop: spacing.xs }}>
                  ⚠️ Opening count {off > 0 ? "over" : "short"}: {formatSigned(off, cur)}
                </Text>
              ) : null)}
            {/* S5: fundings, withdrawals and settlements, so opening + trades + these = closing */}
            {(todaySummary.transfers || []).map((t: any) => (
              <Text key={t.currency} style={{ fontSize: fontSize.xs, color: colors.textSecondary, marginTop: spacing.xs }}>
                {currencyCode(t.currency)} into the float {formatCurrency(t.in, t.currency)} · out {formatCurrency(t.out, t.currency)} (fundings, withdrawals)
              </Text>
            ))}
            {todaySummary.isClosed && isManager ? (
              <TouchableOpacity accessibilityRole="button" onPress={vm.handleReopenDay}
                style={{ marginTop: spacing.sm, minHeight: 44, justifyContent: "center", alignItems: "center", borderRadius: borderRadius.md, borderWidth: 1, borderColor: colors.border }}>
                <Text style={{ color: colors.text, fontSize: fontSize.sm, fontWeight: fontWeight.semibold }}>Reopen day</Text>
              </TouchableOpacity>
            ) : null}
          </View>
        </Animated.View>
      )}
    </>
  );
}
