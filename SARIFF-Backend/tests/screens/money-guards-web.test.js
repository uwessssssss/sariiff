// Web: money guards (audit of 16 Dec 2026; owner, 17 Dec: "your decision on 1 is right", "Yes"
// to credit clients). The server refuses these to a cashier; the screens stop offering them, and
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

  await proof("MGW3", "The manager allows a client credit from the edit screen; a cashier can't, nor change the phone", async (expect) => { await withBrowser(async () => {
    const { EditModal } = app("components/office/clients/sections/EditModal");
    const client = { id: "cl1", code: "CL-1", fullName: "Amina Wanjiru", whatsAppNumber: "+256700000001", email: "", idPassport: "", isActive: true, clientType: 1, allowCredit: false,
      netMovementKES: 0, openingBalanceKES: 0, otherBalances: [] };
    const make = (sets) => vm({ selectedClient: client, showEditModal: true, allowedCurrencies: [0], homeCurrency: 0, samples: { phoneCompact: "0700000000" }, isSubmitting: false,
      editFormData: { fullName: client.fullName, whatsAppNumber: client.whatsAppNumber, email: "", idPassport: "", isActive: true, allowCredit: false },
      setEditFormData: (d) => sets.push(d) });
    const credit = (t) => find(t, (e) => tag(e) === "button" && e.props.role === "switch" && e.props["aria-label"] === "Allow credit")[0];
    await as(cashier, async () => {
      const t = mount(EditModal, { vm: make([]) }).tree;
      const phone = byId(t, "edit-whatsApp");
      expect(phone && phone.props.readOnly === true, "a cashier can type a new login phone for the client");
      const sw = credit(t);
      expect(sw && sw.props.disabled === true, "a cashier can switch the client's credit (or there is no credit switch)");
    });
    await as(manager, async () => {
      const sets = [];
      const t = mount(EditModal, { vm: make(sets) }).tree;
      const sw = credit(t);
      expect(!!sw && !sw.props.disabled, "the manager has no credit switch");
      if (!sw) return;
      sw.props.onClick();
      expect(sets.some((d) => d.allowCredit === true), `switching credit on set: ${JSON.stringify(sets)}`);
      expect(byId(t, "edit-whatsApp").props.readOnly !== true, "the manager can't change the phone");
    });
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
