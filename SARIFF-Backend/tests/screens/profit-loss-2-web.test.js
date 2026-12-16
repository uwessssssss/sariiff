// Web: the P&L's second step (owner, 16 Dec 2026: "Go" to booking the cross-currency spread and
// limiting the P&L to managers). Every test fails on the screens before (cefe8b9).
//   node profit-loss-2-web.test.js <web>
const { suite, app, mount, text, tick, proof, server, world, withBrowser, hook, vm } = require("./kit");

const statement = () => ({
  from: "2026-12-01T00:00:00", to: "2026-12-16T00:00:00", homeCurrency: 0,
  exchangeProfit: [{ name: "USD trades", amount: 1000, count: 3 }], totalExchangeProfit: 1000,
  currencySpread: [{ name: "KES/USD postings", amount: 200, count: 1 }], totalCurrencySpread: 200,
  otherIncome: [], totalOtherIncome: 0, totalRevenue: 1200,
  expenses: [], totalExpenses: 0, operatingProfit: 1200,
  revaluation: { available: false, reason: "not on record", closingUnrealised: 0, periodChange: null, lines: [] },
  profitIncludingRevaluation: null,
  check: { ok: true, storedUnsettled: 1000, expectedUnsettled: 1000, difference: 0, message: "Unsettled profit agrees with the trades and settlements." },
  notes: [], trend: [], trendByMonth: false,
});

function reportsData(user, extra = {}) {
  world.context = { user };
  const data = app("components/office/reports/hooks/useReportsData").useReportsData;
  const zeros = new Proxy({}, { get: () => 0 });
  return hook(data, vm({
    dateRange: "month", dateFrom: "", dateTo: "", reportType: "profit", transactions: [], baseCode: "KES",
    statistics: zeros, dailyReport: null, accountSummary: null, exchangeSummary: null, profitLossData: null,
    clientBalances: [], clientCurrencies: [], setProfitLossData: () => {}, ...extra,
  }));
}

suite(async () => {
  await proof("PL6", "The statement shows the spread earned on cross-currency postings as revenue", async (expect) => { await withBrowser(async () => {
    world.context = { user: { staffRole: null } };
    try {
      const View = app("components/office/reports/sections/ProfitLossStatement").ProfitLossStatement;
      const t = text(mount(View, { vm: vm({ profitLossData: { statement: statement() } }) }).tree);
      expect(t.includes("Spread on cross-currency postings"), "no spread line on the statement");
      expect(/KES\/USD postings · 1 posting/.test(t) && /KES 200/.test(t), `spread line wrong: ${t.slice(0, 300)}`);
    } finally { world.context = undefined; }
  }); });

  await proof("PL9", "The net-worth check shows start, end and what explains the change; an unexplained gap is a red warning", async (expect) => { await withBrowser(async () => {
    world.context = { user: { staffRole: null } };
    try {
      const View = app("components/office/reports/sections/ProfitLossStatement").ProfitLossStatement;
      const nw = { available: true, reason: null, opening: 0, closing: 1003250, change: 1003250, operatingProfit: 1000, revaluation: 2250, openingBalances: 1000000, difference: 0, ok: true, message: "Every change in net worth is explained by the profit and loss, revaluation and opening balances." };
      const good = text(mount(View, { vm: vm({ profitLossData: { statement: { ...statement(), netWorth: nw } } }) }).tree);
      expect(good.includes("Net worth check"), "no net-worth check on the statement");
      expect(/Net worth at the end/.test(good) && /KES 1,003,250/.test(good) && /Explained by opening balances/.test(good), `figures missing: ${good.slice(-600)}`);
      const bad = mount(View, { vm: vm({ profitLossData: { statement: { ...statement(), netWorth: { ...nw, ok: false, difference: 13000, message: "Net worth moved by … (difference KES 13,000.00)" } } } }) });
      const alerts = require("./kit").find(bad.tree, (e) => e.props.role === "alert");
      expect(alerts.some((a) => /difference KES 13,000/.test(text(a))), "an unexplained gap is not a visible warning");
    } finally { world.context = undefined; }
  }); });

  await proof("PL7", "A cashier has no Profit & Loss card and never asks the server for it", async (expect) => {
    try {
      server.reply(() => statement());
      const api = reportsData({ staffRole: "Cashier" });
      const ids = (api.reportCards || []).map((c) => c.id);
      expect(!ids.includes("profit"), `a cashier is offered: ${ids.join(", ")}`);
      await api.fetchProfitLoss(); await tick(10);
      const asked = server.requests.filter((r) => String(r.url).includes("/api/report/profit-loss")).length;
      expect(asked === 0, `a cashier's report asked the server ${asked} time(s)`);
      server.clear();
      const mgr = reportsData({ staffRole: null });
      expect((mgr.reportCards || []).some((c) => c.id === "profit"), "the manager lost the Profit & Loss card");
    } finally { world.context = undefined; }
  });

  await proof("PL8", "The P&L card shows the profit with its currency, not the text {baseCode}", async (expect) => {
    try {
      const api = reportsData({ staffRole: null }, { profitLossData: { netProfit: 355308.2 } });
      const card = (api.reportCards || []).find((c) => c.id === "profit");
      expect(!!card, "no Profit & Loss card");
      if (card) expect(!String(card.count).includes("{baseCode}") && /^\+KES 355,308\.2$/.test(String(card.count)), `card reads: ${card.count}`);
    } finally { world.context = undefined; }
  });
});
