import React, { useState, useEffect, useRef, useCallback } from "react";
import {
  View,
  Text,
  StyleSheet,
  ScrollView,
  RefreshControl,
  Animated,
  TouchableOpacity,
  } from "react-native";
import { LinearGradient } from "expo-linear-gradient";
import { Ionicons } from "@expo/vector-icons";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { useNavigation } from "@react-navigation/native";
import { useAuth } from "../../hooks/useAuth";
import * as api from "../../services/api";
import { cacheGet, cacheHydrate, cacheSet } from "../../utils/cache";
import {
  DashboardStatsDto,
  TransactionDto,
  formatCurrency,
  Currency,
  TransactionType,
  formatDateTime,
  CURRENCY_COLOR,
  CURRENCY_INFO,
  currencyCode, currencyPlural } from "../../types";
import { useBaseCurrency } from "../../hooks/useBaseCurrency";
import {
  SectionHeader,
  LoadingScreen,
  TransactionRow,
  CountUp,
  SummaryCard,
  SummaryGrid,
  HeroCard,
} from "../../components/ui";
import {
  colors,
  spacing,
  borderRadius,
  fontSize,
  fontWeight,
  shadows,
  fonts,
} from "../../theme";
import { localDate } from '../../utils/dates';

export default function OfficeDashboardScreen() {
  // Home currency (KES in Kenya, UGX in Uganda) leads the dashboard. Mobile money wallets
  // hold their network's currency; the card shows home wallets and lists the others.
  const { base, baseCode } = useBaseCurrency();
  const insets = useSafeAreaInsets();
  const navigation = useNavigation<any>();
  const { user, logout } = useAuth();

  const _cached: any = cacheGet("office_dashboard");
  const [stats, setStats] = useState<DashboardStatsDto | null>(
    _cached?.stats || null,
  );
  const [showingToday, setShowingToday] = useState(true);
  const [listLimit, setListLimit] = useState(20);
  const [transactions, setTransactions] = useState<TransactionDto[]>(
    _cached?.transactions || [],
  );
  const [refreshing, setRefreshing] = useState(false);
  // Currencies this company actually uses — hides KES/USD flow blocks that
  // would otherwise sit empty for a bureau not using that currency.
  const [activeCurrencies, setActiveCurrencies] = useState<number[]>([0, 1]);
  const showKES = activeCurrencies.includes(0);
  const showUSD = activeCurrencies.includes(1);
  const [loading, setLoading] = useState(!_cached);

  const anims = useRef(
    Array(10)
      .fill(null)
      .map(() => new Animated.Value(0)),
  ).current;

  const loadData = useCallback(async () => {
    try {
      // Load the company's actually-used currencies (non-blocking on failure).
      api
        .getCompanyCurrencies()
        .then((res) => {
          if (res.success && res.data?.currencies?.length) {
            setActiveCurrencies(res.data.currencies.map((c: any) => c.value));
          }
        })
        .catch(() => {});

      // The dashboard's figures are shown as soon as they arrive; today's list fills in when
      // the latest postings land (they come with account names, so they are the slower
      // answer: waiting for both kept the whole screen on its spinner after sign-in).
      // The dashboard itself sends only its 10 latest postings and the list used to draw at
      // most 8 of them, so ask for the latest 100 (the most the server gives) and keep today's.
      const recentP = api.getRecentTransactions(100).catch(() => null);
      const statsRes = await api.getDashboardStats();
      if (statsRes.success) {
        setStats(statsRes.data);
        setLoading(false);
        const recentRes = await recentP;
        const recent: TransactionDto[] =
          recentRes && recentRes.success && Array.isArray(recentRes.data)
            ? recentRes.data
            : statsRes.data?.recentTransactions || [];
        // The API sends UTC ("…Z"): its date part is still yesterday from 00:00 to 03:00
        // in Nairobi/Kampala, so compare local dates.
        const today = localDate();
        const todayTxns = recent
          .filter((t: any) => {
            const when = new Date(t.transactionDate || t.createdAt || "");
            return !isNaN(when.getTime()) && localDate(when) === today;
          })
          .sort((a: any, b: any) => new Date(b.createdAt || b.transactionDate).getTime() - new Date(a.createdAt || a.transactionDate).getTime());
        setShowingToday(todayTxns.length > 0);
        const finalTxns = todayTxns.length > 0 ? todayTxns : recent.slice(0, 5);
        setTransactions(finalTxns);
        cacheSet("office_dashboard", { stats: statsRes.data, transactions: finalTxns });
      }
    } catch {}
  }, []);

  const animateIn = () => {
    anims.forEach((a, i) => {
      Animated.spring(a, {
        toValue: 1,
        tension: 60,
        friction: 9,
        useNativeDriver: true,
        delay: i * 70,
      }).start();
    });
  };

  useEffect(() => {
    (async () => {
      const cached: any = await cacheHydrate("office_dashboard");
      if (cached) {
        if (cached.stats) setStats(cached.stats);
        if (cached.transactions) setTransactions(cached.transactions);
        setLoading(false);
      }
      await loadData();
      setLoading(false);
    })();
  }, []);
  // Fade the sections in the moment there is something to show (the cache, or the
  // dashboard's figures). It used to wait for every request, today's list included, so
  // the screen stayed blank after sign-in although the figures had arrived.
  const animated = useRef(false);
  useEffect(() => {
    if (loading || animated.current) return;
    animated.current = true;
    animateIn();
  }, [loading]);

  const onRefresh = async () => {
    setRefreshing(true);
    await loadData();
    setRefreshing(false);
  };

  const makeAnim = (i: number) => ({
    opacity: anims[i],
    transform: [
      {
        translateY: anims[i].interpolate({
          inputRange: [0, 1],
          outputRange: [30, 0],
        }),
      },
    ],
  });

  if (loading) return <LoadingScreen message="Loading dashboard..." />;
  const s = stats;

  const homeRow = (s?.byCurrency || []).find((h) => h.currency === base);
  const homeCash = homeRow ? homeRow.cash : base === Currency.KES ? s?.cashKES || 0 : 0;
  const homeBank = homeRow ? homeRow.bank : base === Currency.KES ? s?.totalBankKES || 0 : 0;

  // One currency's money in / out / net for today.
  const renderFlow = (f: { currency: number; totalDebit: number; totalCredit: number; netFlow: number }) => (
                <View key={f.currency}>
                  <Text style={[styles.currencyTag, { marginTop: spacing.lg }]}>
                    <View style={[styles.tagDot, { backgroundColor: CURRENCY_COLOR[f.currency] || "#475569" }]} />{" "}
                    {CURRENCY_INFO[f.currency]?.label || currencyCode(f.currency)}
                  </Text>
                  <View style={styles.flowRow}>
                    <View style={[styles.flowCard, { backgroundColor: "rgba(57,217,176,0.12)", borderColor: "rgba(57,217,176,0.32)" }]}>
                      <View style={styles.flowCardHead}>
                        <Ionicons name="arrow-down-circle" size={16} color={colors.success} />
                        <Text style={[styles.flowLabel, { color: colors.success }]}>MONEY IN</Text>
                      </View>
                      <Text style={[styles.flowValue, { color: colors.success }]}>{formatCurrency(f.totalDebit, f.currency)}</Text>
                    </View>
                    <View style={[styles.flowCard, { backgroundColor: "rgba(255,107,129,0.12)", borderColor: "rgba(255,107,129,0.32)" }]}>
                      <View style={styles.flowCardHead}>
                        <Ionicons name="arrow-up-circle" size={16} color={colors.danger} />
                        <Text style={[styles.flowLabel, { color: colors.danger }]}>MONEY OUT</Text>
                      </View>
                      <Text style={[styles.flowValue, { color: colors.danger }]}>{formatCurrency(f.totalCredit, f.currency)}</Text>
                    </View>
                  </View>
                  <View
                    style={[
                      styles.netRow,
                      f.netFlow >= 0
                        ? { backgroundColor: "rgba(57,217,176,0.12)", borderColor: "rgba(57,217,176,0.32)" }
                        : { backgroundColor: "rgba(255,107,129,0.12)", borderColor: "rgba(255,107,129,0.32)" },
                    ]}
                  >
                    <Text style={styles.netLabel}>Net Flow ({currencyCode(f.currency)})</Text>
                    <Text style={[styles.netValue, { color: f.netFlow >= 0 ? colors.success : colors.danger }]}>
                      {f.netFlow >= 0 ? "+" : ""}
                      {formatCurrency(f.netFlow, f.currency)}
                    </Text>
                  </View>
                </View>
  );

  return (
    <View style={[styles.container, { paddingTop: insets.top }]}>
      {/* Dark Header — matches web sidebar aesthetic */}
      <LinearGradient colors={["#0F172A", "#1E293B"]} style={styles.header}>
        <View style={styles.headerRow}>
          <View>
            <Text style={styles.greeting}>Welcome back,</Text>
            <Text style={styles.userName}>
              {user?.companyName || user?.fullName || "Office"}
            </Text>
          </View>
          <View style={styles.headerActions}>
            <TouchableOpacity accessibilityRole="button" accessibilityLabel="Profile"
              style={styles.headerBtn}
              onPress={() => navigation.navigate("Profile")}
            >
              <Ionicons name="person-outline" size={18} color="#FFF" />
            </TouchableOpacity>
            <TouchableOpacity accessibilityRole="button" accessibilityLabel="Log out"
              style={[
                styles.headerBtn,
                { backgroundColor: "rgba(239,68,68,0.2)" },
              ]}
              onPress={logout}
            >
              <Ionicons name="log-out-outline" size={18} color="#FCA5A5" />
            </TouchableOpacity>
          </View>
        </View>
      </LinearGradient>

      <ScrollView
        contentContainerStyle={styles.scroll}
        refreshControl={
          <RefreshControl
            refreshing={refreshing}
            onRefresh={onRefresh}
            tintColor={colors.primary}
          />
        }
        showsVerticalScrollIndicator={false}
      >
        {/* ====== POSITION — home currency first (Nov 2026 redesign) ====== */}
        <Animated.View style={[{ marginBottom: 12 }, makeAnim(0)]}>
          <HeroCard
            eyebrow={`Cash on hand · ${baseCode}`}
            badge={baseCode}
            value={<CountUp value={homeCash} format={(n) => formatCurrency(n, base)} style={styles.heroFigure} />}
            caption={currencyPlural(base)}
            stats={[
              { label: `Banks · ${baseCode}`, value: formatCurrency(homeBank, base) },
              { label: `Mobile money · ${baseCode}`, value: formatCurrency(s?.totalMpesa || 0, base) },
            ]}
          />
        </Animated.View>

        <Animated.View style={[{ marginBottom: 12 }, makeAnim(1)]}>
          <SummaryGrid>
            <SummaryCard
              icon="logo-usd"
              label="Cash · USD"
              value={<CountUp value={s?.cashUSD || 0} format={(n) => formatCurrency(n, Currency.USD)} style={styles.summaryFigure} />}
              caption="US Dollars"
            />
            <SummaryCard
              icon="business-outline"
              label="Banks · USD"
              value={<CountUp value={s?.totalBankUSD || 0} format={(n) => formatCurrency(n, Currency.USD)} style={styles.summaryFigure} />}
              caption="All USD accounts"
            />
            <SummaryCard
              icon="phone-portrait-outline"
              label="Mobile money"
              value={formatCurrency(s?.totalMpesa || 0, base)}
              caption={`${baseCode} wallets`}
              extra={(s?.mobileMoneyByCurrency || [])
                .filter((w) => w.currency !== base && w.amount)
                .map((w) => `+ ${formatCurrency(w.amount, w.currency)}`)}
            />
            <SummaryCard
              tone="value"
              icon="swap-horizontal"
              label="USD buy rate"
              value={s?.currentExchangeRate ? s.currentExchangeRate.buyRate.toFixed(2) : "—"}
              caption={s?.currentExchangeRate ? `${baseCode} per 1 USD · sell ${s.currentExchangeRate.sellRate.toFixed(2)}` : "No rate set yet"}
            />
            {(s?.byCurrency || [])
              .filter((h) => h.currency !== base && h.currency !== Currency.USD && (h.cash || h.bank))
              .map((h) => (
                <SummaryCard
                  key={h.currency}
                  tone="neutral"
                  icon="cash-outline"
                  label={`Cash · ${currencyCode(h.currency)}`}
                  value={formatCurrency(h.cash, h.currency)}
                  caption={h.bank ? `Banks ${formatCurrency(h.bank, h.currency)}` : currencyPlural(h.currency)}
                />
              ))}
          </SummaryGrid>
        </Animated.View>

        {/* ====== TODAY'S TRANSACTIONS — daily activity section (matches web) ====== */}
        <Animated.View style={makeAnim(3)}>
          <View style={[styles.dailySection, shadows.md]}>
            <View style={styles.dailyHeader}>
              <Ionicons name="calendar" size={20} color={colors.primary} />
              <Text style={styles.dailyTitle}>Today's Transactions</Text>
            </View>
            <Text style={styles.dailyDate}>
              {new Date().toLocaleDateString("en-US", {
                weekday: "long",
                year: "numeric",
                month: "long",
                day: "numeric",
              })}
            </Text>

            {/* The bureau's home currency first (UGX in Uganda), even on a quiet day.
                It used to come last, under Kenyan shillings and dollars. */}
            {base > 1 &&
              renderFlow(
                (s?.todayTransactions?.byCurrency || []).find((f) => f.currency === base) ||
                  { currency: base, totalDebit: 0, totalCredit: 0, netFlow: 0 },
              )}

            {/* KES Flow */}
            {showKES && (
            <>
            <Text style={styles.currencyTag}>
              <View style={[styles.tagDot, { backgroundColor: "#10B981" }]} />{" "}
              Kenyan Shillings
            </Text>
            <View style={styles.flowRow}>
              <View
                style={[
                  styles.flowCard,
                  { backgroundColor: "rgba(57,217,176,0.12)", borderColor: "rgba(57,217,176,0.32)" },
                ]}
              >
                <View style={styles.flowCardHead}>
                  <Ionicons
                    name="arrow-down-circle"
                    size={16}
                    color={colors.success}
                  />
                  <Text style={[styles.flowLabel, { color: colors.success }]}>
                    MONEY IN
                  </Text>
                </View>
                <Text style={[styles.flowValue, { color: colors.success }]}>
                  {formatCurrency(s?.todayTransactions?.totalDebitKES || 0)}
                </Text>
              </View>
              <View
                style={[
                  styles.flowCard,
                  { backgroundColor: "rgba(255,107,129,0.12)", borderColor: "rgba(255,107,129,0.32)" },
                ]}
              >
                <View style={styles.flowCardHead}>
                  <Ionicons name="arrow-up-circle" size={16} color={colors.danger} />
                  <Text style={[styles.flowLabel, { color: colors.danger }]}>
                    MONEY OUT
                  </Text>
                </View>
                <Text style={[styles.flowValue, { color: colors.danger }]}>
                  {formatCurrency(s?.todayTransactions?.totalCreditKES || 0)}
                </Text>
              </View>
            </View>
            {/* KES Net */}
            {(() => {
              const net =
                (s?.todayTransactions?.totalDebitKES || 0) -
                (s?.todayTransactions?.totalCreditKES || 0);
              return (
                <View
                  style={[
                    styles.netRow,
                    net >= 0
                      ? { backgroundColor: "rgba(57,217,176,0.12)", borderColor: "rgba(57,217,176,0.32)" }
                      : { backgroundColor: "rgba(255,107,129,0.12)", borderColor: "rgba(255,107,129,0.32)" },
                  ]}
                >
                  <Text style={styles.netLabel}>Net Flow (KES)</Text>
                  <Text
                    style={[
                      styles.netValue,
                      { color: net >= 0 ? colors.success : colors.danger },
                    ]}
                  >
                    {net >= 0 ? "+" : ""}
                    {formatCurrency(net)}
                  </Text>
                </View>
              );
            })()}
            </>
            )}

            {/* USD Flow */}
            {showUSD && (
            <>
            <Text style={[styles.currencyTag, { marginTop: spacing.lg }]}>
              <View style={[styles.tagDot, { backgroundColor: "#3B82F6" }]} />{" "}
              US Dollars
            </Text>
            <View style={styles.flowRow}>
              <View
                style={[
                  styles.flowCard,
                  { backgroundColor: "rgba(91,156,255,0.12)", borderColor: "rgba(91,156,255,0.32)" },
                ]}
              >
                <View style={styles.flowCardHead}>
                  <Ionicons
                    name="arrow-down-circle"
                    size={16}
                    color={colors.primaryLight}
                  />
                  <Text style={[styles.flowLabel, { color: colors.primaryLight }]}>
                    MONEY IN
                  </Text>
                </View>
                <Text style={[styles.flowValue, { color: colors.primaryLight }]}>
                  {formatCurrency(
                    s?.todayTransactions?.totalDebitUSD || 0,
                    Currency.USD,
                  )}
                </Text>
              </View>
              <View
                style={[
                  styles.flowCard,
                  { backgroundColor: "rgba(246,180,94,0.12)", borderColor: "rgba(246,180,94,0.32)" },
                ]}
              >
                <View style={styles.flowCardHead}>
                  <Ionicons name="arrow-up-circle" size={16} color="#EA580C" />
                  <Text style={[styles.flowLabel, { color: colors.warning }]}>
                    MONEY OUT
                  </Text>
                </View>
                <Text style={[styles.flowValue, { color: colors.warning }]}>
                  {formatCurrency(
                    s?.todayTransactions?.totalCreditUSD || 0,
                    Currency.USD,
                  )}
                </Text>
              </View>
            </View>
            {/* USD Net */}
            {(() => {
              const net =
                (s?.todayTransactions?.totalDebitUSD || 0) -
                (s?.todayTransactions?.totalCreditUSD || 0);
              return (
                <View
                  style={[
                    styles.netRow,
                    net >= 0
                      ? { backgroundColor: "rgba(91,156,255,0.12)", borderColor: "rgba(91,156,255,0.32)" }
                      : { backgroundColor: "rgba(246,180,94,0.12)", borderColor: "rgba(246,180,94,0.32)" },
                  ]}
                >
                  <Text style={styles.netLabel}>Net Flow (USD)</Text>
                  <Text
                    style={[
                      styles.netValue,
                      { color: net >= 0 ? colors.primaryLight : colors.warning },
                    ]}
                  >
                    {net >= 0 ? "+" : ""}
                    {formatCurrency(net, Currency.USD)}
                  </Text>
                </View>
              );
            })()}
            </>
            )}

            {/* UGX / EUR / ... flows — any other currency with activity today (home shown first, above) */}
            {(s?.todayTransactions?.byCurrency || [])
              .filter((f) => f.currency > 1 && f.currency !== base && (f.totalDebit || f.totalCredit))
              .map((f) => renderFlow(f))}
          </View>
        </Animated.View>

        {/* ====== QUICK STATS ROW ====== */}
        <Animated.View style={makeAnim(4)}>
          <View style={[styles.quickStatsRow, shadows.sm]}>
            <View style={styles.quickStat}>
              <Text style={styles.quickStatValue}>
                {s?.currentExchangeRate
                  ? s.currentExchangeRate.sellRate.toFixed(1)
                  : "—"}
              </Text>
              <Text style={styles.quickStatLabel}>Sell Rate</Text>
            </View>
            <View style={[styles.quickStatDivider]} />
            <View style={styles.quickStat}>
              <Text style={styles.quickStatValue}>
                {s?.todayTransactions?.totalCount || 0}
              </Text>
              <Text style={styles.quickStatLabel}>Today Txns</Text>
            </View>
            <View style={[styles.quickStatDivider]} />
            <View style={styles.quickStat}>
              <Text style={styles.quickStatValue}>{transactions.length}</Text>
              <Text style={styles.quickStatLabel}>Recent</Text>
            </View>
          </View>
        </Animated.View>

        {/* ====== RECENT TRANSACTIONS ====== */}
        <Animated.View style={makeAnim(5)}>
          <SectionHeader
            title={showingToday ? `Today's Transactions (${transactions.length})` : "Recent Transactions"}
            action="View All"
            onAction={() => navigation.navigate("Transactions")}
          />
          {!showingToday && transactions.length > 0 && (
            <Text style={{ color: colors.textTertiary, fontSize: 12, marginTop: -4, marginBottom: 8 }}>
              Nothing posted today yet. The latest postings:
            </Text>
          )}
        </Animated.View>

        {transactions.slice(0, listLimit).map((txn, i) => (
          <Animated.View key={txn.id} style={makeAnim(Math.min(6 + i, 9))}>
            <TransactionRow
              type={
                txn.transactionType === TransactionType.Credit
                  ? "Credit"
                  : "Debit"
              }
              description={txn.description}
              amount={formatCurrency(txn.amount, txn.currency)}
              date={formatDateTime(txn.transactionDate || txn.createdAt)}
              // Green/+ when the SOURCE account gains: a till on Debit, a client on Credit
              // (it was "every Credit is green", so cash paid out showed as money in).
              isCredit={
                txn.sourceAccountType === 3
                  ? txn.transactionType === TransactionType.Credit
                  : txn.transactionType === TransactionType.Debit
              }
            />
          </Animated.View>
        ))}
        {transactions.length > listLimit && (
          <TouchableOpacity
            accessibilityRole="button"
            onPress={() => setListLimit((n) => n + 20)}
            style={{ alignItems: "center", paddingVertical: 12 }}
          >
            <Text style={{ color: colors.primary, fontWeight: "600" }}>
              Show {Math.min(20, transactions.length - listLimit)} more of today's ({transactions.length - listLimit} left)
            </Text>
          </TouchableOpacity>
        )}
        <View style={{ height: 100 }} />
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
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
