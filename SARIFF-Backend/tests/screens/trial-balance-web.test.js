// Web: the trial balance on the reports page (owner, 18 Dec 2026: "In and out must be equal when
// everything is posted correctly. The difference must be zero."). Fails on the screens before
// (c457a3c): there was no trial balance.
//   node trial-balance-web.test.js <web>
const { suite, app, mount, text, tick, proof, server, withBrowser } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const settle = async (m, n = 4) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const load = (expect) => {
  try { return app("components/office/reports/sections/TrialBalance").TrialBalance; }
  catch { expect(false, "the reports page has no trial balance"); return null; }
};
// 19 Dec 2026: a trial balance also carries its day, its checks and the home-currency total.
const extra = { asOf: "2026-12-18T00:00:00", isToday: true, checks: [], home: { available: false, reason: null, from: "2026-01-01T00:00:00", lines: [], totalDebit: 0, totalCredit: 0, notExplained: 0, ok: false } };
const line = (name, debit, credit, held, mismatch) => ({ group: name, name, debit, credit, byPostings: held == null ? null : held - (mismatch || 0), held, mismatch });

suite(async () => {
  await proof("TBW1", "Balanced books say so, with each currency's debits equal to its credits (difference 0)", async (expect) => { await withBrowser(async () => {
    const TrialBalance = load(expect); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance") ? { ...extra, generatedAt: "2026-12-18T10:00:00Z", homeCurrency: 4, ok: true, problems: [],
      currencies: [{ currency: 4, code: "UGX", ok: true, totalDebit: 9000000, totalCredit: 9000000, difference: 0,
        lines: [line("Cash UGX", 6000000, 1000000, 5000000, 0), line("Client accounts", 1000000, 5000000, 4000000, 0), line("Opening balances", 2000000, 3000000, null, null)] }] } : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const t = text(m.tree);
    expect(/Balanced\. Debits equal credits in every currency/.test(t), `no "balanced" line: ${t.slice(0, 300)}`);
    expect(/9,000,000/.test(t) && /Difference 0/.test(t), `totals or difference missing: ${t.slice(0, 500)}`);
  }); });

  await proof("TBW2", "Unbalanced books say what is wrong: the currency's difference and the account changed without a posting", async (expect) => { await withBrowser(async () => {
    const TrialBalance = load(expect); if (!TrialBalance) return;
    server.reply((url) => (bare(url).endsWith("/api/report/trial-balance") ? { ...extra, generatedAt: "2026-12-18T10:00:00Z", homeCurrency: 4, ok: false,
      problems: ["UGX: debits 9,002,500.00, credits 9,000,000.00. Difference 2,500.00.", "Cash UGX holds UGX 4,999,300.00, but its opening and postings make 5,000,000.00: it was changed without a posting."],
      currencies: [{ currency: 4, code: "UGX", ok: false, totalDebit: 9002500, totalCredit: 9000000, difference: 2500,
        lines: [line("Cash UGX", 6000000, 1000000, 4999300, -700)] }] } : undefined));
    const m = mount(TrialBalance, {});
    await settle(m);
    const t = text(m.tree);
    expect(/Not balanced/.test(t), "no warning");
    expect(/Difference 2,500\.00\./.test(t) && /changed without a posting/.test(t), `problems not listed: ${t.slice(0, 500)}`);
    expect(/difference 2,500/.test(t), "the currency's heading doesn't show its difference");
  }); });
});
