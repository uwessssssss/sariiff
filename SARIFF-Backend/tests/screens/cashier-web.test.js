// Web tests for cashiers (29 Nov, owner: "LET EACH HAVE THERE OWN CREDENTIALS. SO MANAGER WILL HAVE AUDIT,
// TO SEE WHO DID THAT" and "SUPER ADMIN SHOULD SEE THE NUMBER OF CASHIERS … I WANT TO CHARGE CASHIER USERS").
//   node cashier-web.test.js <web>
const { withBrowser, suite, app, mount, text, find, tag, tick, proof, server, toasts, world } = require("./kit");

const box = (tree, id) => find(tree, (e) => tag(e) === "input" && e.props.id === id)[0];
const type = (m, id, value) => { box(m.tree, id).props.onChange({ target: { value } }); m.render(); };
const pick = (m, id, value) => { find(m.tree, (e) => tag(e) === "select" && e.props.id === id)[0].props.onChange({ target: { value } }); m.render(); };
const button = (tree, re) => find(tree, (e) => tag(e) === "button" && re.test(text(e)))[0];
const settle = async (m, n = 6) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const submit = async (m) => { await find(m.tree, (e) => tag(e) === "form")[0].props.onSubmit({ preventDefault() {} }); await settle(m); };
const path = (r) => r.url.split("?")[0];
const bare = (url) => String(url).split("?")[0];

const grace = { id: "s-grace", fullName: "Grace Nakato", phoneNumber: "+254711000111", isActive: true, lastLoginAt: null, createdAt: "2026-11-29T08:00:00Z" };
const old = { id: "s-old", fullName: "Peter Otieno", phoneNumber: "+254711000222", isActive: false, lastLoginAt: "2026-11-20T08:00:00Z", createdAt: "2026-11-01T08:00:00Z" };

function serve(over = {}) {
  server.reply((url, body, method) => {
    const u = bare(url);
    if (u.endsWith("/api/staff/me")) return { role: "Manager", name: "Amina Hassan", bureau: "Nairobi Bureau", rateLocked: !!over.locked };
    if (u.endsWith("/api/staff") && method === "GET") return { seats: over.seats ?? 2, active: over.active ?? 1, peakThisMonth: over.peak ?? 2, cashiers: over.cashiers ?? [grace, old] };
    if (u.endsWith("/api/staff/audit")) return { items: [], totalCount: 0, page: 1, pageSize: 50, people: [] };
    if (u.endsWith("/api/staff/rate-lock")) return true;
    if (/\/api\/staff\/s-/.test(u) && method === "PUT") return { ...grace, ...body };
    return undefined;
  });
}

suite(async () => {
  const { StaffAccount, CashierModal, StaffAudit, StaffAlerts, AUDIT_KINDS } = app("components/office/staff/StaffAccount");
  const { TransactionDetailsDialog } = app("components/office/TransactionDialogs");
  const { CashierSeatsView } = app("components/super-admin/sections/CashierSeatsView");
  const { NAV } = app("components/office-shell/helpers");

  await proof("C1", "Manager's page: seats in use, the month's peak (what is billed), each cashier with switch off/on", async (expect) => { await withBrowser(async () => {
    serve();
    const m = mount(StaffAccount, {});
    await settle(m);
    const t = text(m.tree);
    expect(/1 of 2 in use/.test(t) && /1 free/.test(t), `seats: ${t.slice(0, 300)}`);
    expect(/Most at once this month\s*2/.test(t), "the month's peak is not shown");
    expect(/Grace Nakato/.test(t) && /Peter Otieno/.test(t) && /Switched off/.test(t), "cashiers not listed");
    expect(!!button(m.tree, /Switch off/) && !!button(m.tree, /Switch on/), "switch buttons missing");
  }); 
  });

  await proof("C2", "No free seat: Add cashier is greyed out, and a switched-off cashier can't be switched back on", async (expect) => { await withBrowser(async () => {
    serve({ seats: 1, active: 1 });
    const m = mount(StaffAccount, {});
    await settle(m);
    expect(button(m.tree, /Add cashier/).props.disabled === true, "Add cashier is enabled with no free seat");
    expect(button(m.tree, /Switch on/).props.disabled === true, "Switch on is enabled with no free seat");
    expect(/All in use\. Ask Sarif for another seat\./.test(text(m.tree)), "the 'ask Sarif' hint is missing");
  }); 
  });

  await proof("C3", "Switching a cashier off sends isActive=false for that cashier only", async (expect) => { await withBrowser(async () => {
    serve();
    const m = mount(StaffAccount, {});
    await settle(m);
    await button(m.tree, /Switch off/).props.onClick();
    await settle(m);
    const put = server.requests.find((r) => r.method === "PUT" && /\/api\/staff\/s-grace$/.test(path(r)));
    expect(!!put && put.body.isActive === false && Object.keys(put.body).length === 1, `sent: ${JSON.stringify(put && put.body)}`);
    expect(toasts.some(([k, msg]) => k === "success" && /Grace Nakato switched off/.test(msg)), `toasts: ${JSON.stringify(toasts)}`);
  }); 
  });

  await proof("C4", "Rate lock: the manager locks today's rate", async (expect) => { await withBrowser(async () => {
    serve();
    const m = mount(StaffAccount, {});
    await settle(m);
    await button(m.tree, /Lock the rate/).props.onClick();
    await settle(m);
    const put = server.requests.find((r) => r.method === "PUT" && path(r).endsWith("/api/staff/rate-lock"));
    expect(!!put && put.body.locked === true, `sent: ${JSON.stringify(put && put.body)}`);
    expect(/Unlock the rate/.test(text(m.tree)), "the button didn't flip to Unlock");
  }); 
  });

  await proof("C5", "Add cashier: needs a name, a phone and an 8-character password; sends them trimmed", async (expect) => { await withBrowser(async () => {
    server.reply((url, body, method) => (bare(url).endsWith("/api/staff") && method === "POST" ? { ...grace, fullName: body.fullName } : undefined));
    let saved = 0;
    const m = mount(CashierModal, { cashier: null, onClose() {}, onSaved: () => { saved++; } });
    const go = () => find(m.tree, (e) => tag(e) === "button" && e.props.type === "submit")[0];
    type(m, "cashier-name", "  Grace Nakato ");
    type(m, "cashier-phone", " +254711000111 ");
    type(m, "cashier-password", "short");
    expect(go().props.disabled === true, "Add is enabled with a 5-character password");
    type(m, "cashier-password", "Grace#2026");
    expect(go().props.disabled === false, "Add is still disabled");
    await submit(m);
    const post = server.requests.find((r) => r.method === "POST" && path(r).endsWith("/api/staff"));
    expect(!!post && post.body.fullName === "Grace Nakato" && post.body.phoneNumber === "+254711000111" && post.body.password === "Grace#2026", `sent: ${JSON.stringify(post && post.body)}`);
    expect(saved === 1, `onSaved ${saved}`);
  }); 
  });

  await proof("C6", "Edit a cashier: only what changed is sent; an empty password keeps the old one", async (expect) => { await withBrowser(async () => {
    server.reply((url, body, method) => (method === "PUT" ? { ...grace, ...body } : undefined));
    const m = mount(CashierModal, { cashier: grace, onClose() {}, onSaved() {} });
    type(m, "cashier-phone", "+254722000333");
    await submit(m);
    const put = server.requests.find((r) => r.method === "PUT" && /\/api\/staff\/s-grace$/.test(path(r)));
    const sent = put && JSON.parse(JSON.stringify(put.body));
    expect(!!sent && sent.phoneNumber === "+254722000333" && !("fullName" in sent) && !("newPassword" in sent), `sent: ${JSON.stringify(sent)}`);
  }); 
  });

  await proof("C7", "Audit: names each person with their role; picking a person and a kind filters the server query", async (expect) => { await withBrowser(async () => {
    server.reply((url) => (bare(url).endsWith("/api/staff/audit") ? {
      items: [
        { at: "2026-11-29T09:15:00Z", userId: "s-grace", who: "Grace Nakato", whoRole: "Cashier", action: "Create", entityType: "Transaction", details: "TXN-1 · 9000", ipAddress: "41.90.1.2" },
        { at: "2026-11-29T08:00:00Z", userId: "co-1", who: "Amina Hassan", whoRole: "Manager", action: "SignIn", entityType: "SignIn", details: null, ipAddress: null },
      ],
      totalCount: 2, page: 1, pageSize: 50,
      people: [{ id: "co-1", name: "Amina Hassan", role: "Manager" }, { id: "s-grace", name: "Grace Nakato", role: "Cashier" }],
    } : undefined));
    const m = mount(StaffAudit, {});
    await settle(m);
    const t = text(m.tree);
    expect(/Grace Nakato\s*Cashier/.test(t) && /Created · Postings/.test(t) && /TXN-1 · 9000/.test(t), `rows: ${t.slice(0, 400)}`);
    expect(/Amina Hassan\s*Manager/.test(t) && /Signed in/.test(t), "the manager's sign-in is not shown");
    pick(m, "audit-who", "s-grace");
    pick(m, "audit-kind", "Transaction");
    await settle(m);
    const last = server.requests.filter((r) => path(r).endsWith("/api/staff/audit")).pop();
    expect(/userId=s-grace/.test(last.url) && /entityType=Transaction/.test(last.url) && /page=1/.test(last.url), `query: ${last.url}`);
    expect(AUDIT_KINDS.some((k) => k.value === "SignIn") && AUDIT_KINDS.some((k) => k.value === "ExchangeRate"), "kinds missing");
  }); 
  });

  await proof("C8", "Office menu: Settings and Cashiers & audit are manager-only (cashiers don't see them)", async (expect) => {
    const ids = NAV.filter((n) => n.managerOnly).map((n) => n.id).sort();
    expect(JSON.stringify(ids) === JSON.stringify(["settings", "staff"]), `manager-only: ${JSON.stringify(ids)}`);
  });

  await proof("C9", "Super admin: cashier seats per bureau, the billable peak, and setting a bureau's seats", async (expect) => { await withBrowser(async () => {
    server.reply((url, body, method) => {
      const u = bare(url);
      if (u.endsWith("/api/admin/cashier-seats")) return [
        { companyId: "co-1", companyName: "Nairobi Bureau", companyCode: "NB-1", seats: 2, active: 1, total: 2, peakThisMonth: 2, peakLastMonth: 1 },
        { companyId: "co-2", companyName: "Kampala Bureau", companyCode: "KB-1", seats: 0, active: 0, total: 0, peakThisMonth: 0, peakLastMonth: 0 },
      ];
      if (/\/api\/admin\/companies\/co-2\/cashier-seats$/.test(u) && method === "PUT") return true;
      return undefined;
    });
    const m = mount(CashierSeatsView, {});
    await settle(m);
    const t = text(m.tree);
    expect(/Nairobi Bureau/.test(t) && /Kampala Bureau/.test(t) && /All bureaus/.test(t), `rows: ${t.slice(0, 300)}`);
    type(m, "seats-co-2", "3");
    const save = find(m.tree, (e) => tag(e) === "tr" && e.props["data-bureau"] === "KB-1")[0];
    await find(save, (e) => tag(e) === "button")[0].props.onClick();
    await settle(m);
    const put = server.requests.find((r) => r.method === "PUT" && /co-2\/cashier-seats$/.test(path(r)));
    expect(!!put && put.body.seats === 3, `sent: ${JSON.stringify(put && put.body)}`);
  }); 
  });

  await proof("C10", "Alerts (no SMS): the manager sees a cashier's big rate move as a new alert and marks it read", async (expect) => { await withBrowser(async () => {
    let read = false;
    server.reply((url, body, method) => {
      const u = bare(url);
      if (u.endsWith("/api/staff/alerts") && (!method || method === "GET")) return {
        items: [
          { id: "al-1", at: "2026-11-30T09:10:00Z", kind: "Rate", title: "USD rate moved 4.7%", body: "Grace Nakato changed the USD rate from 129/130 to 135/136 (4.7% move) at 12:10.", isRead: read },
          { id: "al-0", at: "2026-11-29T15:00:00Z", kind: "Reversal", title: "Grace Nakato reversed a posting", body: "Grace Nakato reversed TXN-0042 (KES 5,000.00) at 18:00. Reason: Wrong client", isRead: true },
        ], totalCount: 2, unread: read ? 0 : 1, page: 1, pageSize: 30 };
      if (u.endsWith("/api/staff/alerts/read-all") && method === "POST") { read = true; return 1; }
      return undefined;
    });
    const m = mount(StaffAlerts, {});
    await settle(m);
    let t = text(m.tree);
    expect(/1 new/.test(t) && /USD rate moved 4\.7%/.test(t) && /Grace Nakato changed the USD rate/.test(t) && /reversed TXN-0042/.test(t), `alerts: ${t.slice(0, 400)}`);
    await button(m.tree, /Mark all read/).props.onClick();
    await settle(m);
    expect(server.requests.some((r) => r.method === "POST" && bare(r.url).endsWith("/api/staff/alerts/read-all")), "read-all not sent");
    t = text(m.tree);
    expect(!/1 new/.test(t) && !button(m.tree, /Mark all read/), `still unread: ${t.slice(0, 200)}`);
  }); });

  await proof("C11", "No staff names for clients: a client's transaction never shows 'Posted by'; the bureau's own accounts do", async (expect) => { await withBrowser(async () => {
    const txn = { id: "t1", code: "TXN-1", reference: "R-1", amount: 2000, currency: 0, date: "2026-11-30", createdAt: "2026-11-30T09:00:00Z", description: "Deposit", balanceAfter: 2000, createdByName: "Grace Nakato" };
    world.context = { user: { companyName: "Nairobi Bureau", staffRole: "Manager" }, isAuthenticated: true };   // the dialog reads the signed-in bureau
    try {
      const client = mount(TransactionDetailsDialog, { txn, kind: "client", accountName: "Amina Wanjiru", onClose() {} });
      expect(!/Posted by/.test(text(client.tree)) && !/Grace Nakato/.test(text(client.tree)), "a staff name shows on a client's transaction");
      const cash = mount(TransactionDetailsDialog, { txn, kind: "cash", accountName: "Cash KES", onClose() {} });
      expect(/Posted by\s*Grace Nakato/.test(text(cash.tree)), "Posted by is missing on the bureau's own account");
    } finally { world.context = undefined; }
  }); });

  await proof("C12", "A saved sign-in from a browser left closed past the idle limit asks for a sign-in (5 Dec: reopened a day later and was still in)", async (expect) => {
    const { expiredOnReturn, OFFICE_IDLE_MS, CLIENT_IDLE_MS } = app("lib/session");
    const now = Date.parse("2026-12-05T19:00:00Z");
    const office = 1, client = 2;
    expect(expiredOnReturn(now - 24 * 3600_000, office, now) === true, "a day-old office sign-in was kept");
    expect(expiredOnReturn(now - OFFICE_IDLE_MS + 5_000, office, now) === false, "an office user active 3 minutes ago less 5 s was signed out");
    expect(expiredOnReturn(now - OFFICE_IDLE_MS, office, now) === true, "exactly 3 minutes idle should end an office sign-in");
    expect(expiredOnReturn(now - 10 * 60_000, client, now) === false && expiredOnReturn(now - CLIENT_IDLE_MS, client, now) === true, "clients get 15 minutes");
    expect(expiredOnReturn(null, office, now) === true, "no recorded activity must ask for a sign-in");
    expect(expiredOnReturn(now + 3600_000, office, now) === true, "a clock in the future must not keep a sign-in alive");
  });

  await proof("C13", "Remove and Switch off a cashier ask first; answering No sends nothing", async (expect) => {
    let asked = [];
    await withBrowser(async () => {
      serve();
      const m = mount(StaffAccount, {});
      await settle(m);
      global.window.confirm = (q) => { asked.push(q); return false; };
      await button(m.tree, /^\s*Remove\s*$/).props.onClick();
      await button(m.tree, /Switch off/).props.onClick();
      await settle(m);
      const changed = server.requests.filter((r) => r.method === "DELETE" || (r.method === "PUT" && /\/api\/staff\/s-/.test(bare(r.url))));
      expect(asked.length === 2 && /Remove Grace Nakato\?/.test(asked[0]) && /Switch off Grace Nakato\?/.test(asked[1]), `asked: ${JSON.stringify(asked)}`);
      expect(changed.length === 0, `sent anyway: ${JSON.stringify(changed.map((r) => r.method + " " + r.url))}`);
    });
  });

  await proof("C14", "Sarif's own question pop-up: Cancel and Escape answer No, the red button answers Yes", async (expect) => {
    const { ConfirmHost } = app("components/ConfirmHost");
    const { confirmAction } = app("lib/confirm");
    await withBrowser(async () => {
      const m = mount(ConfirmHost, {});
      await settle(m, 2);
      let p = confirmAction({ title: "Delete invoice INV-1?", message: "It can't be brought back.", confirmLabel: "Delete invoice" });
      await settle(m, 2);
      const t = text(m.tree);
      expect(/Delete invoice INV-1\?/.test(t) && /can't be brought back/.test(t), `pop-up shows: ${t.slice(0, 160)}`);
      await button(m.tree, /^\s*Cancel\s*$/).props.onClick();
      expect((await p) === false, "Cancel did not answer No");
      p = confirmAction({ title: "Remove this balance alert?", confirmLabel: "Remove alert" });
      await settle(m, 2);
      await button(m.tree, /Remove alert/).props.onClick();
      expect((await p) === true, "the red button did not answer Yes");
      await settle(m, 2);
      expect(!/Remove this balance alert/.test(text(m.tree)), "the pop-up stayed open after answering");
    });
  });
});
