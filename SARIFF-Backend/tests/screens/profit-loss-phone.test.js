// Phone P&L and trial balance (18 Dec 2026, owner: "Profit and loss, trial balance should be implemented
// for mobile app also"). A manager opens Profit & loss from More and sees the server's statement and the
// trial balance; a cashier doesn't see the menu item.
//   TZ=Africa/Nairobi node profit-loss-phone.test.js <sariff-mobile/src> <web>
const { suite, app, mount, text, find, tick, proof, server, world, tappable, signedIn } = require("./phone-kit");

const noop = () => {};
const draw = async (m, times = 4) => { for (let i = 0; i < times; i++) { await tick(15); try { m.render(); } catch (e) { m.failed = e; } } return m.tree; };
const manager = { user: { id: "u1", code: "NB-1", fullName: "Amina Hassan", role: 1, companyName: "Nairobi Bureau", staffRole: "Manager" }, logout: noop, isAuthenticated: true };
const cashier = { user: { id: "u1", code: "NB-1", fullName: "Grace Nakato", role: 1, companyName: "Nairobi Bureau", staffRole: "Cashier" }, logout: noop, isAuthenticated: true };

const pl = {
  from: "2026-12-01", to: "2026-12-18", homeCurrency: 0,
  exchangeProfit: [{ name: "USD", amount: 12500, count: 4 }], totalExchangeProfit: 12500,
  currencySpread: [], totalCurrencySpread: 0,
  otherIncome: [{ name: "Commission", amount: 2000, count: 1 }], totalOtherIncome: 2000, totalRevenue: 14500,
  expenses: [{ name: "Rent", amount: 3000, count: 1 }], totalExpenses: 3000, operatingProfit: 11500,
  revaluation: { available: true, reason: null, closingUnrealised: 400, periodChange: 400, lines: [] },
  profitIncludingRevaluation: 11900,
  check: { ok: true, storedUnsettled: 0, expectedUnsettled: 0, difference: 0, message: "Profit in the float matches its trades." },
  notes: ["Figures are in KES."], trend: [], trendByMonth: false,
  netWorth: { available: true, reason: null, opening: 100000, closing: 111900, change: 11900, operatingProfit: 11500, revaluation: 400, openingBalances: 0, corrections: 0, difference: 0, ok: true, message: "Every shilling of the change is explained." },
};
const tbBad = {
  generatedAt: "2026-12-18T10:00:00Z", homeCurrency: 0, ok: false,
  currencies: [{ currency: 0, code: "KES", totalDebit: 50000, totalCredit: 49000, difference: 1000, ok: false,
    lines: [{ group: "Banks", name: "KCB", debit: 50000, credit: 0, byPostings: 50000, held: 51000, mismatch: 1000 }] }],
  problems: ["KES: KCB holds 1,000 more than its postings make."],
};

function serve(tb) {
  server.clear && server.clear();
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

  await proof("PLP1", "the phone asks the server's P&L and trial balance endpoints", async (expect) => {
    const api = app("services/api");
    expect(typeof api.getProfitLossStatement === "function" && typeof api.getTrialBalance === "function", "the phone has no P&L statement / trial balance calls");
    if (typeof api.getTrialBalance !== "function") return;
    serve(tbBad);
    server.requests.length = 0;
    const r1 = await api.getProfitLossStatement("2026-12-01", "2026-12-18");
    const r2 = await api.getTrialBalance();
    const urls = server.requests.map((r) => r.url);
    expect(urls.some((u) => /\/api\/report\/profit-loss\?from=2026-12-01&to=2026-12-18$/.test(u)), `P&L url: ${urls.join(" ")}`);
    expect(urls.some((u) => /\/api\/report\/trial-balance$/.test(u)), `trial balance url: ${urls.join(" ")}`);
    expect(r1.data?.operatingProfit === 11500 && r2.data?.ok === false, "the answers didn't come through");
  });

  await proof("PLP2", "More: the manager sees Profit & loss; a cashier doesn't", async (expect) => {
    try {
      world.context = manager;
      let m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 2);
      expect(/Profit & loss/.test(text(m.tree)), "the manager's More has no Profit & loss");
      world.context = cashier;
      m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 2);
      expect(!/Profit & loss/.test(text(m.tree)), "a cashier sees Profit & loss");
    } finally { world.context = undefined; }
  });

  await proof("PLP3", "the screen shows the statement, the net worth check and a red trial balance with its problem", async (expect) => {
    let Screen;
    try { Screen = app("screens/office/ProfitLossScreen").default; } catch (e) { expect(false, "there is no ProfitLossScreen"); return; }
    try {
      world.context = manager;
      serve(tbBad);
      const m = mount(Screen, {});
      await draw(m, 6);
      const t = text(m.tree);
      expect(/Operating profit/.test(t) && /11,500/.test(t), `no operating profit: ${t.slice(0, 400)}`);
      expect(/Total revenue/.test(t) && /14,500/.test(t) && /Rent/.test(t), "revenue/expense lines missing");
      expect(/Net worth check/.test(t) && /explained/.test(t), "no net worth check");
      expect(/Trial balance/.test(t) && /Not balanced/.test(t) && /KCB holds 1,000 more/.test(t), `no red trial balance: ${t.slice(-400)}`);
      expect(/Difference/.test(t) && /1,000/.test(t), "no KES difference shown");
      // the range chips refetch with that range's dates
      server.requests.length = 0;
      tappable(m.tree, /^\s*Today\s*$/).props.onPress();
      await draw(m, 4);
      expect(server.requests.some((r) => /profit-loss\?from=(\d{4}-\d{2}-\d{2})&to=\1$/.test(r.url)), `Today didn't ask one day: ${server.requests.map((r) => r.url).join(" ")}`);
      // opening KES shows the account line and what isn't explained
      const head = find(m.tree, (e) => typeof e.props.onPress === "function" && /^KES/.test(String(e.props.accessibilityLabel || "")))[0];
      expect(!!head, "no KES row to open");
      if (head) { head.props.onPress(); await draw(m, 2); expect(/Not explained/.test(text(m.tree)), "opening KES shows no mismatch"); }
    } finally { world.context = undefined; }
  });

  await proof("PLP4", "the range dates: last month runs from its first to its last day", async (expect) => {
    let mod;
    try { mod = app("screens/office/ProfitLossScreen"); } catch { expect(false, "there is no ProfitLossScreen"); return; }
    const r = mod.rangeDates("lastmonth", new Date(2026, 2, 15));   // 15 Mar 2026
    expect(r.from === "2026-02-01" && r.to === "2026-02-28", `last month: ${JSON.stringify(r)}`);
    const y = mod.rangeDates("year", new Date(2026, 11, 18));
    expect(y.from === "2026-01-01" && y.to === "2026-12-18", `year: ${JSON.stringify(y)}`);
  });
});
