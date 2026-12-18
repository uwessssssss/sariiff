// Web: audit group 3, design (audit of 16 Dec 2026; owner, 18 Dec: "Go"). H10, M23, M24, M26, M0.
// Every test fails on the screens before (dec2257).
//   node design-web.test.js <web>
const { suite, app, mount, mountHook, text, find, tag, tick, proof, server, world, toasts, vm, withBrowser } = require("./kit");

// The invoice hook imports the PDF library, which can't load outside a browser: stand it in.
for (const name of ["jspdf", "jspdf-autotable"]) {
  try {
    const at = require.resolve(name, { paths: [require("./kit").WEB] });
    const stub = function () {};
    require.cache[at] = { id: at, filename: at, loaded: true, exports: Object.assign(stub, { default: stub, jsPDF: stub, __esModule: true }) };
  } catch { /* not installed: nothing to stand in */ }
}

const button = (tree, re) => find(tree, (e) => tag(e) === "button" && re.test(text(e) + " " + (e.props.title || "") + " " + (e.props["aria-label"] || "")))[0];
const cashier = { user: { staffRole: "Cashier" } };
const manager = { user: { staffRole: null } };
const tryApp = (p) => { try { return app(p); } catch { return null; } };

suite(async () => {
  await proof("DW1", "H10: pressing Create Invoice twice makes one invoice and says so once", async (expect) => { await withBrowser(async () => {
    server.reply((url, body, method) => (method === "POST" && /\/api\/invoice/.test(url) ? { id: "inv-1", invoiceNumber: "INV-1" } : /\/api\/invoice/.test(url) ? [] : undefined));
    const h = mountHook(app("components/office/invoices/useInvoiceManagement").useInvoiceManagement);
    await tick(20); h.render();
    h.api.setFormData({ ...h.api.formData, clientName: "Amina Traders", items: [{ description: "Exchange service", quantity: 1, unitPrice: 500 }] });
    await tick(5); h.render();
    toasts.length = 0; server.requests.length = 0;
    const a = h.api.handleCreateInvoice(); const b = h.api.handleCreateInvoice();
    await Promise.all([a, b]); await tick(20);
    const created = toasts.filter(([k, m]) => k === "success" && /Invoice created/.test(m)).length;
    const posts = server.requests.filter((r) => r.method === "POST" && /\/api\/invoice/.test(r.url)).length;
    expect(posts === 1 && created === 1, `posts ${posts}, "created" messages ${created}`);
  }); });

  await proof("DW2", "M23: a cashier isn't offered Delete on banks, mobile money or a client; the manager is", async (expect) => {
    const bank = { id: "b1", bankName: "KCB", accountName: "Main", accountNumber: "001", currency: 0, balance: 0, netMovement: 0, openingBalance: 0, isActive: true };
    const agent = { id: "m1", agentName: "Till 1", agentNumber: "5555", phoneNumber: "0711", currency: 0, balance: 0, netMovement: 0, openingBalance: 0, provider: 0, isActive: true };
    const page = { indexOfFirstAccount: 0, indexOfLastAccount: 1, accountsCurrentPage: 1, totalAccountPages: 1, indexOfFirstAgent: 0, indexOfLastAgent: 1, agentsCurrentPage: 1, totalAgentPages: 1,
      getCurrencyName: () => "KES", getCurrencySymbol: () => "KES" };
    const { AccountsTable } = app("components/office/banks/sections/AccountsTable");
    const { AgentsTable } = app("components/office/mpesa/sections/AgentsTable");
    const deletes = (who) => {
      world.context = who;
      try {
        const b = mount(AccountsTable, { vm: vm({ ...page, currentAccounts: [bank], filteredAccounts: [bank] }) });
        const m = mount(AgentsTable, { vm: vm({ ...page, currentAgents: [agent], filteredAgents: [agent] }) });
        return [!!button(b.tree, /^\s*Delete\s*$/), !!button(m.tree, /^\s*Delete\s*$/)];
      } finally { world.context = undefined; }
    };
    const c = deletes(cashier), mg = deletes(manager);
    expect(!c[0] && !c[1], `cashier sees Delete: bank ${c[0]}, mobile money ${c[1]}`);
    expect(mg[0] && mg[1], `manager lost Delete: bank ${mg[0]}, mobile money ${mg[1]}`);
    const src = require("fs").readFileSync(require("path").join(require("./kit").SRC, "components/office/clients/sections/EditModal.tsx"), "utf8");
    expect(/\{isManager && \(\s*<button[^>]*>[\s\S]{0,300}Delete client/.test(src), "the client pop-up offers Delete client to a cashier");
  });

  await proof("DW3", "M24: one amount box: no \"e\", no wheel, no \".00\" for UGX", async (expect) => {
    const box = tryApp("components/ui/AmountInput");
    expect(!!box, "there is no shared amount box");
    if (!box) return;
    expect(box.cleanAmount("1e5", 2) === "15", `"1e5" → ${box.cleanAmount("1e5", 2)}`);
    expect(box.cleanAmount("1,500.567", 2) === "1500.56", `"1,500.567" → ${box.cleanAmount("1,500.567", 2)}`);
    expect(box.cleanAmount("2400000.50", box.amountDecimals(2)) === "2400000", `UGX → ${box.cleanAmount("2400000.50", box.amountDecimals(2))}`);
    let got = null;
    const m = mount(box.AmountInput, { value: "", onValueChange: (v) => { got = v; }, currency: 2 });
    const input = find(m.tree, (e) => tag(e) === "input")[0];
    expect(input && input.props.type === "text" && input.props.placeholder === "0", `UGX box: type ${input && input.props.type}, placeholder ${input && input.props.placeholder}`);
    input.props.onChange({ target: { value: "12e3.5" } });
    expect(got === "123", `typed "12e3.5" gave ${got}`);
    const fs = require("fs"), path = require("path"), SRC = require("./kit").SRC;
    for (const f of ["components/office/transaction-form/TransactionForm.tsx", "components/office/exchange/parts/NewExchangeModal.tsx", "components/office/exchange/parts/FundFloatModal.tsx", "components/office/exchange/parts/DayCloseModal.tsx"]) {
      const s = fs.readFileSync(path.join(SRC, f), "utf8");
      expect(/<AmountInput/.test(s) && !/type="number"\s*\n\s*value=\{(amount|kesCount|usdCount)\}/.test(s), `${f} still has a number box for the amount`);
    }
    const a11y = app("components/A11yManager");
    expect(typeof a11y.numberBoxKeyGuard === "function", "the other number boxes still take \"e\"");
    if (typeof a11y.numberBoxKeyGuard === "function") {
      let stopped = false;
      a11y.numberBoxKeyGuard({ key: "e", target: { tagName: "INPUT", type: "number" }, preventDefault: () => { stopped = true; } });
      expect(stopped, "\"e\" in a number box isn't stopped");
    }
  });

  await proof("DW4", "M26: a crash screen says what to do, not the raw error", async (expect) => {
    for (const area of ["office", "client", "admin"]) {
      const Page = app(`app/${area}/error`).default;
      const m = mount(Page, { error: Object.assign(new Error("Cannot read properties of undefined (reading 'items')"), { digest: "abc123" }), reset: () => {} });
      const t = text(m.tree);
      expect(!/Cannot read properties/.test(t) && /Try again/i.test(t) && /abc123/.test(t), `${area}: ${t.slice(0, 200)}`);
    }
  });

  await proof("DW5", "M0: one money format: code first, cents except UGX, the same on every screen", async (expect) => {
    const { formatMoney, formatCurrency } = app("lib/api");
    const portal = app("components/client-portal/helpers");
    const cases = [
      [formatMoney(1500.4, 0), "KES 1,500.40"], [formatMoney(-300, "KES"), "-KES 300.00"], [formatMoney(2400000.6, 2), "UGX 2,400,001"],
      [formatCurrency(7750, 1), "USD 7,750.00"], [formatCurrency(1500, 0), "KES 1,500.00"], [formatCurrency(2400000, 2), "UGX 2,400,000"],
      [portal.formatCurrency(1500, 0), "KES 1,500.00"], [portal.formatCurrency(2400000, 2), "UGX 2,400,000"], [formatMoney(-0.001, 0), "KES 0.00"],
    ];
    const wrong = cases.filter(([got, want]) => got.replace(/\u00a0/g, " ") !== want);
    expect(wrong.length === 0, `wrong: ${wrong.map(([g, w]) => `${g} (want ${w})`).join("; ")}`);
  });
});
