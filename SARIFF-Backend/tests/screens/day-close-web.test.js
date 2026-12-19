// Web: day close and openings (19 Dec 2026, stress test S4–S6). Fails on the screens before (bf12e0b).
//   node day-close-web.test.js <web>
const { suite, app, mount, text, find, tag, proof, world, vm } = require("./kit");

const day = (over = {}) => ({ date: "2026-12-19", totalTransactions: 3, exchangeCount: 2, kesVolumeIn: 13000, kesVolumeOut: 0, usdVolumeIn: 0, usdVolumeOut: 100,
  kesProfit: 200, usdProfit: 0, openingKes: 499500, openingUsd: 0, closingKes: 512000, closingUsd: 0, kesVariance: null, usdVariance: null, isClosed: true,
  transfers: [{ currency: 0, code: "KES", in: 500000, out: 20000 }], openingKesVariance: -500, openingUsdVariance: 0, ...over });

suite(async () => {
  const { CurrentRateCard } = app("components/office/exchange/sections/CurrentRateCard");
  const card = (summary, onReopen = () => {}) => mount(CurrentRateCard, { vm: vm({ isManager: world.context?.user?.staffRole !== "Cashier", base: 0, baseCode: "KES", currentRate: { buyRate: 128, sellRate: 132 }, exchangeFloat: { kesBalance: 512000, usdBalance: 0, otherBalances: [] },
    marginPercent: 3, spread: 4, todaySummary: summary, usdPosition: null, handleReopenDay: onReopen }) });

  await proof("DCW1", "S4: a closed day offers the manager Reopen day; a cashier isn't offered it", async (expect) => {
    let reopened = false;
    try {
      world.context = { user: { staffRole: null } };
      const m = card(day(), () => { reopened = true; });
      const btn = find(m.tree, (e) => tag(e) === "button" && /Reopen day/.test(text(e)))[0];
      expect(!!btn, "no Reopen day for the manager");
      if (btn) { btn.props.onClick(); expect(reopened, "Reopen day did nothing"); }
      world.context = { user: { staffRole: "Cashier" } };
      expect(!/Reopen day/.test(text(card(day()).tree)), "a cashier is offered Reopen day");
    } finally { world.context = undefined; }
  });

  await proof("DCW2", "S5 + S6: the sheet shows fundings and withdrawals, and an opening count that doesn't match", async (expect) => {
    try {
      world.context = { user: { staffRole: null } };
      const t = text(card(day({ isClosed: false })).tree);
      expect(/KES into the float 500,000(\.00)? · out 20,000/.test(t), `no transfers: ${t.slice(0, 500)}`);
      expect(/Opening count short by KES 500/.test(t), `no opening variance: ${t.slice(0, 500)}`);
    } finally { world.context = undefined; }
  });
});
