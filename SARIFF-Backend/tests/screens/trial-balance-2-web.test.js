// Web: the rebuilt trial balance (fix list of 18 Dec 2026, TB1–TB8). Fails on the screens before
// (88867c9): one day only (now), no checks, no home-currency total, no CSV.
//   node trial-balance-2-web.test.js <web>
const { suite, app, mount, text, find, tag, tick, proof, server, withBrowser } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const settle = async (m, n = 5) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const line = (group, name, debit, credit, held = null, mismatch = null, count = null) => ({ group, name, debit, credit, byPostings: held == null ? null : held - (mismatch || 0), held, mismatch, count });
const tb = (over = {}) => ({
  generatedAt: "2026-12-19T10:00:00Z", homeCurrency: 0, ok: false, asOf: "2026-12-19T00:00:00", isToday: true,
  problems: ["The float holds KES 1,005,000.00, but its movements from 0 make 1,000,000.00: 5,000.00 is not explained by any trade, funding or withdrawal."],
  checks: [
    { name: "Debits equal credits in every currency", ok: true, detail: "Difference 0 in KES, USD." },
    { name: "The float holds what its movements make, from 0", ok: false, detail: "The float holds KES 1,005,000.00 …" },
    { name: "Every float funding, withdrawal and settlement is on both sides", ok: true, detail: "All 3 matched to their postings." },
  ],
  home: { available: true, reason: null, from: "2026-11-30T00:00:00", totalDebit: 1210000, totalCredit: 1210000, notExplained: 400, ok: false,
    lines: [
      { name: "Net assets at the valuation rate", debit: 1200000, credit: 0, note: null },
      { name: "Expenses", debit: 10000, credit: 0, note: null },
      { name: "Opening balances", debit: 0, credit: 1150000, note: null },
      { name: "Exchange profit", debit: 0, credit: 59600, note: "Realised on trades: the P&L's exchange profit." },
      { name: "Not explained", debit: 0, credit: 400, note: "Must be 0." },
    ] },
  currencies: [{ currency: 1, code: "USD", ok: true, totalDebit: 350, totalCredit: 350, difference: 0, lines: [
    line("Tills", "Cash USD", 300, 0, 300, 0),
    line("Client accounts", "Clients overdrawn (they owe the bureau)", 50, 0, null, null, 1),
    line("Client accounts", "Clients in credit (the bureau owes them)", 0, 300, null, null, 1),
    line("Opening balances", "Opening balances", 0, 50),
  ] }],
  ...over,
});

suite(async () => {
  const TrialBalance = (() => { try { return app("components/office/reports/sections/TrialBalance").TrialBalance; } catch { return null; } })();

  await proof("TBW3", "Each check is listed passed or failed, and the home-currency total shows what isn't explained", async (expect) => { await withBrowser(async () => {
    expect(!!TrialBalance, "no trial balance"); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance") ? tb() : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const t = text(m.tree);
    expect(/The float holds what its movements make, from 0/.test(t) && /All 3 matched/.test(t), `checks not listed: ${t.slice(0, 400)}`);
    expect(find(m.tree, (e) => e.props["aria-label"] === "Failed").length === 1 && find(m.tree, (e) => e.props["aria-label"] === "Passed").length === 2, "passed/failed not marked");
    expect(/In KES, at the valuation rate/.test(t) && /400\.00 not explained/.test(t) && /Exchange profit/.test(t) && /59,600\.00/.test(t), `no home-currency total: ${t.slice(0, 600)}`);
  }); });

  await proof("TBW4", "Clients in credit and clients overdrawn are two lines, each a closing balance in one column", async (expect) => { await withBrowser(async () => {
    expect(!!TrialBalance, "no trial balance"); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance") ? tb() : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const rows = find(m.tree, (e) => tag(e) === "tr").map((r) => text(r));
    const over = rows.find((r) => /Clients overdrawn/.test(r)) || "", owed = rows.find((r) => /Clients in credit/.test(r)) || "";
    expect(/· 1/.test(over) && /50\.00/.test(over) && /· 1/.test(owed) && /300\.00/.test(owed), `client lines: ${over} / ${owed}`);
  }); });

  await proof("TBW5", "Picking a day asks for that day, and a past day hides today-only columns", async (expect) => { await withBrowser(async () => {
    expect(!!TrialBalance, "no trial balance"); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance")
      ? (/asOf=2026-12-10/.test(url) ? tb({ asOf: "2026-12-10T00:00:00", isToday: false, ok: true, problems: [] }) : tb()) : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const picker = find(m.tree, (e) => tag(e) === "input" && e.props.type === "date")[0];
    expect(!!picker, "no day picker");
    if (!picker) return;
    server.requests.length = 0;
    picker.props.onChange({ target: { value: "2026-12-10" } });
    await settle(m);
    expect(server.requests.some((r) => /\/api\/report\/trial-balance\?asOf=2026-12-10$/.test(r.url)), `asked: ${server.requests.map((r) => r.url).join(" ")}`);
    const t = text(m.tree);
    expect(/Balanced at the end of that day/.test(t) && !/Holds/.test(t), `past day: ${t.slice(0, 300)}`);
  }); });

  await proof("TBW6", "The trial balance downloads as a CSV with its lines, totals and checks", async (expect) => { await withBrowser(async () => {
    expect(!!TrialBalance, "no trial balance"); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance") ? tb() : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const btn = find(m.tree, (e) => tag(e) === "button" && /CSV/.test(text(e)))[0];
    expect(!!btn, "no CSV button");
    if (!btn) return;
    let csv = null, name = null;
    const realBlob = global.Blob, realCreate = global.document.createElement, U = global.URL;
    global.Blob = function (parts) { csv = parts.join(""); };
    const saved = { create: U.createObjectURL, revoke: U.revokeObjectURL };
    U.createObjectURL = () => "blob:x"; U.revokeObjectURL = () => {};
    global.document.createElement = (t) => (t === "a" ? { click() {}, set download(v) { name = v; }, href: "" } : realCreate.call(global.document, t));
    try { btn.props.onClick(); } finally { global.Blob = realBlob; global.document.createElement = realCreate; U.createObjectURL = saved.create; U.revokeObjectURL = saved.revoke; }
    expect(name === "trial-balance-2026-12-19.csv", `file name ${name}`);
    expect(!!csv && /"Clients overdrawn \(they owe the bureau\) \(1\)"/.test(csv) && /"Not explained"/.test(csv) && /"The float holds what its movements make, from 0","Failed"/.test(csv), `csv: ${String(csv).slice(0, 300)}`);
  }); });
});
