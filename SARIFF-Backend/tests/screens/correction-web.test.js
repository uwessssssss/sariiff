// Web: the super admin's one-off correction for client-account exchanges that moved the float
// (owner, 16 Dec 2026: "Ok" to fixing the double count the net-worth check found). Every test
// fails on the screens before (553eeb8).
//   node correction-web.test.js <web>
const { suite, app, mount, text, find, tag, tick, proof, server, world, withBrowser, vm } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const preview = [{
  companyId: "co-1", companyName: "Kampala Forex", exchangesCorrected: 2, codes: ["EXC-2026-0007", "EXC-2026-0011"],
  profitBefore: 0, profitAfter: 180, floatHomeChange: 25800, foreignStockChange: "USD 300.00 → 100.00", warning: null,
}];
const settle = async (m, n = 4) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const button = (tree, re) => find(tree, (e) => tag(e) === "button" && re.test(text(e)))[0];

function screen() {
  try { return app("components/super-admin/sections/AccountExchangeCorrection").AccountExchangeCorrection; } catch { return null; }
}

suite(async () => {
  await proof("X1", "Preview lists each bureau's affected exchanges and changes, and writes nothing", async (expect) => { await withBrowser(async () => {
    const View = screen();
    expect(!!View, "there is no correction on the super admin's System page");
    if (!View) return;
    server.reply((url, body, method) => (method === "POST" && bare(url).endsWith("/api/admin/maintenance/account-exchanges") ? preview : undefined));
    const m = mount(View, {});
    await button(m.tree, /^\s*Preview\s*$/).props.onClick();
    await settle(m);
    const sent = server.requests.filter((r) => bare(r.url).endsWith("/maintenance/account-exchanges"));
    expect(sent.length === 1 && /apply=false/.test(String(sent[0].url)), `sent: ${sent.map((r) => r.url).join(" | ")}`);
    const t = text(m.tree);
    expect(/Kampala Forex/.test(t) && /EXC-2026-0007, EXC-2026-0011/.test(t) && /0 → 180/.test(t) && /\+25,800/.test(t) && /USD 300\.00 → 100\.00/.test(t), `preview shows: ${t.slice(0, 500)}`);
    expect(!!button(m.tree, /Apply correction \(2 exchanges\)/), "no Apply button naming how many exchanges");
  }); });

  await proof("X2", "Apply asks first; No sends nothing, Yes writes the correction once", async (expect) => { await withBrowser(async () => {
    const View = screen();
    expect(!!View, "there is no correction on the super admin's System page");
    if (!View) return;
    server.reply((url, body, method) => (method === "POST" ? preview : undefined));
    const m = mount(View, {});
    await button(m.tree, /^\s*Preview\s*$/).props.onClick();
    await settle(m);
    server.clear();
    const asked = [];
    global.window.confirm = (q) => { asked.push(q); return false; };
    await button(m.tree, /Apply correction/).props.onClick();
    await settle(m);
    expect(asked.length === 1, `asked ${asked.length} time(s)`);
    expect(server.requests.length === 0, "it wrote without a yes");
    global.window.confirm = (q) => { asked.push(q); return true; };
    await button(m.tree, /Apply correction/).props.onClick();
    await settle(m);
    const writes = server.requests.filter((r) => /apply=true/.test(String(r.url)));
    expect(writes.length === 1, `apply sent ${writes.length} time(s)`);
    expect(/Applied/.test(text(m.tree)) && !button(m.tree, /Apply correction/), "after applying, the button should be gone and say it was applied");
  }); });

  await proof("X3", "The net-worth check shows corrections to earlier records as their own line", async (expect) => { await withBrowser(async () => {
    world.context = { user: { staffRole: null } };
    try {
      const View = app("components/office/reports/sections/ProfitLossStatement").ProfitLossStatement;
      const st = {
        from: "2026-12-16T00:00:00", to: "2026-12-16T00:00:00", homeCurrency: 0,
        exchangeProfit: [], totalExchangeProfit: 100, currencySpread: [], totalCurrencySpread: 0, otherIncome: [], totalOtherIncome: 0, totalRevenue: 100,
        expenses: [], totalExpenses: 0, operatingProfit: 100,
        revaluation: { available: true, reason: null, closingUnrealised: 0, periodChange: 100, lines: [], otherBalances: [] },
        profitIncludingRevaluation: 200,
        check: { ok: true, storedUnsettled: 100, expectedUnsettled: 100, difference: 0, message: "ok" },
        notes: [], trend: [], trendByMonth: false,
        netWorth: { available: true, reason: null, opening: 0, closing: 1000100, change: 1000100, operatingProfit: 100, revaluation: 100, openingBalances: 1000000, corrections: -100, difference: 0, ok: true, message: "Every change … explained" },
      };
      const t = text(mount(View, { vm: vm({ profitLossData: { statement: st } }) }).tree);
      expect(/Explained by corrections to earlier records/.test(t) && /-KES 100/.test(t), `no corrections line: ${t.slice(-500)}`);
    } finally { world.context = undefined; }
  }); });
});
