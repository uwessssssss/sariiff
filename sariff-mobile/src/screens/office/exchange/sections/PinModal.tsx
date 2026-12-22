import { PinSheet } from "../../../../components/PinSheet";
import { type ExchangeScreenVM } from "../useExchangeScreen";

// Audit L17: the shared bureau-PIN pop-up (Android back closes it).
export function PinModal({ vm }: { vm: ExchangeScreenVM }) {
  const { handlePinDigit, handlePinKeyPress, insets, pinDigits, pinError, pinRefs, pinVerifying, setShowPinModal, showPinModal } = vm;
  return (
    <PinSheet visible={showPinModal} onClose={() => setShowPinModal(false)} digits={pinDigits} refs={pinRefs}
      onDigit={handlePinDigit} onKeyPress={(i, key) => handlePinKeyPress(i, key)} error={pinError} verifying={pinVerifying}
      topInset={insets.top} />
  );
}
