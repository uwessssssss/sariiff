// Phone tests for cashiers (29 Nov): the manager runs cashiers and reads the audit; a cashier signed in
// with their own login doesn't see the manager-only things.
//   TZ=Africa/Nairobi node cashier-phone.test.js <sariff-mobile/src> <web>
const { suite, app, mount, text, find, tick, proof, server, world, phone, tappable, field, signedIn } = require("./phone-kit");

const noop = () => {};
const draw = async (m, times = 4) => { for (let i = 0; i < times; i++) { await tick(15); try { m.render(); } catch (e) { m.failed = e; } } return m.tree; };
const manager = { user: { id: "u1", code: "NB-1", fullName: "Amina Hassan", role: 1, companyName: "Nairobi Bureau", staffRole: "Manager" }, logout: noop, isAuthenticated: true };
const cashier = { user: { id: "u1", code: "NB-1", fullName: "Grace Nakato", role: 1, companyName: "Nairobi Bureau", staffRole: "Cashier" }, logout: noop, isAuthenticated: true };
const grace = { id: "s-grace", fullName: "Grace Nakato", phoneNumber: "+254711000111", isActive: true, lastLoginAt: null, createdAt: "" };
const path = (r) => r.url.split("?")[0];
const bank = { id: "b1", bankName: "KCB", accountName: "Main", accountNumber: "001", currency: 0, balance: 0, openingBalance: 0, isActive: true };

function serve() {
  server.reply((url, body, method) => {
    const u = url.split("?")[0];
    if (u.includes("/currencies")) return { baseCurrency: 0, currencies: [] };
    if (u.endsWith("/api/staff/me")) return { role: "Manager", name: "Amina Hassan", bureau: "Nairobi Bureau", rateLocked: false };
    if (u.endsWith("/api/staff") && method === "GET") return { seats: 2, active: 1, peakThisMonth: 1, cashiers: [grace] };
    if (u.endsWith("/api/staff") && method === "POST") return { ...grace, id: "s-new", fullName: body.fullName };
    if (/\/api\/staff\/s-grace$/.test(u) && method === "PUT") return { ...grace, ...body };
    if (u.endsWith("/api/staff/audit")) return {
      items: [{ at: "2026-11-29T09:15:00Z", userId: "s-grace", who: "Grace Nakato", whoRole: "Cashier", action: "Create", entityType: "Transaction", details: "TXN-1 · 9000" }],
      totalCount: 1, page: 1, pageSize: 30, people: [{ id: "co-1", name: "Amina Hassan", role: "Manager" }, { id: "s-grace", name: "Grace Nakato", role: "Cashier" }],
    };
    if (u.endsWith("/api/staff/rate-lock")) return true;
    if (u.endsWith("/api/staff/alerts/unread-count")) return 2;
    if (u.endsWith("/api/staff/alerts/read-all")) return 2;
    if (u.endsWith("/api/staff/alerts")) return {
      items: [{ id: "al-1", at: "2026-11-30T09:10:00Z", kind: "Rate", title: "USD rate moved 4.7%", body: "Grace Nakato changed the USD rate from 129/130 to 135/136 (4.7% move) at 12:10.", isRead: false }],
      totalCount: 1, unread: 1, page: 1, pageSize: 30 };
    if (/\/api\/bank$/.test(u)) return [bank];
    if (/\/api\/mpesa$/.test(u) || /\/api\/cash$/.test(u)) return [];
    if (u.includes("/api/income/accounts")) return [];
    if (u.includes("/api/transaction-pin/status")) return { isEnabled: false, hasPin: false };
    return undefined;
  });
}

async function longPressOptions(ctx) {
  world.context = ctx;
  serve();
  const m = mount(app("screens/office/AccountsScreen").default, {});
  await draw(m, 4);
  tappable(m.tree, /^\s*Banks\s*$/).props.onPress();
  await draw(m, 2);
  phone.reset();
  const card = find(m.tree, (e) => typeof e.props.onLongPress === "function" && /KCB/.test(text(e)))[0];
  if (!card) throw new Error(`no KCB card: ${text(m.tree).slice(0, 300)}`);
  card.props.onLongPress();
  return (phone.alerts[0]?.buttons || []).map((b) => b.text);
}

suite(async () => {
  signedIn();
  app("hooks/useBaseCurrency").resetBaseCurrency();

  await proof("CP1", "More: the manager sees Cashiers & audit; a cashier doesn't, and is labelled Cashier", async (expect) => {
    try {
      world.context = manager;
      let m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 2);
      expect(/Cashiers & audit/.test(text(m.tree)), "the manager doesn't see Cashiers & audit");
      world.context = cashier;
      m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 2);
      const t = text(m.tree);
      expect(!/Cashiers & audit/.test(t) && /Grace Nakato · Cashier/.test(t) && /Accounts/.test(t), `cashier menu: ${t.slice(0, 300)}`);
    } finally { world.context = undefined; }
  });

  await proof("CP2", "Accounts: a cashier's long-press has no Delete; the manager's does", async (expect) => {
    try {
      const forManager = await longPressOptions(manager);
      const forCashier = await longPressOptions(cashier);
      expect(forManager.includes("Delete"), `manager: ${JSON.stringify(forManager)}`);
      expect(!forCashier.includes("Delete") && forCashier.includes("Record income"), `cashier: ${JSON.stringify(forCashier)}`);
    } finally { world.context = undefined; }
  });

  await proof("CP3", "Cashiers & audit: seats, the cashier, switching her off, and the rate lock", async (expect) => {
    try {
      world.context = manager;
      serve();
      const m = mount(app("screens/office/StaffScreen").default, {});
      await draw(m, 5);
      const t = text(m.tree);
      expect(/1 of 2 seats in use/.test(t) && /1 free/.test(t) && /Grace Nakato/.test(t), `screen: ${t.slice(0, 300)}`);
      // Switching off signs her out at once, so it asks first (29 Dec): Cancel sends nothing.
      phone.reset();
      await tappable(m.tree, /^\s*Switch off\s*$/).props.onPress();
      await draw(m, 2);
      const sent = () => server.requests.find((r) => r.method === "PUT" && /\/api\/staff\/s-grace$/.test(path(r)));
      const ask = phone.alerts.find((a) => /Switch off Grace Nakato\?/.test(a.title || ""));
      expect(!!ask && !sent(), `asked: ${JSON.stringify(phone.alerts.map((a) => a.title))}; sent before the answer: ${!!sent()}`);
      const btn = (t) => ((ask && ask.buttons) || []).find((b) => b.text === t);
      if (btn("Cancel") && btn("Cancel").onPress) btn("Cancel").onPress();
      await draw(m, 2);
      expect(!sent(), "Cancel switched her off");
      if (btn("Switch off")) await btn("Switch off").onPress();
      await draw(m, 3);
      const put = sent();
      expect(!!put && put.body.isActive === false, `sent: ${JSON.stringify(put && put.body)}`);
      const sw = find(m.tree, (e) => typeof e.props.onValueChange === "function")[0];
      await sw.props.onValueChange(true);
      await draw(m, 2);
      const lock = server.requests.find((r) => r.method === "PUT" && path(r).endsWith("/api/staff/rate-lock"));
      expect(!!lock && lock.body.locked === true, `lock sent: ${JSON.stringify(lock && lock.body)}`);
    } finally { world.context = undefined; }
  });

  await proof("CP4", "Add cashier on the phone: refuses a short password, then sends name, phone and password", async (expect) => {
    serve();
    let saved = 0;
    const m = mount(app("screens/office/StaffScreen").CashierForm, { cashier: null, onClose: noop, onSaved: () => { saved++; } });
    field(m.tree, /Full name/).props.onChangeText(" Grace Nakato ");
    field(m.tree, /Their own phone/).props.onChangeText("+254711000111");
    field(m.tree, /Password/).props.onChangeText("short");
    await draw(m, 1);
    const add = () => find(m.tree, (e) => e.props.accessibilityLabel === "Add" && typeof e.props.onPress === "function")[0];
    expect(add().props.disabled === true, "Add is enabled with a 5-character password");
    field(m.tree, /Password/).props.onChangeText("Grace#2026");
    await draw(m, 1);
    await add().props.onPress();
    await draw(m, 3);
    const post = server.requests.find((r) => r.method === "POST" && path(r).endsWith("/api/staff"));
    expect(!!post && post.body.fullName === "Grace Nakato" && post.body.phoneNumber === "+254711000111" && post.body.password === "Grace#2026", `sent: ${JSON.stringify(post && post.body)}`);
    expect(saved === 1, `onSaved ${saved}`);
  });

  await proof("CP5", "Phone audit: shows who did it with their role; tapping a person filters the server query", async (expect) => {
    serve();
    const m = mount(app("screens/office/StaffScreen").StaffAuditList, {});
    await draw(m, 4);
    const t = text(m.tree);
    expect(/Grace Nakato\s*Cashier/.test(t) && /Created · Posting: TXN-1 · 9000/.test(t), `audit: ${t.slice(0, 300)}`);
    await find(m.tree, (e) => e.props.accessibilityLabel === "Show Grace Nakato")[0].props.onPress();
    await draw(m, 3);
    const last = server.requests.filter((r) => path(r).endsWith("/api/staff/audit")).pop();
    expect(/userId=s-grace/.test(last.url), `query: ${last.url}`);
  });

  await proof("CP6", "Phone alerts (no SMS): the manager's list shows the cashier's rate move; Mark all read is sent", async (expect) => {
    serve();
    const m = mount(app("screens/office/StaffScreen").StaffAlertsList, {});
    await draw(m, 4);
    const t = text(m.tree);
    expect(/1 new/.test(t) && /USD rate moved 4\.7%/.test(t) && /Grace Nakato changed the USD rate/.test(t), `alerts: ${t.slice(0, 300)}`);
    await find(m.tree, (e) => e.props.accessibilityLabel === "Mark all read")[0].props.onPress();
    await draw(m, 3);
    expect(server.requests.some((r) => r.method === "POST" && path(r).endsWith("/api/staff/alerts/read-all")), "read-all not sent");
  });

  await proof("CP7", "Phone More: the manager sees how many alerts are new on Cashiers & audit; a cashier never asks", async (expect) => {
    try {
      world.context = manager;
      serve();
      let m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 4);
      expect(/Cashiers & audit\s*· 2 new/.test(text(m.tree)), `menu: ${text(m.tree).slice(0, 300)}`);
      server.requests.length = 0;
      world.context = cashier;
      m = mount(app("screens/office/MoreScreen").default, {});
      await draw(m, 3);
      expect(!server.requests.some((r) => /alerts/.test(r.url)), "a cashier's phone asked for the manager's alerts");
    } finally { world.context = undefined; }
  });

  await proof("CP8", "Phone: reopening the app after the idle limit asks for a sign-in; within it, it doesn't", async (expect) => {
    const { expiredOnReturn } = app("utils/lastActive");
    const now = Date.parse("2026-12-05T19:00:00Z");
    expect(expiredOnReturn(now - 24 * 3600_000, 1, now) === true, "a day-old office sign-in was kept");
    expect(expiredOnReturn(now - 60_000, 1, now) === false, "an office user active a minute ago was signed out");
    expect(expiredOnReturn(now - 16 * 60_000, 2, now) === true && expiredOnReturn(now - 14 * 60_000, 2, now) === false, "clients get 15 minutes");
    expect(expiredOnReturn(null, 2, now) === true, "no recorded activity must ask for a sign-in");
  });
});
