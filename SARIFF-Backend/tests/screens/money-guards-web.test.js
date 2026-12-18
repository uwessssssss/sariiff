// Web: money guards (audit of 16 Dec 2026; owner, 17 Dec: "your decision on 1 is right", "Yes"
// to credit clients; 18 Dec: credit limits). The server refuses these to a cashier; the screens stop offering them, and
// ask for what the server now needs. Every test fails on the screens before (0915d3d).
//   node money-guards-web.test.js <web>
const { suite, app, mount, text, find, tag, tick, proof, server, world, withBrowser, vm, WEB } = require("./kit");

// The till cards import the PDF statement, whose library can't load outside a browser: stand it in.
for (const name of ["jspdf", "jspdf-autotable"]) {
  try {
    const at = require.resolve(name, { paths: [WEB] });
    const stub = function () {};
    require.cache[at] = { id: at, filename: at, loaded: true, exports: Object.assign(stub, { default: stub, jsPDF: stub, __esModule: true }) };
  } catch { /* not installed: nothing to stand in */ }
}

const bare = (url) => String(url).split("?")[0];
const settle = async (m, n = 4) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const button = (tree, re) => find(tree, (e) => tag(e) === "button" && re.test(text(e) + " " + (e.props.title || "") + " " + (e.props["aria-label"] || "")))[0];
const byId = (tree, id) => find(tree, (e) => e.props && e.props.id === id)[0];
const cashier = { user: { staffRole: "Cashier" } };
const manager = { user: { staffRole: null } };
const as = async (who, f) => { world.context = who; try { await f(); } finally { world.context = undefined; } };
const noPin = (url) => (bare(url).endsWith("/api/transaction-pin/status") ? { isEnabled: false, hasPin: false } : undefined);

suite(async () => {
  await proof("MGW1", "Deleting an expense asks why, and the reason reaches the server", async (expect) => { await withBrowser(async () => {
    const { deleteExpense } = app("lib/api/expenses");
    await deleteExpense("e1", "paid twice");
    const sent = server.requests.find((r) => r.method === "DELETE");
    expect(sent && /\/api\/expense\/e1\?reason=paid%20twice$/.test(sent.url), `sent: ${sent && sent.url}`);

    server.reply(noPin);
    const called = [];
    const { DeleteModal } = app("components/office/expenses/sections/DeleteModal");
    const m = mount(DeleteModal, { vm: vm({ showDeleteModal: true, isDeleting: false, expenseToDelete: { id: "e1", description: "December rent", reference: "INV-1", currency: "KES", amount: 20000 },
      handleDeleteExpense: (reason) => called.push(reason) }) });
    const reason = byId(m.tree, "expense-delete-reason");
    expect(!!reason, "the delete pop-up has no reason box");
    const del = button(m.tree, /Delete Expense/);
    expect(del && del.props.disabled === true, "Delete is pressable with no reason");
    if (!reason) return;
    reason.props.onChange({ target: { value: "paid twice" } });
    m.render();
    await button(m.tree, /Delete Expense/).props.onClick();
    await settle(m);
    expect(called.length === 1 && called[0] === "paid twice", `deleted with: ${JSON.stringify(called)}`);
  }); });

  await proof("MGW2", "A cashier sees no Edit or Delete on a till (opening balance, removal); the manager does", async (expect) => { await withBrowser(async () => {
    const { CashSection } = app("components/office/cash/sections/CashSection");
    const props = { vm: vm({ cashAccounts: [{ id: "c1", currency: 0, balance: 5000000, openingBalance: 5000000, totalDebit: 0, totalCredit: 0, netMovement: 0, createdAt: "2026-12-01T08:00:00Z" }], missingCurrencies: [], allCurrenciesAdded: true, statementCurrency: null,
      getCurrencyName: () => "KES", getCurrencySymbol: () => "KES" }) };
    await as(cashier, async () => {
      const t = mount(CashSection, props).tree;
      expect(!button(t, /^\s*Edit\b|Edit Cash/) && !button(t, /Delete/), "a cashier is offered Edit/Delete on the till");
    });
    await as(manager, async () => {
      const t = mount(CashSection, props).tree;
      expect(!!button(t, /Edit/) && !!button(t, /Delete/), "the manager lost Edit/Delete on the till");
    });
  }); });

  await proof("MGW3", "Credit limits (18 Dec): the manager raises a client's limit in one tap; a cashier sees the meter only, and can't change the phone", async (expect) => { await withBrowser(async () => {
    const { EditModal } = app("components/office/clients/sections/EditModal");
    const client = { id: "cl1", code: "CL-1", fullName: "Amina Wanjiru", whatsAppNumber: "+256700000001", email: "", idPassport: "", isActive: true, clientType: 1,
      creditLimit: 100000, creditLimitIsDefault: true, creditOwed: 85000, netMovementKES: 0, openingBalanceKES: 0, otherBalances: [] };
    const make = () => vm({ selectedClient: client, showEditModal: true, allowedCurrencies: [0], homeCurrency: 0, samples: { phoneCompact: "0700000000" }, isSubmitting: false,
      editFormData: { fullName: client.fullName, whatsAppNumber: client.whatsAppNumber, email: "", idPassport: "", isActive: true },
      setEditFormData: () => {}, setSelectedClient: () => {}, fetchClients: () => {} });
    const preset = (t, label) => find(t, (e) => tag(e) === "button" && text(e).trim() === label)[0];
    await as(cashier, async () => {
      const t = mount(EditModal, { vm: make() }).tree;
      const phone = byId(t, "edit-whatsApp");
      expect(phone && phone.props.readOnly === true, "a cashier can type a new login phone for the client");
      expect(/Near the limit/.test(text(t)) && /KES 15,000/.test(text(t)), "the meter should show near the limit with KES 15,000 room left");
      expect(!preset(t, "500k"), "a cashier is offered a limit button");
    });
    await as(manager, async () => {
      server.clear();
      server.reply((url, body, method) => noPin(url) ?? (bare(url).endsWith("/api/client/cl1") && method === "PUT" ? { ...client, creditLimit: 500000, creditLimitIsDefault: false } : undefined));
      const m = mount(EditModal, { vm: make() });
      const b = preset(m.tree, "500k");
      expect(!!b && !b.props.disabled, "the manager has no one-tap 500k limit");
      if (!b) return;
      b.props.onClick();
      await settle(m);
      const sent = server.requests.find((r) => r.method === "PUT" && bare(r.url).endsWith("/api/client/cl1"));
      expect(sent && sent.body && sent.body.creditLimit === 500000, `the limit sent: ${JSON.stringify(sent && sent.body)}`);
      expect(byId(m.tree, "edit-whatsApp").props.readOnly !== true, "the manager can't change the phone");
    });
  }); });

  await proof("MGW7", "Past a client's limit the cashier sees what they'd owe and how far over, and the manager's 4-digit PIN is sent with the posting", async (expect) => { await withBrowser(async () => {
    let ManagerApprovalModal;
    try { ({ ManagerApprovalModal } = app("components/office/credit/ManagerApprovalModal")); } catch { /* not there before 18 Dec */ }
    expect(!!ManagerApprovalModal, "there is no manager approval screen: past the limit the cashier only gets a refusal");
    if (!ManagerApprovalModal) return;
    const refusal = { code: "CREDIT_LIMIT", clientId: "cl1", clientName: "Amina Wanjiru", currency: 0, wouldOwe: 112000, limit: 100000, over: 12000, unvalued: [], managerPinSet: true, managerPinRejected: false };
    const sentPins = [];
    const m = mount(ManagerApprovalModal, { refusal, onApprove: async (pin) => { sentPins.push(pin); }, onClose: () => {} });
    const t = text(m.tree);
    expect(/Amina Wanjiru/.test(t) && /KES 112,000/.test(t) && /KES 100,000/.test(t) && /KES 12,000/.test(t), `the numbers aren't all shown: ${t.slice(0, 300)}`);
    const boxes = find(m.tree, (e) => tag(e) === "input" && /PIN digit/.test(e.props["aria-label"] || ""));
    expect(boxes.length === 4, `PIN boxes: ${boxes.length}`);
    for (const [i, d] of ["2", "5", "8", "0"].entries()) { await find(m.render() || m.tree, (e) => tag(e) === "input" && e.props["aria-label"] === `PIN digit ${i + 1}`)[0].props.onChange({ target: { value: d } }); await tick(5); m.render(); }
    expect(sentPins.join() === "2580", `PIN sent: ${JSON.stringify(sentPins)}`);
    const none = mount(ManagerApprovalModal, { refusal: { ...refusal, managerPinSet: false }, onApprove: async () => {}, onClose: () => {} });
    expect(/hasn.t set an approval PIN/.test(text(none.tree)), "no word that the manager has no PIN yet");
  }); });

  await proof("MGW4", "A cashier can't add, pause or remove balance alerts (the manager's watch on money)", async (expect) => { await withBrowser(async () => {
    const { BalanceAlertsPanel } = app("components/office/clients/sections/BalanceAlertsPanel");
    server.reply((url) => (bare(url).endsWith("/api/balance-alerts") ? [{ id: "r1", clientId: "cl1", currency: 0, direction: 0, threshold: 1000, isActive: true, lastTriggeredAt: null }] : undefined));
    const props = { clientId: "cl1", clientName: "Amina", currencies: [0], homeCurrency: 0 };
    await as(cashier, async () => {
      const m = mount(BalanceAlertsPanel, props);
      await settle(m);
      expect(/KES balance below/.test(text(m.tree)), "the cashier should still see the alerts");
      expect(!button(m.tree, /^\s*Pause\s*$/) && !button(m.tree, /Remove alert/) && !button(m.tree, /\bAdd\b/), "a cashier is offered Pause/Remove/Add");
    });
    await as(manager, async () => {
      const m = mount(BalanceAlertsPanel, props);
      await settle(m);
      expect(!!button(m.tree, /^\s*Pause\s*$/) && !!button(m.tree, /\bAdd\b/), "the manager lost the alert controls");
    });
  }); });

  await proof("MGW5", "A cashier's new client opens at zero: no opening-balance boxes (the server refuses them)", async (expect) => { await withBrowser(async () => {
    const { AddClientPanel } = app("components/office/clients/sections/AddClientPanel");
    const props = { vm: vm({ showAddClient: true, homeCurrency: 0, currencyOk: () => true, isSubmitting: false, samples: { phoneCompact: "0700000000", phone: "+254700000000" },
      formData: { fullName: "", whatsAppNumber: "", email: "", idPassport: "", clientType: 1, password: "", openingBalanceKES: 0, openingBalanceUSD: 0, openingBalanceHome: 0 } }) };
    await as(cashier, async () => {
      const t = mount(AddClientPanel, props).tree;
      expect(!byId(t, "ob-openingBalanceUSD") && !byId(t, "ob-openingBalanceKES"), "a cashier is offered opening balances");
    });
    await as(manager, async () => {
      const t = mount(AddClientPanel, props).tree;
      expect(!!byId(t, "ob-openingBalanceUSD"), "the manager lost the opening balance");
    });
  }); });

  await proof("MGW6", "The correction can take client-account profit out of the float's unsettled profit on its own", async (expect) => { await withBrowser(async () => {
    const { AccountExchangeCorrection } = app("components/super-admin/sections/AccountExchangeCorrection");
    server.reply((url, _b, method) => (method === "POST" ? [{ companyId: "co-1", companyName: "Kampala Forex", exchangesCorrected: 0, codes: [], profitBefore: 0, profitAfter: 0,
      floatHomeChange: 0, foreignStockChange: "", warning: null, settleableProfitRemoved: 12800 }] : undefined));
    const m = mount(AccountExchangeCorrection, {});
    await button(m.tree, /^\s*Preview\s*$/).props.onClick();
    await settle(m);
    expect(/12,800/.test(text(m.tree)), `the preview doesn't show the profit removed: ${text(m.tree).slice(0, 400)}`);
    expect(!!button(m.tree, /Apply correction \(1 bureau\)/), "there is no Apply for a bureau with only profit to take out");
  }); });
});
