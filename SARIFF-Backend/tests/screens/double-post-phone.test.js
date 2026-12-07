// Phone: one tap, one entry (7 Dec 2026: repeated taps on a slow network recorded eleven identical
// deposits). Every test fails on the app before the fix.
//   TZ=Africa/Nairobi node double-post-phone.test.js <sariff-mobile/src> <web>
const { mountHook, suite, app, tick, proof, server, world, phone, signedIn } = require("./phone-kit");

const noop = () => {};
const office = { user: { id: "u1", code: "KB-OFF-1", fullName: "Amina Hassan", role: 1 }, logout: noop, isAuthenticated: true };
const bare = (url) => String(url).split("?")[0];
const posts = (end) => server.requests.filter((r) => r.method === "POST" && bare(r.url).endsWith(end));
const keyOf = (r) => r.headers["Idempotency-Key"];

function slowServer(ms) {
  let n = 0;
  server.reply(async (url, _b, method) => {
    const u = bare(url);
    await tick(ms);
    if (u.endsWith("/api/transaction-pin/status")) return { isEnabled: false, hasPin: false };
    if (u.endsWith("/api/transaction") && method === "POST") return { code: `TX-${++n}` };
    if (u.endsWith("/api/exchange/transaction") && method === "POST") return { code: `EX-${++n}`, currencyGiven: 1, currencyReceived: 0 };
    if (u.includes("/currencies")) return { baseCurrency: 0, currencies: [0, 1] };
    return undefined;
  });
}

suite(async () => {
  signedIn();

  await proof("DPP1", "Phone: five identical writes while the first is unanswered reach the server once; different ones still go", async (expect) => {
    const { apiRequest } = app("services/api/core");
    slowServer(150);
    const body = JSON.stringify({ amount: 10000, currency: 1, description: "Deposit" });
    const answers = await Promise.all([1, 2, 3, 4, 5].map(() => apiRequest("/api/transaction", { method: "POST", body })));
    expect(posts("/api/transaction").length === 1, `identical taps sent ${posts("/api/transaction").length} deposits (want 1)`);
    expect(answers.every((a) => a.success && a.data?.code === answers[0].data?.code), `the taps got different answers: ${answers.map((a) => a.data?.code).join(", ")}`);
    server.clear();
    await Promise.all([10000, 20000].map((amount) => apiRequest("/api/transaction", { method: "POST", body: JSON.stringify({ amount }) })));
    expect(posts("/api/transaction").length === 2, `two different deposits sent ${posts("/api/transaction").length} (want 2)`);
  });

  async function exchangeForm() {
    const m = mountHook(app("screens/office/exchange/hooks/useExchangeScreenState").useExchangeScreenState);
    await tick(60); m.render();
    m.api.setExchAmount("100"); m.render();
    await tick(20); m.render();
    return m;
  }

  await proof("DPP2", "Phone exchange: five taps on a slow network (during the PIN check) post one exchange", async (expect) => {
    world.context = office;
    try {
      slowServer(120);
      const m = await exchangeForm();
      server.clear();
      for (let i = 0; i < 5; i++) m.api.handleExchangeWithPin();
      await tick(900); m.render();
      const n = posts("/api/exchange/transaction").length;
      expect(n === 1, `five taps sent ${n} exchanges (want 1)`);
    } finally { world.context = undefined; }
  });

  await proof("DPP3", "Phone exchange: a tap after the first exchange was recorded carries the same key, so the server replays it", async (expect) => {
    world.context = office;
    try {
      slowServer(40);
      const m = await exchangeForm();
      server.clear();
      await m.api.handleExchangeWithPin();
      await tick(150); m.render();
      m.api.setExchAmount("100"); m.render(); // the same details again (the form may have cleared)
      await m.render().handleExchangeWithPin();
      await tick(150); m.render();
      const sent = posts("/api/exchange/transaction");
      expect(sent.length >= 1, "no exchange was sent at all");
      expect(sent.length < 2 || keyOf(sent[0]) === keyOf(sent[1]), `the late tap had a new key (${keyOf(sent[0])} then ${keyOf(sent[1])}): the server records a second exchange`);
    } finally { world.context = undefined; }
  });
});
