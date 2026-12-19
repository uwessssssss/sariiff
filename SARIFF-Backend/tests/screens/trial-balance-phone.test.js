// Phone: the rebuilt trial balance (fix list of 18 Dec 2026, TB1–TB8). Fails on the app before
// (88867c9): always today, no checks, no home-currency total.
//   TZ=Africa/Nairobi node trial-balance-phone.test.js <sariff-mobile/src> <web>
const { suite, app, mount, text, find, tick, proof, server, world, tappable, signedIn } = require("./phone-kit");

const noop = () => {};
const draw = async (m, times = 5) => { for (let i = 0; i < times; i++) { await tick(15); try { m.render(); } catch (e) { m.failed = e; } } return m.tree; };
const manager = { user: { id: "u1", code: "NB-1", fullName: "Amina Hassan", role: 1, companyName: "Nairobi Bureau", staffRole: "Manager" }, logout: noop, isAuthenticated: true };
const pl = { from: "2026-12-01", to: "2026-12-19", homeCurrency: 0, exchangeProfit: [], totalExchangeProfit: 0, currencySpread: [], totalCurrencySpread: 0,
  otherIncome: [], totalOtherIncome: 0, totalRevenue: 0, expenses: [], totalExpenses: 0, operatingProfit: 0, revaluation: { available: false, reason: null, lines: [] },
  profitIncludingRevaluation: null, check: { ok: true, message: "ok" }, notes: [], trend: [], trendByMonth: false, netWorth: null };
const tb = {
  generatedAt: "2026-12-19T10:00:00Z", homeCurrency: 0, ok: false, asOf: "2026-12-19T00:00:00", isToday: true,
  problems: ["Exchange EXC-2026-0042: the float's legs don't match it (KES out 0.00, should be -64,000.00)."],
  checks: [
    { name: "Debits equal credits in every currency", ok: true, detail: "Difference 0 in KES." },
    { name: "Every exchange has both of its float legs", ok: false, detail: "1 exchange whose float legs don't match." },
  ],
  home: { available: true, reason: null, from: "2026-11-30T00:00:00", totalDebit: 1000, totalCredit: 1000, notExplained: 250, ok: false,
    lines: [{ name: "Net assets at the valuation rate", debit: 1000, credit: 0, note: null }, { name: "Opening balances", debit: 0, credit: 750, note: null }, { name: "Not explained", debit: 0, credit: 250, note: "Must be 0." }] },
  currencies: [{ currency: 0, code: "KES", ok: true, totalDebit: 1000, totalCredit: 1000, difference: 0,
    lines: [{ group: "Client accounts", name: "Clients in credit (the bureau owes them)", debit: 0, credit: 1000, byPostings: null, held: null, mismatch: null, count: 3 },
            { group: "Tills", name: "Cash KES", debit: 1000, credit: 0, byPostings: 1000, held: 1000, mismatch: 0 }] }],
};
function serve() {
  server.reply((url) => {
    const u = url.split("?")[0];
    if (u.includes("/currencies")) return { baseCurrency: 0, currencies: [] };
    if (u.endsWith("/api/report/profit-loss")) return pl;
    if (u.endsWith("/api/report/trial-balance")) return tb;
    return undefined;
  });
}

suite(async () => {
  signedIn();
  app("hooks/useBaseCurrency").resetBaseCurrency();

  await proof("PTB1", "the phone can ask for the trial balance at the end of a day", async (expect) => {
    serve(); server.requests.length = 0;
    await app("services/api").getTrialBalance("2026-11-30");
    expect(server.requests.some((r) => /\/api\/report\/trial-balance\?asOf=2026-11-30$/.test(r.url)), `asked: ${server.requests.map((r) => r.url).join(" ")}`);
  });

  await proof("PTB2", "the screen lists each check and the home-currency amount not explained", async (expect) => {
    try {
      world.context = manager; serve();
      const m = mount(app("screens/office/ProfitLossScreen").default, {});
      await draw(m, 6);
      const t = text(m.tree);
      expect(/Every exchange has both of its float legs/.test(t) && /1 exchange whose float legs don't match/.test(t), `no checks: ${t.slice(-500)}`);
      expect(/In the home currency, at the valuation rate/.test(t) && /250\.00 not explained/.test(t), `no home total: ${t.slice(-500)}`);
    } finally { world.context = undefined; }
  });

  await proof("PTB3", "Last month shows the trial balance at the end of last month", async (expect) => {
    try {
      world.context = manager; serve();
      const m = mount(app("screens/office/ProfitLossScreen").default, {});
      await draw(m, 4);
      server.requests.length = 0;
      tappable(m.tree, /^\s*Last month\s*$/).props.onPress();
      await draw(m, 4);
      const { rangeDates } = app("screens/office/ProfitLossScreen");
      const end = rangeDates("lastmonth").to;
      expect(server.requests.some((r) => r.url.endsWith(`/api/report/trial-balance?asOf=${end}`)), `asked: ${server.requests.map((r) => r.url).join(" ")}`);
    } finally { world.context = undefined; }
  });
});
