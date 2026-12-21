// Web or phone: how a rate is shown (audit L10, owner 20 Dec 2026 "go").
// The screens cut every rate to 2 decimals (4 under 1), so a rate of 128.123457 showed as
// 128.12 and rate × amount didn't give the amount paid. Fails on the app before (bdda33b).
//   node rate-display.test.js <web>                     the web's rate format
//   node rate-display.test.js <sariff-mobile/src> <web> the phone's
const fs = require("fs");
const path = require("path");
const { suite, app, proof, SRC } = require("./phone-kit");

const cases = [
  [128.123457, "128.123457"],   // a negotiated rate: shown in full
  [129.5, "129.50"],            // a board rate: still two decimals
  [3700, "3700.00"],
  [0.034568, "0.034568"],       // UGX in KES: six decimals stored, six shown
  [0.0346, "0.0346"],           // small rates keep at least four
  [27.954321, "27.954321"],
];

const onPhone = fs.existsSync(path.join(SRC, "screens/office/exchange/helpers.tsx"));
const where = onPhone ? "Phone" : "Web";

suite(async () => {
  const format = onPhone
    ? app("screens/office/exchange/helpers").fmtRate
    : app("components/office/exchange/helpers").formatRate;

  await proof(`RD1-${where}`, `${where}: a rate is shown with every stored decimal it has, and never fewer than before`, async (expect) => {
    for (const [rate, shown] of cases) expect(format(rate) === shown, `${rate} shown as ${format(rate)}, expected ${shown}`);
  });

  await proof(`RD2-${where}`, `${where}: rate × amount from what the screen shows gives the amount paid`, async (expect) => {
    const rate = 128.123457, amount = 100000;
    const fromScreen = Number(format(rate)) * amount;
    expect(Math.abs(fromScreen - 12812345.70) < 0.005, `screen rate ${format(rate)} × ${amount} = ${fromScreen.toFixed(2)}`);
  });
});
