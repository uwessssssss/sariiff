// A two-currency amount is sent in the decimals its money is kept in (stress test 23 Dec 2026, S2).
// Both apps sent it as worked out (USD 33.33 = UGX 119,424.72299999998) and the server refused it.
// Runs each app's own convertAmount, lifted from its source. Fails on the app before (452dbc2).
//   node two-currency-amount.test.js <web under test> <web with node_modules> <sariff-mobile/src under test> [--expect-fail]
const fs = require("fs");
const path = require("path");
const { suite, proof } = require("./kit");
const [WEB, , PHONE] = process.argv.slice(2).filter((a) => !a.startsWith("--")).map((p) => path.resolve(p));
const KES = 0, USD = 1, UGX = 2;
const lift = (file) => {
  const s = fs.readFileSync(file, "utf8"), i = s.indexOf("function convertAmount("), j = s.indexOf("\n}", i) + 2;
  return new Function("currencyDecimals", "Currency", `${s.slice(i, j).replace(/: number/g, "")}; return convertAmount;`)((c) => (c === UGX ? 0 : 2), { KES, USD, UGX });
};
const CASES = [
  [33.33, USD, UGX, 3583.10, UGX, 119425], [100000, UGX, USD, 3640.90, UGX, 27.47], [10000, KES, USD, 130.03, KES, 76.91],
  [33.33, USD, KES, 127.97, KES, 4265.24], [100, USD, KES, 128.5, KES, 12850], [500, KES, KES, 1, KES, 500], [1.005, USD, KES, 100, KES, 100.5],
];
suite(async () => {
  for (const [id, who, file] of [["TC1", "Web", path.join(WEB, "components/office/transaction-form/helpers.tsx")], ["TC2", "Phone", path.join(PHONE, "screens/office/TransactionsScreen.tsx")]])
    await proof(id, `${who}: a two-currency amount goes out in whole cents, or whole shillings for UGX`, async (expect) => {
      const convert = lift(file);
      for (const [amount, from, to, rate, base, want] of CASES) expect(convert(amount, from, to, rate, base) === want, `${amount} at ${rate}: ${convert(amount, from, to, rate, base)}, should be ${want}`);
    });
});
