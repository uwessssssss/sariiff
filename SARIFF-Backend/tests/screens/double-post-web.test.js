// Web: one tap, one entry (7 Dec 2026, owner: "I am having network issues so when posting transactions
// when I click deposit or withdraw button multiple times it posts same transactions multiple times").
// Eleven identical USD 10,000 deposits were recorded. Every test fails on the screens before the fix.
//   node double-post-web.test.js <web>
const { suite, app, mountHook, tick, proof, server } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const posts = (end) => server.requests.filter((r) => r.method === "POST" && bare(r.url).endsWith(end));
const keyOf = (r) => r.headers["Idempotency-Key"];
const settle = async (m, n = 8) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };

/** A slow network: every answer takes `ms`; the PIN is off. */
function slowServer(ms, extra = () => undefined) {
  let n = 0;
  server.reply(async (url, body, method) => {
    const u = bare(url);
    await tick(ms);
    if (u.endsWith("/api/transaction-pin/status")) return { isEnabled: false, hasPin: false };
    if (u.endsWith("/api/transaction") && method === "POST") return { code: `TX-${++n}`, sourceBalanceAfter: 0, destBalanceAfter: 0 };
    if (u.endsWith("/api/exchange/transaction") && method === "POST") return { code: `EX-${++n}`, currencyGiven: 1, currencyReceived: 0 };
    if (u.includes("/currencies")) return { baseCurrency: 0, currencies: [0, 1] };
    if (u.includes("/cash")) return [{ id: "k1", name: "Main till", currency: 1, balance: 0, isActive: true }];
    if (u.includes("/clients")) return { items: [{ id: "c1", fullName: "Hassan Hussein", clientCode: "TB-CL-1", isActive: true }], totalCount: 1, totalPages: 1, page: 1, pageSize: 100 };
    return extra(u, body, method) ?? { items: [], totalCount: 0, totalPages: 0, page: 1, pageSize: 100 };
  });
}

suite(async () => {
  await proof("DP1", "Five identical writes while the first is unanswered reach the server once and all get its answer; different ones still go", async (expect) => {
    const { apiRequest } = app("lib/api/core");
    slowServer(150);
    const body = JSON.stringify({ amount: 10000, currency: 1, description: "Deposit" });
    const answers = await Promise.all([1, 2, 3, 4, 5].map(() => apiRequest("/api/transaction", { method: "POST", body })));
    expect(posts("/api/transaction").length === 1, `identical taps sent ${posts("/api/transaction").length} deposits to the server (want 1)`);
    expect(answers.every((a) => a.success && a.data?.code === answers[0].data?.code), `the taps got different answers: ${answers.map((a) => a.data?.code).join(", ")}`);
    server.clear();
    await Promise.all([10000, 20000].map((amount) => apiRequest("/api/transaction", { method: "POST", body: JSON.stringify({ amount }) })));
    expect(posts("/api/transaction").length === 2, `two different deposits sent ${posts("/api/transaction").length} (want 2: a real second entry is never blocked)`);
  });

  /** The deposit form with a client and the till picked, USD 10,000. */
  async function depositForm() {
    const { useTransactionForm } = app("components/office/transaction-form/useTransactionForm");
    const closed = [];
    const m = mountHook(useTransactionForm, { onClose: () => closed.push(1), onSuccess: () => {} });
    await settle(m, 25);
    m.api.setPrimaryAccountId("c1"); m.render();
    m.api.setCounterAccountId("k1"); m.render();
    m.api.setAmount("10000"); m.render();
    m.api.setDescription("Deposit"); m.render();
    await settle(m, 3);
    return { m, closed };
  }

  await proof("DP2", "Deposit form: five taps on a slow network (during the PIN check) post one deposit", async (expect) => {
    slowServer(120);
    const { m } = await depositForm();
    server.clear();
    for (let i = 0; i < 5; i++) m.api.handleSubmitWithPin({ preventDefault() {} });
    await tick(900); await settle(m, 3);
    const n = posts("/api/transaction").length;
    expect(n === 1, `five taps sent ${n} deposits (want 1)`);
  });

  await proof("DP3", "Deposit form: a tap that lands after the first deposit was recorded carries the same key, so the server replays it", async (expect) => {
    slowServer(40);
    const { m } = await depositForm();
    server.clear();
    await m.api.handleSubmitWithPin({ preventDefault() {} });
    await settle(m, 3);
    await m.api.handleSubmitWithPin({ preventDefault() {} }); // the late tap, same details
    await settle(m, 3);
    const sent = posts("/api/transaction");
    expect(sent.length >= 1, "no deposit was sent at all");
    expect(sent.length < 2 || keyOf(sent[0]) === keyOf(sent[1]), `the late tap had a new key (${keyOf(sent[0])} then ${keyOf(sent[1])}): the server posts it as a second deposit`);
  });

  await proof("DP4", "Exchange: five taps on a slow network (during the PIN check) post one exchange", async (expect) => {
    slowServer(120);
    const { useExchangeSectionState } = app("components/office/exchange/hooks/useExchangeSectionState");
    const { checkPinStatus } = app("components/ui/PinModal");
    const m = mountHook(useExchangeSectionState);
    await settle(m, 25);
    server.clear();
    const data = { clientName: "Walk-in", exchangeType: 0, direction: 0, amount: 100, foreignCurrency: 1 };
    // Before the fix the screen did this itself on each tap: check the PIN, then post.
    const tap = m.api.startExchange || (async (d) => { const s = await checkPinStatus(); if (!(s.isEnabled && s.hasPin)) await m.api.handleNewExchange(d); });
    for (let i = 0; i < 5; i++) tap(data);
    await tick(900); await settle(m, 3);
    const n = posts("/api/exchange/transaction").length;
    expect(n === 1, `five taps sent ${n} exchanges (want 1)`);
  });
});
