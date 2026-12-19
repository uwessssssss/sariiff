// Phone: day close and openings (19 Dec 2026, stress test S4–S6). Fails on the app before (bf12e0b).
//   TZ=Africa/Nairobi node day-close-phone.test.js <sariff-mobile/src> <web>
const { suite, app, mount, text, find, proof, server, world, signedIn } = require("./phone-kit");

const noop = () => {};
const day = (over = {}) => ({ date: "2026-12-19", totalTransactions: 3, exchangeCount: 2, kesVolumeIn: 13000, kesVolumeOut: 0, usdVolumeIn: 0, usdVolumeOut: 100,
  kesProfit: 200, usdProfit: 0, openingKes: 499500, openingUsd: 0, closingKes: 512000, closingUsd: 0, kesVariance: null, usdVariance: null, isClosed: true,
  transfers: [{ currency: 0, code: "KES", in: 500000, out: 20000 }], openingKesVariance: -500, openingUsdVariance: 0, ...over });
const who = (staffRole) => ({ user: { id: "u1", code: "NB-1", fullName: "Amina Hassan", role: 1, companyName: "Nairobi Bureau", staffRole }, logout: noop, isAuthenticated: true });

suite(async () => {
  signedIn();
  const { TodaySummary } = app("screens/office/exchange/sections/TodaySummary");
  const show = (summary, onReopen = noop) => mount(TodaySummary, { vm: { base: 0, baseCode: "KES", makeAnim: () => ({}), todaySummary: summary, handleReopenDay: onReopen } });

  await proof("DCP1", "S4: a closed day offers the manager Reopen day; a cashier isn't offered it", async (expect) => {
    let reopened = false;
    try {
      world.context = who("Manager");
      const m = show(day(), () => { reopened = true; });
      const btn = find(m.tree, (e) => typeof e.props.onPress === "function" && /Reopen day/.test(text(e)))[0];
      expect(!!btn, "no Reopen day for the manager");
      if (btn) { btn.props.onPress(); expect(reopened, "Reopen day did nothing"); }
      world.context = who("Cashier");
      expect(!/Reopen day/.test(text(show(day()).tree)), "a cashier is offered Reopen day");
    } finally { world.context = undefined; }
  });

  await proof("DCP2", "S5 + S6: the summary shows fundings and withdrawals, and an opening count that doesn't match", async (expect) => {
    try {
      world.context = who("Manager");
      const t = text(show(day({ isClosed: false })).tree);
      expect(/KES into the float KES 500,000\.00 · out KES 20,000\.00/.test(t), `no transfers: ${t.slice(0, 500)}`);
      expect(/Opening count short: -KES 500\.00/.test(t), `no opening variance: ${t.slice(0, 500)}`);
    } finally { world.context = undefined; }
  });

  await proof("DCP3", "S4: the phone can reopen the day", async (expect) => {
    server.reply(() => ({ isClosed: false }));
    server.requests.length = 0;
    const api = app("services/api");
    expect(typeof api.reopenDay === "function", "no reopenDay");
    if (typeof api.reopenDay !== "function") return;
    await api.reopenDay();
    expect(server.requests.some((r) => r.method === "POST" && /\/api\/exchange\/daily\/reopen$/.test(r.url)), `asked: ${server.requests.map((r) => r.url).join(" ")}`);
  });
});
