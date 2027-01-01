import React, { useCallback, useEffect, useState } from 'react';
import { View, Text, StyleSheet, ScrollView, TouchableOpacity, Modal, TextInput, Alert, ActivityIndicator, RefreshControl, Switch } from 'react-native';
import { Ionicons } from '@expo/vector-icons';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useNavigation } from '@react-navigation/native';
import Toast from 'react-native-toast-message';
import * as api from '../../services/api';
import type { OfficeAlertPageDto, StaffAuditPageDto, StaffMemberDto, StaffOverviewDto } from '../../services/api';
import { colors, spacing, borderRadius, fontSize, fontWeight, shadows } from '../../theme';

const when = (s?: string | null) =>
  s ? new Date(s).toLocaleString('en-GB', { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' }) : 'Never';
const ACTION: Record<string, string> = { Create: 'Created', Update: 'Changed', Delete: 'Deleted or reversed', SignIn: 'Signed in' };
// The server's record names in words, the same as the web's audit.
const KIND: Record<string, string> = {
  Transaction: 'Posting', ExchangeTransaction: 'Exchange', ExchangeRate: 'Rate', Expense: 'Expense', User: 'Client',
  StaffMember: 'Cashier', Company: 'Bureau settings', MpesaAgent: 'Mobile money', BankAccount: 'Bank account',
  CashAccount: 'Cash account', IncomeAccount: 'Income account',
};

/** The manager's phone page: cashiers (each with their own login), seats, the rate lock, and who did what. */
export default function StaffScreen() {
  const insets = useSafeAreaInsets();
  const navigation = useNavigation<any>();
  const [data, setData] = useState<StaffOverviewDto | null>(null);
  const [locked, setLocked] = useState(false);
  const [failed, setFailed] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [editing, setEditing] = useState<StaffMemberDto | 'new' | null>(null);

  const load = useCallback(async () => {
    try {
      const [o, me] = await Promise.all([api.getStaff(), api.getStaffMe()]);
      if (!o.success || !o.data) throw new Error(o.message);
      setData(o.data); setLocked(!!me.data?.rateLocked); setFailed(false);
    } catch { setFailed(true); }
  }, []);
  useEffect(() => { load(); }, [load]);
  const onRefresh = async () => { setRefreshing(true); await load(); setRefreshing(false); };

  const free = data ? Math.max(0, data.seats - data.active) : 0;

  // Switching off signs the cashier out at once, so it asks first; switching on doesn't.
  const toggle = (c: StaffMemberDto) => {
    if (!c.isActive) { void setActive(c); return; }
    Alert.alert(`Switch off ${c.fullName}?`, "They are signed out now and can't sign in until you switch them back on.", [
      { text: 'Cancel', style: 'cancel' },
      { text: 'Switch off', style: 'destructive', onPress: () => { void setActive(c); } },
    ]);
  };
  const setActive = async (c: StaffMemberDto) => {
    const r = await api.updateStaff(c.id, { isActive: !c.isActive });
    if (r.success) { Toast.show({ type: 'success', text1: `${c.fullName} switched ${c.isActive ? 'off' : 'on'}`, text2: c.isActive ? 'Signed out now' : undefined }); load(); }
    else Toast.show({ type: 'error', text1: 'Not changed', text2: r.message });
  };
  const remove = (c: StaffMemberDto) => Alert.alert(`Remove ${c.fullName}?`, 'Their name stays on everything they did.', [
    { text: 'Cancel', style: 'cancel' },
    { text: 'Remove', style: 'destructive', onPress: async () => {
      const r = await api.deleteStaff(c.id);
      if (r.success) { Toast.show({ type: 'success', text1: `${c.fullName} removed` }); load(); }
      else Toast.show({ type: 'error', text1: 'Not removed', text2: r.message });
    } },
  ]);
  const flipLock = async () => {
    const r = await api.setRateLock(!locked);
    if (r.success) { setLocked(!locked); Toast.show({ type: 'success', text1: !locked ? 'Rate locked' : 'Rate unlocked' }); }
    else Toast.show({ type: 'error', text1: 'Not changed', text2: r.message });
  };

  return (
    <View style={[styles.container, { paddingTop: insets.top }]}>
      <View style={styles.header}>
        <TouchableOpacity accessibilityRole="button" accessibilityLabel="Back" onPress={() => navigation.goBack()} style={{ padding: spacing.xs }}>
          <Ionicons name="chevron-back" size={24} color={colors.text} />
        </TouchableOpacity>
        <Text style={styles.title}>Cashiers & audit</Text>
        <TouchableOpacity accessibilityRole="button" accessibilityLabel="Add cashier" disabled={!data || free === 0}
          onPress={() => setEditing('new')} style={[styles.addBtn, (!data || free === 0) && { opacity: 0.5 }]}>
          <Ionicons name="add" size={18} color={colors.textInverse} /><Text style={styles.addText}>Add</Text>
        </TouchableOpacity>
      </View>

      <ScrollView refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} />} contentContainerStyle={{ paddingHorizontal: spacing.lg, paddingBottom: 100 }}>
        {failed ? (
          <TouchableOpacity onPress={load}><Text style={{ color: colors.danger }}>Couldn't load the cashiers. Tap to try again.</Text></TouchableOpacity>
        ) : !data ? (
          <ActivityIndicator color={colors.primary} style={{ marginTop: spacing.xl }} />
        ) : (
          <>
            <View style={[styles.card, shadows.sm]}>
              <Text style={styles.big}>{data.active} of {data.seats} seats in use</Text>
              <Text style={styles.muted}>
                {data.seats === 0 ? 'Ask Sarif to add cashier seats.' : free === 0 ? 'All in use. Ask Sarif for another seat.' : `${free} free`} · most at once this month: {data.peakThisMonth}
              </Text>
              <View style={styles.lockRow}>
                <View style={{ flex: 1 }}>
                  <Text style={styles.label}>Lock today's rate</Text>
                  <Text style={styles.muted}>When off, cashiers can set it. A move over 2% alerts you.</Text>
                </View>
                <Switch accessibilityLabel="Lock today's rate" value={locked} onValueChange={flipLock} />
              </View>
            </View>

            <StaffAlertsList />

            <Text style={styles.section}>Cashiers</Text>
            {data.cashiers.length === 0 && <Text style={styles.muted}>No cashiers yet.{data.seats > 0 ? ' Add one: they get their own login.' : ''}</Text>}
            {data.cashiers.map((c) => (
              <View key={c.id} style={[styles.card, shadows.sm]}>
                <Text style={styles.label}>{c.fullName}{!c.isActive ? '  · switched off' : ''}</Text>
                <Text style={styles.muted}>{c.phoneNumber} · last signed in {when(c.lastLoginAt)}</Text>
                <View style={styles.actions}>
                  <TouchableOpacity accessibilityRole="button" accessibilityLabel={`Edit ${c.fullName}`} onPress={() => setEditing(c)} style={styles.action}><Text style={styles.actionText}>Edit</Text></TouchableOpacity>
                  <TouchableOpacity accessibilityRole="button" accessibilityLabel={`${c.isActive ? 'Switch off' : 'Switch on'} ${c.fullName}`}
                    disabled={!c.isActive && free === 0} onPress={() => toggle(c)} style={[styles.action, !c.isActive && free === 0 && { opacity: 0.5 }]}>
                    <Text style={styles.actionText}>{c.isActive ? 'Switch off' : 'Switch on'}</Text>
                  </TouchableOpacity>
                  <TouchableOpacity accessibilityRole="button" accessibilityLabel={`Remove ${c.fullName}`} onPress={() => remove(c)} style={styles.action}><Text style={[styles.actionText, { color: colors.danger }]}>Remove</Text></TouchableOpacity>
                </View>
              </View>
            ))}

            <StaffAuditList key={data.cashiers.map((c) => `${c.id}${c.isActive}`).join()} />
          </>
        )}
      </ScrollView>

      {editing && <CashierForm cashier={editing === 'new' ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); load(); }} />}
    </View>
  );
}

/** Add a cashier, or change their name, phone or password. */
export function CashierForm({ cashier, onClose, onSaved }: { cashier: StaffMemberDto | null; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(cashier?.fullName ?? '');
  const [phone, setPhone] = useState(cashier?.phoneNumber ?? '');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const isNew = !cashier;
  const ok = name.trim().length >= 2 && /^\+?\d[\d\s]{7,}$/.test(phone.trim()) && (isNew ? password.length >= 8 : password === '' || password.length >= 8);

  const save = async () => {
    if (!ok) return;
    setBusy(true);
    const r = isNew
      ? await api.createStaff({ fullName: name.trim(), phoneNumber: phone.trim(), password })
      : await api.updateStaff(cashier!.id, {
          fullName: name.trim() !== cashier!.fullName ? name.trim() : undefined,
          phoneNumber: phone.trim() !== cashier!.phoneNumber ? phone.trim() : undefined,
          newPassword: password || undefined,
        });
    setBusy(false);
    if (r.success) { Toast.show({ type: 'success', text1: isNew ? `${name.trim()} added` : 'Cashier updated' }); onSaved(); }
    else Toast.show({ type: 'error', text1: 'Not saved', text2: r.message });
  };

  return (
    <Modal visible transparent animationType="slide" onRequestClose={onClose}>
      <View style={styles.overlay}>
        <View style={styles.sheet}>
          <Text style={styles.big}>{isNew ? 'Add cashier' : `Edit ${cashier!.fullName}`}</Text>
          <TextInput accessibilityLabel="Full name" placeholder="Full name" placeholderTextColor={colors.textTertiary} value={name} onChangeText={setName} style={styles.input} maxLength={100} />
          <TextInput accessibilityLabel="Their own phone" placeholder="Their own phone, e.g. +2547…" placeholderTextColor={colors.textTertiary} value={phone} onChangeText={setPhone} keyboardType="phone-pad" style={styles.input} />
          <TextInput accessibilityLabel={isNew ? 'Password' : 'New password'} placeholder={isNew ? 'Password (at least 8)' : 'New password (empty keeps it)'} placeholderTextColor={colors.textTertiary}
            value={password} onChangeText={setPassword} secureTextEntry style={styles.input} />
          <Text style={styles.muted}>Give the password to them yourself. A new password signs them out.</Text>
          <View style={[styles.actions, { justifyContent: 'flex-end', marginTop: spacing.lg }]}>
            <TouchableOpacity accessibilityRole="button" onPress={onClose} style={styles.action}><Text style={styles.actionText}>Cancel</Text></TouchableOpacity>
            <TouchableOpacity accessibilityRole="button" accessibilityLabel={isNew ? 'Add' : 'Save'} disabled={!ok || busy} onPress={save} style={[styles.addBtn, (!ok || busy) && { opacity: 0.5 }]}>
              {busy ? <ActivityIndicator color={colors.textInverse} size="small" /> : <Text style={styles.addText}>{isNew ? 'Add' : 'Save'}</Text>}
            </TouchableOpacity>
          </View>
        </View>
      </View>
    </Modal>
  );
}

/** Who did what, newest first, with a person filter. */
export function StaffAuditList() {
  const [who, setWho] = useState<string>('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<StaffAuditPageDto | null>(null);
  const [failed, setFailed] = useState(false);

  const load = useCallback(async () => {
    setFailed(false);
    try {
      const r = await api.getStaffAudit({ userId: who || undefined, page, pageSize: 30 });
      if (r.success && r.data) setData(r.data); else setFailed(true);
    } catch { setFailed(true); }
  }, [who, page]);
  useEffect(() => { load(); }, [load]);
  const pages = data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1;

  return (
    <View>
      <Text style={styles.section}>Audit: who did what</Text>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} style={{ marginBottom: spacing.sm }}>
        {[{ id: '', name: 'Everyone', role: '' }, ...(data?.people || [])].map((p) => (
          <TouchableOpacity key={p.id || 'all'} accessibilityRole="button" accessibilityLabel={`Show ${p.name}`}
            onPress={() => { setWho(p.id); setPage(1); }} style={[styles.chip, who === p.id && styles.chipOn]}>
            <Text style={[styles.chipText, who === p.id && { color: colors.textInverse }]}>{p.name}</Text>
          </TouchableOpacity>
        ))}
      </ScrollView>
      {failed ? (
        <TouchableOpacity onPress={load}><Text style={{ color: colors.danger }}>Couldn't load the audit. Tap to try again.</Text></TouchableOpacity>
      ) : !data ? (
        <ActivityIndicator color={colors.primary} />
      ) : data.items.length === 0 ? (
        <Text style={styles.muted}>Nothing yet.</Text>
      ) : (
        <>
          {data.items.map((i, n) => (
            <View key={`${i.at}-${n}`} style={styles.auditRow}>
              <Text style={styles.label}>{i.who} <Text style={[styles.muted, i.whoRole === 'Cashier' && { color: colors.warning }]}>{i.whoRole}</Text></Text>
              <Text style={styles.auditWhat}>{ACTION[i.action] ?? i.action}{i.entityType !== 'SignIn' ? ` · ${KIND[i.entityType] ?? i.entityType}` : ''}{i.details ? `: ${i.details}` : ''}</Text>
              <Text style={styles.muted}>{when(i.at)}</Text>
            </View>
          ))}
          <View style={[styles.actions, { justifyContent: 'space-between', marginTop: spacing.sm }]}>
            <TouchableOpacity accessibilityRole="button" disabled={page <= 1} onPress={() => setPage((p) => p - 1)} style={[styles.action, page <= 1 && { opacity: 0.4 }]}><Text style={styles.actionText}>Newer</Text></TouchableOpacity>
            <Text style={styles.muted}>Page {page} of {pages}</Text>
            <TouchableOpacity accessibilityRole="button" disabled={page >= pages} onPress={() => setPage((p) => p + 1)} style={[styles.action, page >= pages && { opacity: 0.4 }]}><Text style={styles.actionText}>Older</Text></TouchableOpacity>
          </View>
        </>
      )}
    </View>
  );
}

/**
 * The manager's alerts: big rate moves, reversals and voided exchanges by cashiers. They also come
 * as a push to this phone. No SMS (owner, 30 Nov: cost).
 */
export function StaffAlertsList() {
  const [data, setData] = useState<OfficeAlertPageDto | null>(null);
  const [failed, setFailed] = useState(false);
  const load = useCallback(async () => {
    setFailed(false);
    try {
      const r = await api.getStaffAlerts(1, 30);
      if (r.success && r.data) setData(r.data); else setFailed(true);
    } catch { setFailed(true); }
  }, []);
  useEffect(() => { load(); }, [load]);
  const readOne = async (id: string) => { const r = await api.markStaffAlertRead(id); if (r.success) load(); };
  const readAll = async () => {
    const r = await api.markAllStaffAlertsRead();
    if (r.success) { Toast.show({ type: 'success', text1: 'All alerts marked read' }); load(); }
    else Toast.show({ type: 'error', text1: 'Not changed', text2: r.message });
  };

  return (
    <View>
      <View style={[styles.actions, { justifyContent: 'space-between', marginTop: spacing.lg }]}>
        <Text style={[styles.section, { marginTop: 0, marginBottom: 0 }]}>Alerts{data?.unread ? ` · ${data.unread} new` : ''}</Text>
        {!!data?.unread && (
          <TouchableOpacity accessibilityRole="button" accessibilityLabel="Mark all read" onPress={readAll} style={styles.action}><Text style={styles.actionText}>Mark all read</Text></TouchableOpacity>
        )}
      </View>
      {failed ? (
        <TouchableOpacity onPress={load}><Text style={{ color: colors.danger }}>Couldn't load the alerts. Tap to try again.</Text></TouchableOpacity>
      ) : !data ? (
        <ActivityIndicator color={colors.primary} />
      ) : data.items.length === 0 ? (
        <Text style={styles.muted}>No alerts. You'll get one here and as a notification when a cashier moves the rate more than 2%, reverses a posting or voids an exchange.</Text>
      ) : (
        data.items.map((a) => (
          <View key={a.id} style={[styles.card, shadows.sm, !a.isRead && { borderLeftWidth: 3, borderLeftColor: '#D97706' }]}>
            <Text style={styles.label}>{a.title}</Text>
            <Text style={styles.auditWhat}>{a.body}</Text>
            <View style={[styles.actions, { justifyContent: 'space-between' }]}>
              <Text style={styles.muted}>{when(a.at)}</Text>
              {!a.isRead && (
                <TouchableOpacity accessibilityRole="button" accessibilityLabel={`Mark read: ${a.title}`} onPress={() => readOne(a.id)} style={styles.action}>
                  <Text style={styles.actionText}>Mark read</Text>
                </TouchableOpacity>
              )}
            </View>
          </View>
        ))
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.background },
  header: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm, paddingHorizontal: spacing.lg, paddingVertical: spacing.md },
  title: { flex: 1, fontSize: fontSize.xl, fontWeight: fontWeight.extrabold, color: colors.text },
  addBtn: { flexDirection: 'row', alignItems: 'center', gap: 4, backgroundColor: colors.primary, paddingHorizontal: spacing.md, paddingVertical: spacing.sm, borderRadius: borderRadius.md },
  addText: { color: colors.textInverse, fontWeight: fontWeight.bold, fontSize: fontSize.sm },
  card: { backgroundColor: colors.surface, borderRadius: borderRadius.lg, padding: spacing.lg, marginBottom: spacing.sm },
  big: { fontSize: fontSize.lg, fontWeight: fontWeight.bold, color: colors.text, marginBottom: 4 },
  label: { fontSize: fontSize.md, fontWeight: fontWeight.semibold, color: colors.text },
  muted: { fontSize: fontSize.sm, color: colors.textSecondary, marginTop: 2 },
  section: { fontSize: fontSize.md, fontWeight: fontWeight.bold, color: colors.text, marginTop: spacing.lg, marginBottom: spacing.sm },
  lockRow: { flexDirection: 'row', alignItems: 'center', marginTop: spacing.md, gap: spacing.md },
  actions: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm, marginTop: spacing.sm },
  action: { paddingVertical: spacing.xs, paddingHorizontal: spacing.sm },
  actionText: { color: colors.primary, fontWeight: fontWeight.semibold, fontSize: fontSize.sm },
  overlay: { flex: 1, justifyContent: 'flex-end', backgroundColor: 'rgba(0,0,0,0.5)' },
  sheet: { backgroundColor: colors.surface, padding: spacing.lg, borderTopLeftRadius: borderRadius.lg, borderTopRightRadius: borderRadius.lg },
  input: { borderWidth: 1, borderColor: colors.border, borderRadius: borderRadius.md, padding: spacing.md, color: colors.text, marginTop: spacing.sm, fontSize: fontSize.md },
  chip: { paddingHorizontal: spacing.md, paddingVertical: 6, borderRadius: 999, borderWidth: 1, borderColor: colors.border, marginRight: spacing.xs },
  chipOn: { backgroundColor: colors.primary, borderColor: colors.primary },
  chipText: { color: colors.text, fontSize: fontSize.sm },
  auditRow: { paddingVertical: spacing.sm, borderBottomWidth: 1, borderColor: colors.border },
  auditWhat: { fontSize: fontSize.sm, color: colors.text, marginTop: 2 },
});
