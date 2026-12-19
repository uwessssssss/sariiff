import React, { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Modal, Text, TextInput, TouchableOpacity, View } from 'react-native';
import { Ionicons } from '@expo/vector-icons';
import { ClientDto, amountText, currencyCode } from '../types';
import { colors, spacing, borderRadius, fontSize } from '../theme';
import { CreditLimitRefusal, creditDefault, creditPresets, creditUse, shortAmount } from '../utils/credit';

const money = (n: number, c: number) => `${currencyCode(c)} ${amountText(n, c)}`;
const tones = {
  ok: { bar: colors.success, bg: colors.successLight, text: colors.success },
  near: { bar: colors.warning, bg: colors.warningLight, text: colors.warning },
  over: { bar: colors.danger, bg: colors.dangerLight, text: colors.danger },
};

/**
 * A client's credit on the phone (owner, 18 Dec 2026): owed against the limit on a meter that turns
 * amber from 80% and red past it, the room left, and for the manager one-tap limits.
 */
export function CreditMeter({ client, home, isManager, saving, onSetLimit }: {
  client: ClientDto; home: number; isManager: boolean; saving?: boolean; onSetLimit: (limit: number) => void;
}) {
  const limit = client.creditLimit ?? creditDefault(home);
  const owed = client.creditOwed ?? 0;
  const { ratio, tone } = creditUse(owed, limit);
  const t = tones[tone];
  const status = tone === 'over' ? 'Over the limit' : tone === 'near' ? 'Near the limit' : owed > 0 ? 'Within the limit' : 'Owes nothing';
  return (
    <View style={{ backgroundColor: colors.surface, borderRadius: borderRadius.lg, padding: spacing.lg, marginBottom: spacing.lg }}
      accessible accessibilityLabel={`Credit: owes ${money(owed, home)} of a ${money(limit, home)} limit. ${status}.`}>
      <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' }}>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: spacing.sm }}>
          <Ionicons name="card-outline" size={18} color={colors.primary} />
          <Text style={{ color: colors.text, fontSize: fontSize.lg, fontWeight: '700' }}>Credit</Text>
        </View>
        <View style={{ backgroundColor: t.bg, borderRadius: borderRadius.full, paddingHorizontal: 10, paddingVertical: 4 }}>
          <Text style={{ color: t.text, fontSize: fontSize.xs, fontWeight: '700' }}>{status}</Text>
        </View>
      </View>
      <Text style={{ color: colors.textSecondary, fontSize: fontSize.sm, marginTop: 4 }}>
        Limit {money(limit, home)}{client.creditLimitIsDefault !== false ? ' (bureau default)' : ''}
      </Text>
      <View style={{ height: 8, borderRadius: 4, backgroundColor: colors.surfaceAlt, overflow: 'hidden', marginTop: spacing.md }}>
        <View style={{ width: `${Math.round(ratio * 100)}%`, height: '100%', backgroundColor: t.bar, borderRadius: 4 }} />
      </View>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', marginTop: spacing.sm }}>
        <View>
          <Text style={{ color: colors.textTertiary, fontSize: fontSize.xs }}>Owes the bureau</Text>
          <Text style={{ color: colors.text, fontSize: fontSize.md, fontWeight: '700' }}>{money(owed, home)}</Text>
        </View>
        <View style={{ alignItems: 'flex-end' }}>
          <Text style={{ color: colors.textTertiary, fontSize: fontSize.xs }}>{tone === 'over' ? 'Over by' : 'Room left'}</Text>
          <Text style={{ color: tone === 'over' ? colors.danger : colors.success, fontSize: fontSize.md, fontWeight: '700' }}>
            {money(tone === 'over' ? owed - limit : Math.max(0, limit - owed), home)}
          </Text>
        </View>
      </View>
      {client.creditUnvalued && (
        <Text style={{ color: colors.warning, fontSize: fontSize.xs, marginTop: spacing.sm }}>They also owe a currency with no rate set today, not counted here.</Text>
      )}
      {isManager ? (
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: spacing.sm, marginTop: spacing.md }}>
          <Text style={{ color: colors.textSecondary, fontSize: fontSize.sm }}>Set limit</Text>
          {creditPresets(home).map((p) => {
            const on = p === limit;
            return (
              <TouchableOpacity key={p} disabled={saving || on} onPress={() => onSetLimit(p)} accessibilityRole="button"
                accessibilityLabel={`Set the limit to ${money(p, home)}`} accessibilityState={{ selected: on, disabled: saving || on }}
                style={{ minHeight: 36, minWidth: 52, paddingHorizontal: 12, justifyContent: 'center', alignItems: 'center', borderRadius: borderRadius.full,
                  backgroundColor: on ? colors.primaryDark : colors.surfaceAlt, borderWidth: 1, borderColor: on ? colors.primaryDark : colors.border }}
                hitSlop={{ top: 4, bottom: 4, left: 2, right: 2 }}>
                <Text style={{ color: colors.text, fontSize: fontSize.sm, fontWeight: '700' }}>{shortAmount(p)}</Text>
              </TouchableOpacity>
            );
          })}
          {saving && <ActivityIndicator size="small" color={colors.primary} />}
        </View>
      ) : (
        <Text style={{ color: colors.textTertiary, fontSize: fontSize.xs, marginTop: spacing.md }}>Past the limit, the manager approves with their PIN. Only the manager can change the limit.</Text>
      )}
    </View>
  );
}

/** Past a client's limit: the numbers, and four boxes for the manager's approval PIN. */
export function ManagerApprovalSheet({ refusal, message, onApprove, onClose }: {
  refusal: CreditLimitRefusal | null; message?: string; onApprove: (pin: string) => Promise<void>; onClose: () => void;
}) {
  const [digits, setDigits] = useState(['', '', '', '']);
  const [sending, setSending] = useState(false);
  const refs = [useRef<TextInput>(null), useRef<TextInput>(null), useRef<TextInput>(null), useRef<TextInput>(null)];
  useEffect(() => { if (refusal) { setDigits(['', '', '', '']); setSending(false); setTimeout(() => refs[0].current?.focus(), 250); } }, [refusal]);
  if (!refusal) return null;
  const home = refusal.currency;
  const type = async (i: number, v: string) => {
    if (!/^\d?$/.test(v) || sending) return;
    const next = [...digits]; next[i] = v; setDigits(next);
    if (v && i < 3) refs[i + 1].current?.focus();
    if (v && i === 3 && next.every(Boolean)) {
      setSending(true);
      try { await onApprove(next.join('')); } finally { setSending(false); setDigits(['', '', '', '']); setTimeout(() => refs[0].current?.focus(), 100); }
    }
  };
  const Stat = ({ label, value, red }: { label: string; value: string; red?: boolean }) => (
    <View style={{ flex: 1, backgroundColor: red ? colors.dangerLight : colors.surfaceAlt, borderRadius: 12, paddingVertical: 10, alignItems: 'center' }}>
      <Text style={{ color: red ? colors.danger : colors.textTertiary, fontSize: fontSize.xs }}>{label}</Text>
      <Text style={{ color: red ? colors.danger : colors.text, fontSize: fontSize.sm, fontWeight: '700' }}>{value}</Text>
    </View>
  );
  return (
    <Modal visible transparent animationType="fade" onRequestClose={onClose}>
      <View style={{ flex: 1, backgroundColor: 'rgba(0,0,0,0.6)', justifyContent: 'center', padding: spacing.lg }}>
        <View style={{ backgroundColor: colors.surface, borderRadius: 20, padding: spacing.xl }}>
          <View style={{ flexDirection: 'row', alignItems: 'flex-start', gap: spacing.md }}>
            <View style={{ width: 40, height: 40, borderRadius: 20, backgroundColor: colors.warningLight, alignItems: 'center', justifyContent: 'center' }}>
              <Ionicons name="alert-circle-outline" size={22} color={colors.warning} />
            </View>
            <View style={{ flex: 1 }}>
              <Text style={{ color: colors.text, fontSize: fontSize.lg, fontWeight: '700' }}>Past {refusal.clientName}&apos;s credit limit</Text>
              <Text style={{ color: colors.textSecondary, fontSize: fontSize.sm, marginTop: 2 }}>The manager can approve this one with their PIN.</Text>
            </View>
          </View>
          {refusal.unvalued?.length ? (
            <Text style={{ color: colors.textSecondary, fontSize: fontSize.sm, marginTop: spacing.lg }}>
              They would owe {refusal.unvalued.map(currencyCode).join(' and ')}, which has no rate set today, so it can&apos;t be checked against their {money(refusal.limit, home)} limit.
            </Text>
          ) : (
            <View style={{ flexDirection: 'row', gap: spacing.sm, marginTop: spacing.lg }}>
              <Stat label="Would owe" value={money(refusal.wouldOwe, home)} />
              <Stat label="Limit" value={money(refusal.limit, home)} />
              <Stat label="Over by" value={money(refusal.over, home)} red />
            </View>
          )}
          {refusal.managerPinSet ? (
            <>
              <Text style={{ color: colors.text, fontSize: fontSize.md, fontWeight: '700', textAlign: 'center', marginTop: spacing.xl }}>Manager&apos;s approval PIN</Text>
              <View style={{ flexDirection: 'row', justifyContent: 'center', gap: 12, marginTop: spacing.md }}>
                {digits.map((d, i) => (
                  <TextInput key={i} ref={refs[i]} value={d} onChangeText={(v) => type(i, v)} accessibilityLabel={`PIN digit ${i + 1}`}
                    onKeyPress={({ nativeEvent }) => { if (nativeEvent.key === 'Backspace' && !digits[i] && i > 0) refs[i - 1].current?.focus(); }}
                    keyboardType="number-pad" maxLength={1} secureTextEntry editable={!sending}
                    style={{ width: 56, height: 56, borderRadius: 14, borderWidth: 2, borderColor: message ? colors.danger : d ? colors.warning : colors.borderStrong,
                      textAlign: 'center', fontSize: 24, fontWeight: '700', color: colors.text, backgroundColor: colors.surfaceAlt }} />
                ))}
              </View>
              <View style={{ minHeight: 22, alignItems: 'center', justifyContent: 'center', marginTop: spacing.sm }}>
                {sending ? <ActivityIndicator size="small" color={colors.warning} />
                  : message ? <Text style={{ color: colors.danger, fontSize: fontSize.sm, textAlign: 'center' }}>{message}</Text> : null}
              </View>
            </>
          ) : (
            <Text style={{ color: colors.textSecondary, fontSize: fontSize.sm, marginTop: spacing.lg }}>
              The manager hasn&apos;t set an approval PIN yet. They can post this themselves, or set one in Settings on the web.
            </Text>
          )}
          <Text style={{ color: colors.textTertiary, fontSize: fontSize.xs, textAlign: 'center', marginTop: spacing.md }}>
            For a regular who borrows often, the manager can raise their limit once on the client&apos;s page.
          </Text>
          <TouchableOpacity onPress={onClose} accessibilityRole="button"
            style={{ marginTop: spacing.lg, paddingVertical: 14, borderRadius: 12, backgroundColor: colors.surfaceAlt, alignItems: 'center' }}>
            <Text style={{ color: colors.text, fontSize: fontSize.md, fontWeight: '600' }}>Cancel</Text>
          </TouchableOpacity>
        </View>
      </View>
    </Modal>
  );
}
