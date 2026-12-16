// Web: profit and loss from the server (owner, 15–16 Dec 2026: "how is profit and loss calculated…
// how should it work?" then "Go"). Every test fails on the screens before (0e4dd53): the report was
// put together in the browser, this month only, and income accounts never reached it.
//   node profit-loss-web.test.js <web>
const { suite, app, mount, text, find, tag, tick, proof, server, world, withBrowser, hook, vm } = require("./kit");

const pad = (n) => String(n).padStart(2, "0");
const local = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const now = new Date();
const today = local(now);
const monthStart = today.slice(0, 8) + "01";
const lastMonthFirst = local(new Date(now.getFullYear(), now.getMonth() - 1, 1));
const lastMonthLast = local(new Date(now.getFullYear(), now.getMonth(), 0));

/** The agreed worked example plus commission and rent. */
const statement = (over = {}) => ({
  from: monthStart + "T00:00:00", to: today + "T00:00:00", homeCurrency: 0,
  exchangeProfit: [{ name: "USD trades", amount: 1000, count: 3 }], totalExchangeProfit: 1000,
  currencySpread: [], totalCurrencySpread: 0,
  otherIncome: [{ name: "Commission", amount: 5000, count: 1 }], totalOtherIncome: 5000, totalRevenue: 6000,
  expenses: [{ name: "Rent", amount: 20000, count: 1 }], totalExpenses: 20000, operatingProfit: -14000,
  revaluation: { available: true, reason: null, closingUnrealised: 2250, periodChange: 2250,
    lines: [{ currency: 1, quantity: 1500, averageCost: 130, rate: 131.5, rateSource: "Bureau mid", marketValue: 197250, unrealised: 2250, openingUnrealised: 0, change: 2250 }] },
  profitIncludingRevaluation: -11750,
  check: { ok: true, storedUnsettled: 1000, expectedUnsettled: 1000, difference: 0, message: "Unsettled profit agrees with the trades and settlements." },
  notes: [], trend: [{ date: today + "T00:00:00", profit: -14000 }], trendByMonth: false,
  ...over,
});
const asks = () => server.requests.filter((r) => String(r.url).includes("/api/report/profit-loss"));

/** The P&L data step, as the report runs it for a date range. */
async function loadFor(range, from = "", to = "") {
  let got = null;
  const data = app("components/office/reports/hooks/useReportsData").useReportsData;
  const zeros = new Proxy({}, { get: () => 0 });
  world.context = { user: { staffRole: null } };   // a manager (the P&L is managers only since 16 Dec)
  const api = hook(data, vm({
    dateRange: range, dateFrom: from, dateTo: to, reportType: "profit", transactions: [],
    statistics: zeros, dailyReport: null, accountSummary: null, exchangeSummary: null, profitLossData: null,
    clientBalances: [], clientCurrencies: [], setProfitLossData: (d) => { got = d; },
  }));
  try { await api.fetchProfitLoss(); await tick(20); }
  finally { world.context = undefined; }
  return got;
}

/** The statement on screen, or null on screens that don't have it. */
function statementView() {
  try { return app("components/office/reports/sections/ProfitLossStatement").ProfitLossStatement; } catch { return null; }
}

suite(async () => {
  await proof("PL1", "This month's P&L is asked of the server for the 1st to today, and income accounts reach the totals", async (expect) => {
    server.reply((url) => (String(url).includes("/api/report/profit-loss") ? statement() : undefined));
    const got = await loadFor("month");
    const ask = asks()[0];
    expect(!!ask, `the report never asked the server for a P&L (asked: ${server.requests.map((r) => String(r.url).split("?")[0]).join(", ") || "nothing"})`);
    if (ask) expect(String(ask.url).includes(`from=${monthStart}`) && String(ask.url).includes(`to=${today}`), `wrong period: ${ask.url}`);
    expect(got && got.totalIncome === 6000, `revenue should be exchange 1,000 + commission 5,000 = 6,000, got ${got && got.totalIncome}`);
    expect(got && got.netProfit === -14000, `operating profit should be -14,000, got ${got && got.netProfit}`);
  });

  await proof("PL2", "Any period: last month and a custom range are asked for their own dates", async (expect) => {
    server.reply((url) => (String(url).includes("/api/report/profit-loss") ? statement() : undefined));
    await loadFor("lastmonth");
    await loadFor("custom", "2026-01-05", "2026-02-10");
    const urls = asks().map((r) => String(r.url));
    expect(urls.some((u) => u.includes(`from=${lastMonthFirst}`) && u.includes(`to=${lastMonthLast}`)), `last month not asked: ${urls.join(" | ") || "nothing"}`);
    expect(urls.some((u) => u.includes("from=2026-01-05") && u.includes("to=2026-02-10")), `custom range not asked: ${urls.join(" | ") || "nothing"}`);
  });

  await proof("PL3", "The statement shows revenue, other income, expenses, operating profit, revaluation and the total", async (expect) => { await withBrowser(async () => {
    const View = statementView();
    expect(!!View, "there is no profit and loss statement on the report");
    if (!View) return;
    world.context = { user: { staffRole: null } };
    try {
      const m = mount(View, { vm: vm({ profitLossData: { statement: statement() } }) });
      const t = text(m.tree);
      for (const w of ["Realised exchange profit", "USD trades", "Other income", "Commission", "Total revenue", "Rent", "Total expenses", "Operating profit", "Revaluation of foreign stock", "Profit including revaluation"])
        expect(t.includes(w), `"${w}" missing`);
      expect(/KES 6,000/.test(t) && /KES -14,000/.test(t) && /KES -11,750/.test(t), `totals not shown: ${t.slice(0, 400)}`);
      expect(/131\.5/.test(t) && /Bureau mid/.test(t), "the revaluation rate and its source are not shown");
      expect(/USD trades · 3 trades/.test(t) && /Commission · 1 entry/.test(t) && !/entrys/.test(t), `counts read badly: ${(t.match(/· \d+ \w+/g) || []).join(", ")}`);
      const table = find(m.tree, (e) => tag(e) === "table")[0];
      expect(table && !/min-w-/.test(String(table.props.className)), "the statement table has a minimum width: on a phone its amounts are cut off");
    } finally { world.context = undefined; }
  }); });

  await proof("PL4", "A failed profit check is a red warning; the manager can enter an official rate, a cashier can't", async (expect) => { await withBrowser(async () => {
    const View = statementView();
    expect(!!View, "there is no profit and loss statement on the report");
    if (!View) return;
    const bad = statement({ check: { ok: false, storedUnsettled: 1500, expectedUnsettled: 1000, difference: 500, message: "Unsettled profit is KES 1,500.00, but … Don't settle profit until this is fixed" } });
    const inputs = (m) => find(m.tree, (e) => tag(e) === "input" && /Official/.test(String(e.props["aria-label"] || "")));
    world.context = { user: { staffRole: null } };
    try {
      const m = mount(View, { vm: vm({ profitLossData: { statement: bad } }) });
      const alert = find(m.tree, (e) => e.props.role === "alert")[0];
      expect(!!alert && /Don't settle profit/.test(text(alert)), "the failed check is not a visible warning");
      expect(inputs(m).length === 1, `manager should see one official-rate box (USD), saw ${inputs(m).length}`);
      world.context = { user: { staffRole: "Cashier" } };
      const c = mount(View, { vm: vm({ profitLossData: { statement: bad } }) });
      expect(inputs(c).length === 0, "a cashier is offered the official rate");
    } finally { world.context = undefined; }
  }); });

  await proof("PL5", "Saving an official rate sends it for the period's last day, then reloads the statement", async (expect) => { await withBrowser(async () => {
    const View = statementView();
    expect(!!View, "there is no profit and loss statement on the report");
    if (!View) return;
    world.context = { user: { staffRole: null } };
    let reloaded = 0;
    server.reply((url, body, method) => (method === "PUT" ? { date: today, currency: 1, rate: 140 } : []));
    try {
      const m = mount(View, { vm: vm({ profitLossData: { statement: statement() }, fetchProfitLoss: async () => { reloaded++; } }) });
      await tick(10); m.render();
      const box = find(m.tree, (e) => tag(e) === "input" && /Official USD/.test(String(e.props["aria-label"] || "")))[0];
      box.props.onChange({ target: { value: "140" } }); m.render();
      const save = find(m.tree, (e) => tag(e) === "button" && /Save/.test(text(e)))[0];
      await save.props.onClick(); await tick(10);
      const put = server.requests.find((r) => r.method === "PUT" && String(r.url).includes("/api/report/official-rates"));
      expect(!!put, "nothing was sent");
      if (put) {
        const b = typeof put.body === "string" ? JSON.parse(put.body) : put.body;
        expect(b.date === today && b.currency === 1 && b.rate === 140, `sent ${JSON.stringify(b)}`);
      }
      expect(reloaded === 1, "the statement was not reloaded after saving");
    } finally { world.context = undefined; }
  }); });
});
