import React from "react";
import { Ionicons } from "@expo/vector-icons";
import { Modal, Text, TextInput, TouchableOpacity, View } from "react-native";
import Toast from "react-native-toast-message";
import { colors, spacing } from "../theme";
import { toastConfig } from "./toastConfig";

/**
 * The bureau-PIN pop-up, one for the whole phone app (audit L17). It was built three times
 * (Clients, Transactions, Exchange) and two of them didn't close with Android's back button.
 * Back, a tap outside and Cancel all call onClose.
 */
export type PinSheetProps = {
  visible: boolean;
  onClose: () => void;
  digits: string[];
  refs: React.RefObject<any>[];
  onDigit: (index: number, value: string) => void;
  onKeyPress: (index: number, key: string) => void;
  error?: string | null;
  verifying?: boolean;
  /** What the PIN is for, under the title. */
  message?: string;
  /** Tapping the "don't know the PIN" line (Transactions offers a reset there). */
  onHelp?: () => void;
  /** Top inset for the toast shown above the pop-up. */
  topInset?: number;
};

export function PinSheet({
  visible, onClose, digits, refs, onDigit, onKeyPress, error, verifying,
  message = "Enter the 4-digit bureau PIN to continue", onHelp, topInset = 0,
}: PinSheetProps) {
  const help = (
    <Text style={{ color: colors.textTertiary, fontSize: 11, textAlign: "center" }}>
      Contact your administrator if you don't know the PIN
    </Text>
  );
  return (
    <Modal visible={visible} transparent animationType="fade" onRequestClose={onClose}>
      <TouchableOpacity
        accessibilityLabel="Close"
        style={{ flex: 1, backgroundColor: "rgba(0,0,0,0.5)", justifyContent: "center", padding: spacing.lg }}
        activeOpacity={1}
        onPress={onClose}
      >
        <TouchableOpacity activeOpacity={1} style={{ backgroundColor: colors.surface, borderRadius: 20, padding: 24, alignItems: "center" }}>
          <View style={{ width: 64, height: 64, borderRadius: 32, backgroundColor: "rgba(91,156,255,0.12)", justifyContent: "center", alignItems: "center", marginBottom: 12 }}>
            <Ionicons name="lock-closed" size={28} color={colors.primary} />
          </View>
          <Text style={{ fontSize: 18, fontWeight: "700" as any, color: colors.text }}>Enter Bureau PIN</Text>
          <Text style={{ fontSize: 13, color: colors.textTertiary, marginTop: 4, textAlign: "center" }}>{message}</Text>

          <View style={{ flexDirection: "row", gap: 12, marginTop: 24, marginBottom: 12 }}>
            {digits.map((d, i) => (
              <TextInput
                key={i}
                ref={refs[i]}
                value={d}
                accessibilityLabel={`PIN digit ${i + 1}`}
                onChangeText={(v) => onDigit(i, v)}
                onKeyPress={({ nativeEvent }) => onKeyPress(i, nativeEvent.key)}
                style={{
                  width: 56, height: 56, borderWidth: 2, borderRadius: 14, textAlign: "center", fontSize: 24, fontWeight: "700" as any,
                  borderColor: error ? colors.danger : d ? colors.primary : "rgba(255,255,255,0.12)",
                  color: colors.text, backgroundColor: colors.surfaceAlt,
                }}
                keyboardType="numeric"
                maxLength={1}
                secureTextEntry
                editable={!verifying}
              />
            ))}
          </View>

          {verifying && <Text style={{ color: colors.primary, fontSize: 13, fontWeight: "600" as any, marginBottom: 8 }}>Verifying...</Text>}
          {error ? <Text style={{ color: colors.danger, fontSize: 13, marginBottom: 8 }}>{error}</Text> : null}

          {onHelp
            ? <TouchableOpacity accessibilityRole="button" style={{ marginTop: 8 }} onPress={onHelp}>{help}</TouchableOpacity>
            : <View style={{ marginTop: 8 }}>{help}</View>}

          <TouchableOpacity
            accessibilityRole="button"
            style={{ width: "100%", paddingVertical: 14, backgroundColor: colors.surfaceAlt, borderRadius: 12, alignItems: "center", marginTop: 20 }}
            onPress={onClose}
          >
            <Text style={{ color: colors.textTertiary, fontWeight: "600" as any, fontSize: 15 }}>Cancel</Text>
          </TouchableOpacity>
        </TouchableOpacity>
      </TouchableOpacity>
      {visible && <Toast config={toastConfig} position="top" topOffset={topInset + 12} />}
    </Modal>
  );
}
