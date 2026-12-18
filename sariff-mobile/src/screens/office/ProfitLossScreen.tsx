import React, { useCallback, useEffect, useRef, useState } from 'react';
import { View, Text, StyleSheet, ScrollView, RefreshControl, TouchableOpacity, ActivityIndicator } from 'react-native';
import { Ionicons } from '@expo/vector-icons';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useNavigation } from '@react-navigation/native';
import * as api from '../../services/api';
import { formatCurrency } from '../../types';
import { colors, spacing, borderRadius, fontSize, fontWeight, shadows } from '../../theme';
import { localDate } from '../../utils/dates';

/**
 * Profit & loss and the trial balance on the phone (owner, 18 Dec 2026: "Profit and loss, trial
 * balance should be implemented for mobile app also"). Managers only, like the web: the server
 * refuses a cashier. The figures are the server's, the same ones the web shows.
 */

type Range = 'today' | 'month' | 'lastmonth' | 'year';
const RANGES: { id: Range; label: string }[] = [
  { id: 'today', label: 'Today' },
  { id: 'month', label: 'This month' },
  { id: 'lastmonth', label: 'Last month' },
  { id: 'year', label: 'This year' },
];

/** Bureau-local first and last day of a range (YYYY-MM-DD). */
export function rangeDates(range: Range, now: Date = new Date()): { from: string; to: string } {
  const today = localDate(now);
  if (range === 'today') return { from: today, to: today };
  if (range === 'month') return { from: today.slice(0, 8) + '01', to: today };
  if (range === 'year') return { from: today.slice(0, 5) + '01-01', to: today };
  const lastDay = new Date(now.getFullYear(), now.getMonth(), 0);   // day 0 = the last day of last month
  return { from: localDate(new Date(lastDay.getFullYear(), lastDay.getMonth(), 1)), to: localDate(lastDay) };
}

export default function ProfitLossScreen() {
  const insets = useSafeAreaInsets();
  const navigation = useNavigation();
  const [range, setRange] = useState<Range>('month');
  const [pl, setPl] = useState<any>(null);
  const [tb, setTb] = useState<any>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [openCurrency, setOpenCurrency] = useState<number | null>(null);
  const seq = useRef(0);   // only the latest request may fill the screen

  const load = useCallback(async () => {
    const mine = ++seq.current;
    setLoading(true); setFailed(null);
    const { from, to } = rangeDates(range);
    try {
      // The trial balance at the end of the range: last month's is at its last day (TB3).
      const [p, t] = await Promise.all([api.getProfitLossStatement(from, to), api.getTrialBalance(to < localDate(new Date()) ? to : undefined)]);
      if (mine !== seq.current) return;
      if (p.success && p.data) setPl(p.data); else { setPl(null); setFailed(p.message || "Couldn't load the profit and loss."); }
      if (t.success && t.data) setTb(t.data); else setTb(null);
    } catch {
      if (mine === seq.current) setFailed("Couldn't load the profit and loss.");
    } finally {
      if (mine === seq.current) { setLoading(false); setRefreshing(false); }
    }
  }, [range]);

  useEffect(() => { load(); }, [load]);

  const home = pl?.homeCurrency ?? tb?.homeCurrency ?? 0;
  const money = (n: number | null | undefined, cur: number = home) => formatCurrency(n ?? 0, cur);

  const Row = ({ label, amount, strong, sub, color }: { label: string; amount: number; strong?: boolean; sub?: string; color?: string }) => (
    <View style={styles.row} accessible accessibilityLabel={`${label}: ${money(amount)}`}>
      <View style={{ flex: 1 }}>
        <Text style={[styles.rowLabel, strong && styles.strong]}>{label}</Text>
        {!!sub && <Text style={styles.sub}>{sub}</Text>}
      </View>
      <Text style={[styles.amount, strong && styles.strong, color ? { color } : null]}>{money(amount)}</Text>
    </View>
  );
  const Lines = ({ items }: { items: { name: string; amount: number; count: number }[] }) => (
    <>{(items || []).map((l, i) => (
      <Row key={i} label={`   ${l.name}`} amount={l.amount} sub={l.count ? `${l.count} ${l.count === 1 ? 'entry' : 'entries'}` : undefined} />
    ))}</>
  );
  const signColor = (n: number) => (n < 0 ? colors.danger : colors.success);

  return (
    <View style={[styles.container, { paddingTop: insets.top }]}>
      <View style={styles.header}>
        <TouchableOpacity accessibilityRole="button" accessibilityLabel="Back" onPress={() => navigation.goBack()} style={styles.back}>
          <Ionicons name="chevron-back" size={24} color={colors.text} />
        </TouchableOpacity>
        <Text style={styles.title} accessibilityRole="header">Profit & loss</Text>
        {loading && <ActivityIndicator color={colors.primary} />}
      </View>

      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.chips}>
        {RANGES.map((r) => (
          <TouchableOpacity key={r.id} accessibilityRole="button" accessibilityState={{ selected: range === r.id }}
            onPress={() => setRange(r.id)} style={[styles.chip, range === r.id && styles.chipOn]}>
            <Text style={[styles.chipText, range === r.id && styles.chipTextOn]}>{r.label}</Text>
          </TouchableOpacity>
        ))}
      </ScrollView>

      <ScrollView refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => { setRefreshing(true); load(); }} />}
        contentContainerStyle={{ paddingHorizontal: spacing.lg, paddingBottom: 100 }}>
        {failed && (
          <TouchableOpacity accessibilityRole="button" onPress={load} style={[styles.card, { borderColor: colors.danger, borderWidth: 1 }]}>
            <Text style={{ color: colors.danger }}>{failed} Tap to try again.</Text>
          </TouchableOpacity>
        )}
        {!pl && !failed && <ActivityIndicator color={colors.primary} style={{ marginTop: spacing.xl }} />}

        {pl && (<>
          <Text style={styles.period}>{pl.from} to {pl.to}</Text>

          {/* The statement */}
          <View style={[styles.card, shadows.sm]}>
            <Text style={styles.section}>Revenue</Text>
            <Row label="Exchange profit" amount={pl.totalExchangeProfit} />
            <Lines items={pl.exchangeProfit} />
            {(pl.totalCurrencySpread !== 0 || (pl.currencySpread || []).length > 0) && (<>
              <Row label="Currency spread" amount={pl.totalCurrencySpread} sub="Conversions between client and account currencies" />
              <Lines items={pl.currencySpread} />
            </>)}
            <Row label="Other income" amount={pl.totalOtherIncome} />
            <Lines items={pl.otherIncome} />
            <Row label="Total revenue" amount={pl.totalRevenue} strong />

            <Text style={[styles.section, { marginTop: spacing.lg }]}>Expenses</Text>
            <Lines items={pl.expenses} />
            <Row label="Total expenses" amount={pl.totalExpenses} strong />

            <View style={styles.divider} />
            <Row label="Operating profit" amount={pl.operatingProfit} strong color={signColor(pl.operatingProfit)} />
            {pl.revaluation?.available && pl.revaluation.periodChange != null && (
              <Row label="Revaluation of foreign stock" amount={pl.revaluation.periodChange} sub="Change in what the float's foreign money is worth at the mid rate" />
            )}
            {pl.profitIncludingRevaluation != null && (
              <Row label="Profit including revaluation" amount={pl.profitIncludingRevaluation} strong color={signColor(pl.profitIncludingRevaluation)} />
            )}
            {pl.revaluation && !pl.revaluation.available && !!pl.revaluation.reason && <Text style={styles.sub}>{pl.revaluation.reason}</Text>}
          </View>

          {/* Net worth check: the change in what the bureau is worth, explained */}
          {pl.netWorth && (
            <View style={[styles.card, shadows.sm]}>
              <Text style={styles.section}>Net worth check</Text>
              {pl.netWorth.available ? (<>
                <Row label="Net worth at the start" amount={pl.netWorth.opening} />
                <Row label="Net worth at the end" amount={pl.netWorth.closing} />
                <Row label="Change" amount={pl.netWorth.change} strong />
                <Row label="   Operating profit" amount={pl.netWorth.operatingProfit} />
                <Row label="   Revaluation" amount={pl.netWorth.revaluation} />
                {pl.netWorth.openingBalances !== 0 && <Row label="   Opening balances" amount={pl.netWorth.openingBalances} />}
                {!!pl.netWorth.corrections && <Row label="   Corrections" amount={pl.netWorth.corrections} />}
                <Row label="Not explained" amount={pl.netWorth.difference} strong color={pl.netWorth.ok ? colors.success : colors.danger} />
                <Status ok={pl.netWorth.ok} text={pl.netWorth.message} />
              </>) : <Text style={styles.sub}>{pl.netWorth.reason}</Text>}
            </View>
          )}

          {/* Profit check: the float's unsettled profit against its trades */}
          {pl.check && (
            <View style={[styles.card, shadows.sm]}>
              <Text style={styles.section}>Profit check</Text>
              <Status ok={pl.check.ok} text={pl.check.message} />
            </View>
          )}

          {(pl.notes || []).length > 0 && (
            <View style={[styles.card, shadows.sm]}>
              <Text style={styles.section}>Notes</Text>
              {pl.notes.map((n: string, i: number) => <Text key={i} style={styles.note}>• {n}</Text>)}
            </View>
          )}
        </>)}

        {/* Trial balance: debits equal credits in every currency, every account against its postings */}
        {tb && (
          <View style={[styles.card, shadows.sm]}>
            <Text style={styles.section}>Trial balance</Text>
            <Text style={styles.sub}>At the end of {String(tb.asOf || '').slice(0, 10) || 'today'}. Each account's balance, debit or credit: in each currency debits must equal credits, and in {tb.home ? 'the home currency' : 'each currency'} nothing may be unexplained.</Text>
            <Status ok={tb.ok} text={tb.ok ? 'Balanced. Debits equal credits in every currency, and every check passed.' : 'Not balanced'} />
            {!tb.ok && (tb.problems || []).map((p: string, i: number) => <Text key={i} style={[styles.note, { color: colors.danger }]}>• {p}</Text>)}
            {(tb.checks || []).map((c: any) => (
              <View key={c.name} style={styles.check} accessible accessibilityLabel={`${c.name}: ${c.ok == null ? 'not run' : c.ok ? 'passed' : 'failed'}. ${c.detail}`}>
                <Ionicons name={c.ok == null ? 'ellipse-outline' : c.ok ? 'checkmark-circle' : 'close-circle'} size={16}
                  color={c.ok == null ? colors.textTertiary : c.ok ? colors.success : colors.danger} />
                <View style={{ flex: 1 }}>
                  <Text style={styles.rowLabel}>{c.name}</Text>
                  <Text style={styles.sub}>{c.detail}</Text>
                </View>
              </View>
            ))}
            {tb.home?.available && (
              <View style={styles.tbCurrency}>
                <Text style={styles.strong}>In the home currency, at the valuation rate</Text>
                {(tb.home.lines || []).map((l: any) => (
                  <View key={l.name} style={styles.row}>
                    <Text style={[styles.rowLabel, { flex: 1 }, l.name === 'Not explained' && { color: colors.danger, fontWeight: fontWeight.bold }]}>{l.name}</Text>
                    <Text style={styles.amount}>{l.debit ? `Dr ${money(l.debit)}` : `Cr ${money(l.credit)}`}</Text>
                  </View>
                ))}
                <Text style={[styles.strong, { color: tb.home.ok ? colors.success : colors.danger, marginTop: 4 }]}>
                  {tb.home.ok ? 'Nothing unexplained' : `${money(tb.home.notExplained)} not explained`}
                </Text>
              </View>
            )}
            {(tb.currencies || []).map((c: any) => {
              const open = openCurrency === c.currency;
              return (
                <View key={c.currency} style={styles.tbCurrency}>
                  <TouchableOpacity accessibilityRole="button" accessibilityState={{ expanded: open }}
                    accessibilityLabel={`${c.code}: debits ${money(c.totalDebit, c.currency)}, credits ${money(c.totalCredit, c.currency)}, difference ${money(c.difference, c.currency)}. ${open ? 'Hide' : 'Show'} accounts`}
                    onPress={() => setOpenCurrency(open ? null : c.currency)} style={styles.tbHead}>
                    <View style={{ flex: 1 }}>
                      <Text style={styles.strong}>{c.code}</Text>
                      <Text style={styles.sub}>Debits {money(c.totalDebit, c.currency)} · Credits {money(c.totalCredit, c.currency)}</Text>
                    </View>
                    <Text style={[styles.strong, { color: c.ok ? colors.success : colors.danger }]}>
                      {c.ok ? 'Difference 0' : `Difference ${money(c.difference, c.currency)}`}
                    </Text>
                    <Ionicons name={open ? 'chevron-up' : 'chevron-down'} size={18} color={colors.textTertiary} />
                  </TouchableOpacity>
                  {open && (c.lines || []).map((l: any, i: number) => {
                    const off = l.mismatch != null && Math.abs(l.mismatch) >= 0.01;
                    return (
                      <View key={i} style={[styles.tbLine, off && { backgroundColor: colors.dangerLight }]}>
                        <Text style={styles.rowLabel}>{l.name}{l.count ? ` (${l.count})` : ''}{l.group !== l.name ? `  ·  ${l.group}` : ''}</Text>
                        <Text style={styles.sub}>{l.debit ? `Dr ${money(l.debit, c.currency)}` : `Cr ${money(l.credit, c.currency)}`}{l.held != null ? ` · holds ${money(l.held, c.currency)}` : ''}</Text>
                        {off && <Text style={[styles.sub, { color: colors.danger }]}>Not explained: {money(l.mismatch, c.currency)}</Text>}
                      </View>
                    );
                  })}
                </View>
              );
            })}
          </View>
        )}
      </ScrollView>
    </View>
  );
}

function Status({ ok, text }: { ok: boolean; text: string }) {
  return (
    <View accessibilityRole={ok ? 'text' : 'alert'} style={[styles.status, { backgroundColor: ok ? colors.successLight : colors.dangerLight }]}>
      <Ionicons name={ok ? 'checkmark-circle' : 'alert-circle'} size={18} color={ok ? colors.success : colors.danger} />
      <Text style={[styles.statusText, { color: ok ? colors.success : colors.danger }]}>{text}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.background },
  header: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm, paddingHorizontal: spacing.lg, paddingVertical: spacing.md },
  back: { padding: spacing.xs, minWidth: 44, minHeight: 44, justifyContent: 'center' },
  title: { flex: 1, fontSize: fontSize.xl, fontWeight: fontWeight.extrabold, color: colors.text },
  chips: { paddingHorizontal: spacing.lg, gap: spacing.xs, paddingBottom: spacing.md },
  chip: { paddingHorizontal: spacing.md, minHeight: 40, justifyContent: 'center', borderRadius: 999, borderWidth: 1, borderColor: colors.border },
  chipOn: { backgroundColor: colors.primary, borderColor: colors.primary },
  chipText: { color: colors.text, fontSize: fontSize.sm, fontWeight: fontWeight.semibold },
  chipTextOn: { color: colors.textInverse },
  period: { color: colors.textSecondary, fontSize: fontSize.sm, marginBottom: spacing.sm },
  card: { backgroundColor: colors.surface, borderRadius: borderRadius.lg, padding: spacing.lg, marginBottom: spacing.md },
  section: { fontSize: fontSize.md, fontWeight: fontWeight.bold, color: colors.text, marginBottom: spacing.sm },
  row: { flexDirection: 'row', alignItems: 'flex-start', gap: spacing.sm, paddingVertical: 6 },
  rowLabel: { color: colors.text, fontSize: fontSize.sm },
  amount: { color: colors.text, fontSize: fontSize.sm, fontVariant: ['tabular-nums'], textAlign: 'right' },
  strong: { fontWeight: fontWeight.bold, color: colors.text, fontSize: fontSize.md },
  sub: { color: colors.textSecondary, fontSize: fontSize.xs, marginTop: 2 },
  divider: { height: 1, backgroundColor: colors.border, marginVertical: spacing.sm },
  note: { color: colors.textSecondary, fontSize: fontSize.sm, marginTop: 4 },
  status: { flexDirection: 'row', alignItems: 'flex-start', gap: spacing.sm, padding: spacing.md, borderRadius: borderRadius.md, marginTop: spacing.sm },
  statusText: { flex: 1, fontSize: fontSize.sm, fontWeight: fontWeight.semibold },
  tbCurrency: { marginTop: spacing.md, borderTopWidth: 1, borderColor: colors.border, paddingTop: spacing.sm },
  tbHead: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm, minHeight: 44 },
  check: { flexDirection: 'row', alignItems: 'flex-start', gap: spacing.sm, marginTop: spacing.sm },
  tbLine: { paddingVertical: spacing.sm, paddingHorizontal: spacing.sm, borderRadius: borderRadius.sm, marginTop: 2 },
});
