// SARIFF requirements check — every feature the README lists (and the ones the API has
// beyond it), called with the right role, plus the product decisions recorded for Sarif.
//   node tests/e2e/requirements.mjs <api-url> <api-log> <e2e-state.json>
// Runs after e2e.mjs + accuracy.mjs (uses the Ugandan bureau, its accounts and invoice).
import { readFileSync } from "node:fs";
import { client, reporter, Cur, list } from "../lib/sarif.mjs";

const BASE = process.argv[2], LOG = process.argv[3], S = JSON.parse(readFileSync(process.argv[4], "utf8"));
const { api, login } = client(BASE, LOG);
const { check, done } = reporter("REQUIREMENTS");

(async () => {
  console.log(`SARIFF requirements check — ${BASE}\n`);
  const UG = await login(S.ugOffice);
  const KE = await login({ code: "AFB-2026-0001", phone: "+254711111111", password: "Test@123" });
  const SA = await login({ code: "SA-2026-001", phone: "+254700000000", password: "Test@123" });
  const CLr = await api("POST", "/api/auth/login", null, { code: S.client.code, phoneNumber: S.client.phone, password: S.client.password });
  const CL = CLr.data?.accessToken;
  if (!check("Sign-in works for super admin, office (with SMS code) and client (no code)", UG && KE && SA && CL && !CLr.data?.requiresOtp)) return done();

  const wallets = list((await api("GET", "/api/mpesa", UG)).data);
  const MTN = wallets.find((w) => w.agentNumber === "E2E-MTN-1")?.id;
  const tx = list((await api("GET", "/api/transaction?page=1&pageSize=5", UG)).data)[0]?.id;
  const ptx = list((await api("GET", "/api/portal/transactions?page=1&pageSize=5", CL)).data)[0];
  const recs = list((await api("GET", "/api/reconciliation", UG)).data);
  const exps = list((await api("GET", "/api/expense", UG)).data);
  const today = new Date(Date.now() + 3 * 3600e3).toISOString().slice(0, 10);

  // [feature, token, path]  — README section first, then the API's extra features
  const features = [
    ["Companies: list", SA, "/api/company"], ["Companies: details", SA, `/api/company/${S.ugOffice.companyId}`], ["Companies: summaries", SA, "/api/company/summaries"],
    ["Clients: list", UG, "/api/client"], ["Clients: details", UG, `/api/client/${S.client.id}`], ["Clients: statistics", UG, "/api/client/stats"], ["Clients: statement", UG, `/api/client/${S.client.id}/statement`], ["Clients: lookup", UG, "/api/client/lookup?query=Amina"],
    ["Transactions: list", UG, "/api/transaction"], ["Transactions: details", UG, `/api/transaction/${tx}`], ["Transactions: today's summary", UG, "/api/transaction/today"], ["Transactions: recent", UG, "/api/transaction/recent"],
    ["Bank: list", UG, "/api/bank"], ["Bank: details", UG, `/api/bank/${S.bankId}`], ["Bank: statistics", UG, "/api/bank/stats"], ["Bank: statement", UG, `/api/bank/${S.bankId}/statement`],
    ["Mobile money: list", UG, "/api/mpesa"], ["Mobile money: details", UG, `/api/mpesa/${MTN}`], ["Mobile money: statistics", UG, "/api/mpesa/stats"], ["Mobile money: statement", UG, `/api/mpesa/${MTN}/statement`],
    ["Cash: list", UG, "/api/cash"], ["Cash: statistics", UG, "/api/cash/stats"], ["Cash: statement", UG, `/api/cash/statement/${Cur.UGX}`], ["Cash: by currency", UG, `/api/cash/currency/${Cur.UGX}`],
    ["Expenses: categories", UG, "/api/expense/category"], ["Expenses: list", UG, "/api/expense"], ["Expenses: statistics", UG, "/api/expense/stats"], ...(exps[0] ? [["Expenses: details", UG, `/api/expense/${exps[0].id}`]] : []),
    ["Exchange rates: current (README route)", UG, "/api/exchange-rate/current"], ["Exchange rates: history (README route)", UG, "/api/exchange-rate/history"],
    ["Exchange: rate", UG, `/api/exchange/rate?currency=${Cur.USD}`], ["Exchange: rate history", UG, "/api/exchange/rate/history"], ["Exchange: float", UG, "/api/exchange/float"], ["Exchange: float movements", UG, "/api/exchange/float/movements"],
    ["Exchange: trades", UG, "/api/exchange/transactions"], ["Exchange: today's daily sheet", UG, "/api/exchange/daily/today"], ["Exchange: daily summaries", UG, "/api/exchange/daily/summaries"], ["Exchange: profit report", UG, "/api/exchange/reports/profit"],
    ["Exchange: large-transaction report", UG, "/api/exchange/reports/large-transactions"], ["Exchange: client report", UG, `/api/exchange/reports/client/${S.client.id}`], ["Exchange: USD position", UG, "/api/exchange/position/usd"], ["Exchange: float alerts", UG, "/api/exchange/alerts"],
    ["Invoices: list", UG, "/api/invoice"], ["Invoices: details", UG, `/api/invoice/${S.invoiceId}`], 
    ["Reconciliation: list", UG, "/api/reconciliation"], ...(recs[0] ? [["Reconciliation: details", UG, `/api/reconciliation/${recs[0].id}`]] : []), ["Reconciliation: accounts", UG, "/api/reconciliation/accounts"],
    ["Reconciliation: account transactions", UG, `/api/reconciliation/account/0/${S.tillId}/transactions`], ["Reconciliation: account summary", UG, `/api/reconciliation/account/0/${S.tillId}/summary`], ["Reconciliation: expected balance", UG, `/api/reconciliation/expected-balance?accountType=0&accountId=${S.tillId}`],
    ["Reports: daily", UG, `/api/report/daily?date=${today}`], ["Reports: transactions", UG, "/api/report/transactions"], ["Reports: client balances", UG, "/api/report/client-balances"], ["Reports: account summary", UG, "/api/report/account-summary"],
    ["Dashboard", UG, "/api/dashboard"], ["Dashboard: currencies", UG, "/api/dashboard/currencies"], ["Dashboard: company", UG, "/api/dashboard/company"],
    ["Admin: dashboard", SA, "/api/admin/dashboard"], ["Admin: extended dashboard", SA, "/api/admin/dashboard/extended"], ["Admin: companies with stats", SA, "/api/admin/companies"], ["Admin: company details", SA, `/api/admin/companies/${S.ugOffice.companyId}/details`],
    ["Admin: system health", SA, "/api/admin/system/health"], ["Admin: security overview", SA, "/api/admin/security/overview"], ["Admin: security alerts", SA, "/api/admin/security/alerts"], ["Admin: IP whitelist", SA, "/api/admin/security/ip-whitelist"],
    ["Admin: financial overview", SA, "/api/admin/financials/overview"], ["Admin: payment history", SA, "/api/admin/financials/payments"], ["Admin: analytics", SA, "/api/admin/analytics/overview"],
    ["Admin: audit log", SA, "/api/admin/audit-logs"], ["Admin: extended audit log", SA, "/api/admin/audit-logs/extended"], ["Admin: audit log export", SA, "/api/admin/audit-logs/export"], ["Admin: login history", SA, "/api/admin/login-history"], ["Admin: system logs", SA, "/api/admin/system-logs"],
    ["Portal: dashboard", CL, "/api/portal/dashboard"], ["Portal: profile", CL, "/api/portal/profile"], ["Portal: transactions", CL, "/api/portal/transactions"], ...(ptx ? [["Portal: transaction", CL, `/api/portal/transactions/${ptx.id}`], ["Portal: receipt", CL, `/api/portal/transactions/${ptx.id}/receipt`]] : []),
    ["Portal: statement", CL, "/api/portal/statement"], ["Portal: statement text", CL, "/api/portal/statement/text"], ["Portal: CSV export", CL, "/api/portal/transactions/export"],
    ["Portal: alerts", CL, "/api/portal/alerts"], ["Portal: unread alerts", CL, "/api/portal/alerts/unread-count"], ["Portal: analytics", CL, "/api/portal/analytics"],
    ["Trusted devices", UG, "/api/trusted-devices"], ["Balance alerts", UG, "/api/balance-alerts"], ["Transaction PIN status", UG, "/api/transaction-pin/status"], ["Income accounts", UG, "/api/income/accounts"], ["Income summary", UG, "/api/income/summary"], ["Phone login switch", null, "/api/identity/enabled"],
  ];
  let working = 0;
  for (const [name, tok, path] of features) {
    const r = await api("GET", path, tok);
    const ok = r.status === 200 && (r.success !== false);
    if (ok) working++;
    else check(`Feature works: ${name}`, false, `${path} → ${r.status} ${r.message || (r.text || "").slice(0, 160)}`);
  }
  check(`${working} of ${features.length} listed features answer with real data`, working === features.length);

  // ---------- recorded product decisions
  const det = await api("GET", `/api/admin/companies/${S.ugOffice.companyId}/details`, SA);
  check("Base currency is per bureau, set by the super admin (Ugandan bureau = UGX)", /"baseCurrency":\s*2|"baseCurrencyCode":\s*"UGX"/.test(det.text || ""), (det.text || "").slice(0, 200));
  const keCur = await api("GET", "/api/dashboard/currencies", KE), ugCur = await api("GET", "/api/dashboard/currencies", UG);
  check("Kenyan office's currencies: KES home, no UGX unless it holds UGX", /"KES"/.test(keCur.text) && !/"UGX"/.test(keCur.text), keCur.text?.slice(0, 300));
  check("Ugandan office's currencies include KES (it needs it)", /"KES"/.test(ugCur.text) && /"UGX"/.test(ugCur.text), ugCur.text?.slice(0, 300));
  const air = await api("POST", "/api/mpesa", UG, { agentName: "Test Airtel Agent", phoneNumber: "+256752000111", agentNumber: "REQ-AIR-1", storeNumber: null, agentType: 0, openingBalance: 0, provider: 2 });
  check("Mobile money covers Airtel Money (Ugandan Airtel wallet holds UGX)", air.success && (air.data?.currency === Cur.UGX), `${air.message} ${JSON.stringify(air.data && { currency: air.data.currency, provider: air.data.provider })}`);
  const payUgx = await api("POST", "/api/admin/financials/payments", SA, { companyId: S.ugOffice.companyId, amount: 150000, currency: "UGX", paymentMethod: "Mpesa", reference: "REQ-UGX", notes: null });
  check("A subscription payment in UGX is refused (bureaus are billed in KES)", payUgx.success !== true, `${payUgx.status} ${payUgx.message}`);
  const payKes = await api("POST", "/api/admin/financials/payments", SA, { companyId: S.ugOffice.companyId, amount: 5000, currency: "KES", paymentMethod: "Mpesa", reference: "REQ-KES", notes: null });
  check("A Ugandan bureau's subscription payment is recorded in KES", payKes.success === true && payKes.data?.currency === "KES", `${payKes.status} ${payKes.message} ${payKes.data?.currency}`);
  const smsLine = readFileSync(LOG, "utf8").match(/Message to [^\n]*/)?.[0] || "";
  check("SMS texts say \"Sarif\"", /Sarif: Your verification code/.test(smsLine), smsLine);

  // ---------- documents
  // Statements and invoices are built as PDFs inside the web app (jsPDF) and the phone app
  // (expo-print); tests/browser/documents.mjs downloads them the way a person does. Here:
  // the server-side text statement and the receipt.
  const txt = await fetch(BASE + "/api/portal/statement/text", { headers: { Authorization: `Bearer ${CL}` } });
  const body = await txt.text();
  const cbal = (await api("GET", `/api/client/${S.client.id}`, UG)).data;
  const ugx = (cbal?.otherBalances || []).find((b) => b.currency === Cur.UGX)?.balance;
  check("Text statement downloads (no dates given = whole history)", txt.status === 200 && body.length > 100, `${txt.status} ${body.slice(0, 160)}`);
  check(`Text statement shows the client's balance (UGX ${ugx?.toLocaleString("en-US")})`, typeof ugx === "number" && body.replace(/\s+/g, " ").includes(ugx.toLocaleString("en-US", { minimumFractionDigits: 2 })), body.slice(0, 300));
  check("Text statement never says SARIFF (the product is Sarif; a statement carries the client's and bureau's details)", !/SARIFF/i.test(body.replace(/Sarif\b/g, "")), body.slice(0, 160));
  const stmt = await api("GET", "/api/portal/statement", CL);
  check("Statement with no dates returns the whole history (not an error)", stmt.status === 200 && list(stmt.data?.transactions || stmt.data).length > 0, `${stmt.status} ${stmt.message}`);
  if (ptx) {
    const rc = await fetch(BASE + `/api/portal/transactions/${ptx.id}/receipt`, { headers: { Authorization: `Bearer ${CL}` } });
    check("Receipt downloads for a transaction", rc.status === 200 && (await rc.arrayBuffer()).byteLength > 200, `${rc.status}`);
  }

  // ---------- recording income with the transaction PIN switched on (21 Nov): the server gate, on PostgreSQL
  const pinStatus = (await api("GET", "/api/transaction-pin/status", UG)).data;
  if (!check("The Ugandan bureau starts with the PIN off (so this test can switch it on and back off)", pinStatus && !pinStatus.isEnabled, JSON.stringify(pinStatus))) return done();
  const till = list((await api("GET", "/api/cash", UG)).data).find((c) => c.currency === Cur.UGX);
  const acct = (await api("POST", "/api/income/accounts", UG, { name: "PIN test income" })).data?.id
    ?? list((await api("GET", "/api/income/accounts", UG)).data).find((a) => a.name === "PIN test income")?.id;
  const income = (n) => api("POST", "/api/income", UG, { incomeAccountId: acct, destAccountType: 0, destAccountId: till?.id, currency: Cur.UGX, amount: n, description: "PIN test" });
  const tillBal = async () => (await api("GET", `/api/cash/${till?.id}`, UG)).data?.balance;
  const set = await api("POST", "/api/transaction-pin/set", SA, { pin: "4821", companyId: S.ugOffice.companyId });
  try {
    check("Super admin sets the bureau's PIN (it switches on)", set.success === true && (await api("GET", "/api/transaction-pin/status", UG)).data?.isEnabled === true, JSON.stringify(set));
    const b0 = await tillBal();
    const noPin = await income(1000);
    check("PIN on: income without the PIN is refused", noPin.success === false && /PIN/i.test(noPin.message || ""), `${noPin.status} ${noPin.message}`);
    const wrong = await api("POST", "/api/transaction-pin/verify", UG, { pin: "0000" });
    check("A wrong PIN is not accepted", wrong.data === false, JSON.stringify(wrong));
    const stillNo = await income(1000);
    check("…and income is still refused after a wrong PIN", stillNo.success === false, `${stillNo.status} ${stillNo.message}`);
    check("Nothing reached the till", (await tillBal()) === b0, `before ${b0}, after ${await tillBal()}`);
    const right = await api("POST", "/api/transaction-pin/verify", UG, { pin: "4821" });
    check("The right PIN is accepted", right.data === true, JSON.stringify(right));
    const ok = await income(1000);
    check("PIN on: income after the right PIN is recorded", ok.success === true, `${ok.status} ${ok.message}`);
    check("The till got UGX 1,000", (await tillBal()) === b0 + 1000, `before ${b0}, after ${await tillBal()}`);
    const again = await income(1000);
    check("One PIN approves one posting: the next income asks again", again.success === false && /PIN/i.test(again.message || ""), `${again.status} ${again.message}`);
    // M9 (fix list, 18 Dec 2026): an expense pays money out, so it takes the PIN too.
    const cat = (await api("POST", "/api/expense/category", UG, { name: `PIN test expense ${Date.now()}` })).data?.id;
    const expense = () => api("POST", "/api/expense", UG, { categoryId: cat, description: "PIN test", vendorPayee: null, amount: 700, currency: Cur.UGX,
      paymentMethod: 0, paymentAccountType: 0, paymentAccountId: till?.id, reference: null, expenseDate: new Date().toISOString() });
    const expNoPin = await expense();
    check("M9: PIN on: an expense without the PIN is refused", expNoPin.success === false && /PIN/i.test(expNoPin.message || ""), `${expNoPin.status} ${expNoPin.message}`);
    await api("POST", "/api/transaction-pin/verify", UG, { pin: "4821" });
    const expOk = await expense();
    check("M9: …and recorded after the right PIN", expOk.success === true, `${expOk.status} ${expOk.message}`);
    const bad = await api("POST", "/api/transaction-pin/verify", UG, { pin: "4821" });
    const formError = await api("POST", "/api/income", UG, { incomeAccountId: acct, destAccountType: 0, destAccountId: till?.id, currency: Cur.UGX, amount: 0 });
    const retry = await income(500);
    check("A form error hands the PIN approval back (no second PIN for the corrected entry)", bad.data === true && formError.success === false && retry.success === true, `${formError.message} / ${retry.message}`);
    if (ok.data?.id) await api("DELETE", `/api/transaction/${ok.data.id}`, UG, { reason: "PIN test" }).catch(() => {});
  } finally {
    const off = await api("POST", `/api/transaction-pin/toggle?companyId=${S.ugOffice.companyId}`, SA);
    check("PIN switched back off for the suites after this one", off.success === true && (await api("GET", "/api/transaction-pin/status", UG)).data?.isEnabled === false, JSON.stringify(off));
  }

  // ---------- cashiers: their own logins, the manager's audit, seats for billing (29 Nov), on PostgreSQL
  const { readFileSync: readLog } = await import("node:fs");
  const CO = S.ugOffice.companyId;
  const cashierPhone = `+25677${String(Date.now()).slice(-7)}`;
  const noSeat = await api("POST", "/api/staff", UG, { fullName: "Grace Nakato", phoneNumber: cashierPhone, password: "Cashier#2026" });
  check("No cashier seats yet: the manager can't add a cashier", noSeat.success === false && /no cashier seats/i.test(noSeat.message || ""), `${noSeat.status} ${noSeat.message}`);
  const seats = await api("PUT", `/api/admin/companies/${CO}/cashier-seats`, SA, { seats: 1 });
  check("Super admin gives the bureau 1 cashier seat", seats.success === true && seats.data?.seats === 1, JSON.stringify(seats));
  const officeSeats = await api("PUT", `/api/admin/companies/${CO}/cashier-seats`, UG, { seats: 50 });
  check("A bureau can't give itself seats", officeSeats.status === 403, `${officeSeats.status}`);
  const hired = await api("POST", "/api/staff", UG, { fullName: "Grace Nakato", phoneNumber: cashierPhone, password: "Cashier#2026" });
  check("The manager adds a cashier", hired.success === true && !!hired.data?.id, `${hired.status} ${hired.message}`);
  const extra = await api("POST", "/api/staff", UG, { fullName: "Second Cashier", phoneNumber: `+25678${String(Date.now()).slice(-7)}`, password: "Cashier#2026" });
  check("A second cashier needs a second seat", extra.success === false && /in use/i.test(extra.message || ""), extra.message);
  const CA = await login({ code: S.ugOffice.code, phone: cashierPhone, password: "Cashier#2026" });
  check("The cashier signs in: bureau code, her own phone, her password and her own SMS code", !!CA);
  if (CA) {
    const me = (await api("GET", "/api/staff/me", CA)).data;
    check("She is the cashier, named", me?.role === "Cashier" && me?.name === "Grace Nakato", JSON.stringify(me));
    const managerMe = (await api("GET", "/api/staff/me", UG)).data;
    check("The bureau's own login is the manager", managerMe?.role === "Manager", JSON.stringify(managerMe));
    for (const [what, method, path] of [["see the cashiers", "GET", "/api/staff"], ["open the audit", "GET", "/api/staff/audit"],
      ["change the bureau's settings", "PUT", "/api/dashboard/settings"], ["delete a client", "DELETE", `/api/client/${S.client.id}`],
      ["lock the rate", "PUT", "/api/staff/rate-lock"]]) {
      const r = await api(method, path, CA, method === "GET" || method === "DELETE" ? undefined : {});
      check(`A cashier can't ${what}`, r.status === 403, `${r.status} ${r.message || ""}`);
    }
    const clientStill = (await api("GET", `/api/client/${S.client.id}`, UG)).data;
    check("…and the client is still there", !!clientStill?.id);
    const work = await api("POST", "/api/income", CA, { incomeAccountId: acct, destAccountType: 0, destAccountId: till?.id, currency: Cur.UGX, amount: 700, description: "Cashier test" });
    check("The cashier does the day's work (records income)", work.success === true, work.message);
    const audit = (await api("GET", `/api/staff/audit?userId=${hired.data.id}&pageSize=100`, UG)).data;
    const mine = (audit?.items || []).filter((i) => i.who === "Grace Nakato");
    check("The manager's audit shows what she did, under her name", mine.some((i) => i.entityType === "Transaction") && mine.some((i) => i.action === "SignIn"), JSON.stringify((audit?.items || []).slice(0, 4)));
    check("…and nothing of hers is put under the manager", (audit?.items || []).every((i) => i.userId === hired.data.id), "");
    const txn = list((await api("GET", "/api/transaction?page=1&pageSize=5&accountType=5", UG)).data).find((t) => /Cashier test/.test(t.description || ""));
    const rec = txn ? (await api("GET", `/api/transaction/${txn.id}`, UG)).data : null;
    check("The posting itself says who posted it: her id and name", rec?.createdByUserId === hired.data.id && rec?.createdByName === "Grace Nakato", JSON.stringify({ id: rec?.createdByUserId, name: rec?.createdByName }));

    // The rate: she may set it; a big move alerts the manager (push + list, no SMS); a locked rate stops her.
    const logMark = readLog(LOG, "utf8").length;
    const moved = await api("POST", "/api/exchange/rate", CA, { buyRate: 3830, sellRate: 3880, foreignCurrency: Cur.USD });
    check("A cashier sets today's rate", moved.success === true, moved.message);
    await new Promise((r) => setTimeout(r, 500));
    const alertList = (await api("GET", "/api/staff/alerts", UG)).data;
    const rateAlert = (alertList?.items || []).find((x) => x.kind === "Rate");
    check("A move of more than 2% lands in the manager's alerts (push + list)", /Grace Nakato changed the USD rate from 3650\/3700 to 3830\/3880/.test(rateAlert?.body || "") && alertList.unread >= 1, JSON.stringify(alertList?.items?.slice(0, 2)));
    check("…and no SMS is sent for it (cost)", !/Message to [^\n]*changed the USD rate/.test(readLog(LOG, "utf8").slice(logMark)), "an SMS alert was sent");
    const cashierPeek = await api("GET", "/api/staff/alerts", CA);
    check("A cashier can't read the manager's alerts", cashierPeek.status === 403, String(cashierPeek.status));
    const readAll = await api("POST", "/api/staff/alerts/read-all", UG);
    const unreadAfter = (await api("GET", "/api/staff/alerts/unread-count", UG)).data;
    check("The manager marks the alerts read", readAll.success === true && unreadAfter === 0, JSON.stringify({ readAll, unreadAfter }));
    const lock = await api("PUT", "/api/staff/rate-lock", UG, { locked: true });
    const refused = await api("POST", "/api/exchange/rate", CA, { buyRate: 3900, sellRate: 3950, foreignCurrency: Cur.USD });
    check("The manager locks the rate: the cashier is refused", lock.success === true && refused.success === false && /locked/i.test(refused.message || ""), refused.message);
    // A negotiated rate is a rate change for one trade: refused too while locked (audit H4, 16 Dec 2026).
    const lockedCustom = await api("POST", "/api/exchange/transaction", CA, { clientId: null, exchangeType: 0, direction: 0, amount: 10, customRate: 3600, clientIdNumber: null, clientName: "Walk-in", notes: null, foreignCurrency: Cur.USD });
    check("…and so is her own rate on a trade while the rate is locked", lockedCustom.success === false && /locked/i.test(lockedCustom.message || ""), lockedCustom.message);
    await api("PUT", "/api/staff/rate-lock", UG, { locked: false });
    await api("POST", "/api/exchange/rate", UG, { buyRate: 3650, sellRate: 3700, foreignCurrency: Cur.USD });   // back for the suites after this

    // ---------- rate guards (19 Dec 2026: stress test S1, fix list N5, N1, M6, M9)
    const typo = await api("POST", "/api/exchange/rate", CA, { buyRate: 36500, sellRate: 37000, foreignCurrency: Cur.USD });
    check("S1: a cashier's rate typo (36500/37000 for 3650/3700) is refused", typo.success === false && /needs the manager/.test(typo.message || ""), typo.message);
    const fine = await api("POST", "/api/exchange/rate", CA, { buyRate: 3660, sellRate: 3710, foreignCurrency: Cur.USD });
    check("S1: …an ordinary move goes through", fine.success === true, fine.message);
    const mgrTypo = await api("POST", "/api/exchange/rate", UG, { buyRate: 4500, sellRate: 4560, foreignCurrency: Cur.USD });
    check("S1: the manager's 23% move asks to be confirmed", mgrTypo.success === false && mgrTypo.data?.confirmRequired === true, JSON.stringify(mgrTypo));
    const mgrSure = await api("POST", "/api/exchange/rate", UG, { buyRate: 4500, sellRate: 4560, foreignCurrency: Cur.USD, confirmLargeMove: true });
    check("S1: …and goes through once confirmed", mgrSure.success === true, mgrSure.message);
    await api("POST", "/api/exchange/rate", UG, { buyRate: 3650, sellRate: 3700, foreignCurrency: Cur.USD, confirmLargeMove: true });   // back
    const bankForFund = list((await api("GET", "/api/bank", UG)).data).find((x) => x.currency === Cur.UGX);
    const badBuy = await api("POST", "/api/exchange/float/fund", UG, { currency: Cur.USD, amount: 10, sourceType: 1, sourceAccountId: bankForFund?.id, purchaseRate: 36.5, notes: null });
    check("N5: a float purchase rate 99% off the mid is refused", badBuy.success === false && /away from the USD mid/.test(badBuy.message || ""), badBuy.message);
    const fairBuy = await api("POST", "/api/exchange/float/fund", UG, { currency: Cur.USD, amount: 10, sourceType: 1, sourceAccountId: bankForFund?.id, purchaseRate: 3670, notes: null });
    check("N5: …a purchase rate near the mid is taken", fairBuy.success === true, fairBuy.message);
    const profitPeek = await api("GET", "/api/exchange/reports/profit?from=2026-01-01&to=2026-12-31", CA);
    check("M6: a cashier can't read the profit report", profitPeek.status === 403, String(profitPeek.status));

    // ---------- money guards (audit of 16 Dec 2026; owner's decisions of 17 Dec)
    const tillBefore = (await api("GET", `/api/cash/${till?.id}`, UG)).data;
    const phoneBefore = (await api("GET", `/api/client/${S.client.id}`, UG)).data?.whatsAppNumber;
    for (const [what, method, path, body] of [
      ["change a till's opening balance (H1)", "PUT", `/api/cash/${till?.id}`, { openingBalance: Math.max(0, (tillBefore?.openingBalance ?? 0) - 100) }],
      ["settle profit (M3)", "POST", "/api/exchange/float/settle-profit", { currency: Cur.UGX, amount: 1, destinationType: 0, destinationAccountId: till?.id, notes: null }],
      ["change the large-transaction limit (M3)", "PUT", "/api/exchange/alerts/thresholds", { lowKesThreshold: 1, lowUsdThreshold: 1, largeTransactionThreshold: 999999999 }],
      ["set a client's password (M1)", "POST", `/api/client/${S.client.id}/reset-password`, { newPassword: "Taken#2026" }],
      ["change a client's phone (M1)", "PUT", `/api/client/${S.client.id}`, { fullName: null, email: null, whatsAppNumber: "+256701234999", idPassport: null, isActive: null }],
      ["change a client's credit limit", "PUT", `/api/client/${S.client.id}`, { fullName: null, email: null, whatsAppNumber: phoneBefore, idPassport: null, isActive: null, creditLimit: 10000000 }],
      ["set the manager's approval PIN", "PUT", "/api/staff/manager-pin", { pin: "2580", password: S.ugOffice.password }],
      ["create a balance-alert rule (M8)", "POST", "/api/balance-alerts", { clientId: S.client.id, currency: Cur.UGX, direction: 0, threshold: 1, notifyAllOfficeUsers: true }],
      ["see the trial balance", "GET", "/api/report/trial-balance", undefined],
      ["open a bank account with a balance", "POST", "/api/bank", { bankName: "Cashier Bank", accountNumber: "CB-1", accountName: "X", branchCode: null, currency: Cur.UGX, openingBalance: 5000000 }],
    ]) {
      const r = await api(method, path, CA, body);
      check(`A cashier can't ${what}`, r.status === 403, `${r.status} ${r.message || ""}`);
    }
    const tillAfter = (await api("GET", `/api/cash/${till?.id}`, UG)).data;
    check("…and the till, the client's phone and credit are as they were", tillAfter?.balance === tillBefore?.balance && tillAfter?.openingBalance === tillBefore?.openingBalance, JSON.stringify({ before: tillBefore?.balance, after: tillAfter?.balance }));
    const clientNow = (await api("GET", `/api/client/${S.client.id}`, UG)).data;
    check("…(the client keeps the phone and the default limit, UGX 2,800,000)", clientNow?.whatsAppNumber === phoneBefore && clientNow?.creditLimit === 2800000 && clientNow?.creditLimitIsDefault === true, JSON.stringify({ phone: clientNow?.whatsAppNumber, limit: clientNow?.creditLimit }));
    const sameClient = await api("PUT", `/api/client/${S.client.id}`, CA, { fullName: clientNow?.fullName, email: null, whatsAppNumber: phoneBefore, idPassport: null, isActive: null });
    check("A cashier still edits a client's other details", sameClient.success === true, sameClient.message);
    const credit = await api("PUT", `/api/client/${S.client.id}`, UG, { fullName: null, email: null, whatsAppNumber: phoneBefore, idPassport: null, isActive: null, creditLimit: 10000000 });
    const tooHigh = await api("PUT", `/api/client/${S.client.id}`, UG, { fullName: null, email: null, whatsAppNumber: phoneBefore, idPassport: null, isActive: null, creditLimit: 28000001 });
    const creditBack = await api("PUT", `/api/client/${S.client.id}`, UG, { fullName: null, email: null, whatsAppNumber: phoneBefore, idPassport: null, isActive: null, creditLimit: 2800000 });
    check("The manager raises a client's credit limit (up to UGX 28,000,000), and lowers it", credit.data?.creditLimit === 10000000 && credit.data?.creditLimitIsDefault === false
      && tooHigh.success === false && creditBack.data?.creditLimit === 2800000, `${credit.message} / ${tooHigh.message} / ${creditBack.message}`);

    // Credit limits (owner, 18 Dec 2026): past the limit a cashier needs the manager's approval PIN.
    // The borrower gets a small limit (UGX 20,000) so the whole flow fits in the cash the till
    // already holds: a till's opening can't be raised once it has postings (S3, 19 Dec 2026).
    const made = await api("POST", "/api/client", UG, { fullName: "Credit Borrower", whatsAppNumber: "+256701234777", email: null, idPassport: null, clientType: 0, password: "Borrow#2026", openingBalanceKES: 0, openingBalanceUSD: 0, openingBalanceHome: 0 });
    const borrower = made.data;
    const small = await api("PUT", `/api/client/${borrower?.id}`, UG, { fullName: null, email: null, whatsAppNumber: "+256701234777", idPassport: null, isActive: null, creditLimit: 20000 });
    check("A new client for the credit test, with a UGX 20,000 limit", !!borrower?.id && small.data?.creditLimit === 20000, `${made.status} ${made.message} / ${small.message}`);
    const pay = (amount, tok, managerPin) => api("POST", "/api/transaction", tok, { transactionType: 0, sourceAccountType: 3, sourceAccountId: borrower?.id, destAccountType: 0, destAccountId: till?.id,
      amount, currency: Cur.UGX, counterAmount: null, counterCurrency: null, description: "Credit test", notes: null, exchangeRate: null, paymentMethod: 0, ...(managerPin ? { managerPin } : {}) });
    const within = await pay(20000, CA);
    check("A cashier pays a client out up to their limit (UGX 20,000) with no approval", within.success === true, within.message);
    const past = await pay(1000, CA);
    check("…one shilling more is refused, with the numbers for the approval screen", past.status === 400 && past.data?.code === "CREDIT_LIMIT" && past.data?.wouldOwe === 21000 && past.data?.limit === 20000
      && past.data?.over === 1000 && past.data?.managerPinSet === false, JSON.stringify(past));
    const badPw = await api("PUT", "/api/staff/manager-pin", UG, { pin: "2580", password: "not-it" });
    const setPin = await api("PUT", "/api/staff/manager-pin", UG, { pin: "2580", password: S.ugOffice.password });
    check("The manager sets an approval PIN with the bureau password (a wrong password is refused)", badPw.success === false && setPin.success === true, `${badPw.message} / ${setPin.message}`);
    const wrongPin = await pay(1000, CA, "1111");
    check("A wrong manager PIN is refused, and nothing is posted", wrongPin.status === 400 && wrongPin.data?.managerPinRejected === true && /isn't the manager's PIN/.test(wrongPin.message || ""), JSON.stringify(wrongPin));
    const approved = await pay(1000, CA, "2580");
    const borrowerNow = (await api("GET", `/api/client/${borrower?.id}`, UG)).data;
    check("With the manager's PIN it goes through: the client owes UGX 21,000", approved.success === true && borrowerNow?.creditOwed === 21000, `${approved.message} / ${borrowerNow?.creditOwed}`);
    await new Promise((r) => setTimeout(r, 300));
    const creditAlerts = list((await api("GET", "/api/staff/alerts", UG)).data?.items).filter((x) => x.kind === "Credit").map((x) => x.title);
    check("The manager hears of the approval and of the wrong PIN", creditAlerts.some((t) => /past their credit limit/.test(t)) && creditAlerts.some((t) => /Wrong manager PIN/.test(t)), JSON.stringify(creditAlerts));
    const mgrPast = await pay(1000, UG);
    check("The manager posts past the limit without a PIN", mgrPast.success === true, mgrPast.message);
    // Back as it was for the suites after this: the client repays in full.
    await api("POST", "/api/transaction", UG, { transactionType: 1, sourceAccountType: 3, sourceAccountId: borrower?.id, destAccountType: 0, destAccountId: till?.id,
      amount: 22000, currency: Cur.UGX, counterAmount: null, counterCurrency: null, description: "Credit test repaid", notes: null, exchangeRate: null, paymentMethod: 0 });

    // A float withdrawal: allowed, and the manager hears of it (owner, 17 Dec 2026).
    const funded = await api("POST", "/api/exchange/float/fund", UG, { currency: Cur.UGX, amount: 1000, sourceType: 0, sourceAccountId: till?.id, purchaseRate: null, notes: "Guard test" });
    const withdrew = await api("POST", "/api/exchange/float/withdraw", CA, { currency: Cur.UGX, amount: 1000, destinationType: 0, destinationAccountId: till?.id, notes: "Guard test" });
    await new Promise((r) => setTimeout(r, 300));
    const floatAlert = list((await api("GET", "/api/staff/alerts", UG)).data?.items).find((x) => x.kind === "Float");
    check("A cashier withdraws from the float, and the manager gets an alert", funded.success === true && withdrew.success === true && /Grace Nakato withdrew UGX 1,000/.test(floatAlert?.title || ""), `${funded.message} / ${withdrew.message} / ${floatAlert?.title}`);

    // Deleting an expense is a reversal: the manager's call (owner, 22 Dec 2026), and it needs a reason.
    const expId = exps[0]?.id ?? "00000000-0000-0000-0000-000000000000";
    const byCashier = await api("DELETE", `/api/expense/${expId}?reason=${encodeURIComponent("entered twice")}`, CA);
    check("A cashier can't delete an expense (manager only, 22 Dec decision)", byCashier.status === 403, `${byCashier.status} ${byCashier.message}`);
    const noReason = await api("DELETE", `/api/expense/${expId}`, UG);
    check("An expense can't be deleted without a reason (M5)", noReason.success === false && /why/i.test(noReason.message || ""), `${noReason.status} ${noReason.message}`);

    // Switched off: out on the next request, and billing still counts her this month.
    const offStaff = await api("PUT", `/api/staff/${hired.data.id}`, UG, { isActive: false });
    const after = await api("GET", "/api/staff/me", CA);
    check("Switched off by the manager: her next request is refused", offStaff.success === true && after.status === 401, `${offStaff.message} / ${after.status}`);
    const usage = list((await api("GET", "/api/admin/cashier-seats", SA)).data).find((u) => u.companyId === CO);
    check("Super admin sees the seats: 1 paid, 0 on now, 1 at most this month (what to bill)", usage?.seats === 1 && usage?.active === 0 && usage?.peakThisMonth === 1, JSON.stringify(usage));
  }

  // ---------- stress test S7–S9 (19 Dec 2026)
  {
    const deposit = (clientId, amount, extra) => api("POST", "/api/transaction", UG, { transactionType: 1, sourceAccountType: 3, sourceAccountId: clientId, destAccountType: 0, destAccountId: till?.id,
      amount, currency: Cur.UGX, counterAmount: null, counterCurrency: null, description: "Stress deposit", notes: null, transactionDate: null, reference: null }, extra);
    const people = [];
    for (let i = 0; i < 21; i++) {
      const c = await api("POST", "/api/client", UG, { fullName: `Stress Client ${"ABCDEFGHIJKLMNOPQRSTUVWXYZ"[i]}`, whatsAppNumber: `+2567019${String(100000 + i).slice(1)}`, email: null, idPassport: null, clientType: 0, password: "Stress#2026", openingBalanceKES: 0, openingBalanceUSD: 0, openingBalanceHome: 0 });
      if (c.data?.id) people.push(c.data.id); else if (i === 0) check("S7: the stress clients can be made", false, `${c.status} ${c.message}`);
    }
    const tillBefore = (await api("GET", `/api/cash/${till?.id}`, UG)).data?.balance;
    const all = await Promise.all(people.map((id) => deposit(id, 1000)));
    const refused = all.filter((r) => r.success !== true);
    check(`S7: ${people.length} deposits into one till at the same moment all go through (the server retries a clash)`, people.length === 21 && refused.length === 0,
      refused.map((r) => `${r.status} ${r.message}`).join(" | "));
    const tillAfter = (await api("GET", `/api/cash/${till?.id}`, UG)).data?.balance;
    check("S7: …and the till went up by exactly UGX 21,000", Math.round((tillAfter - tillBefore) * 100) === 2100000, `${tillBefore} → ${tillAfter}`);

    const key = crypto.randomUUID();
    const s8a = await deposit(people[0], 700, { "Idempotency-Key": key });
    const s8b = await deposit(people[0], 7000, { "Idempotency-Key": key });
    check("S8: the same request key with a different amount is refused, not answered with the first", s8a.success === true && s8b.status === 422 && /different details/.test(s8b.message || ""), `${s8a.message} / ${s8b.status} ${s8b.message}`);

    const s9a = await deposit(people[1], 900, { "Idempotency-Key": "" });
    const s9b = await deposit(people[1], 900, { "Idempotency-Key": "" });
    check("S9: with no request key, the identical deposit a moment later is refused as a repeat", s9a.success === true && s9b.status === 409 && /was made \d+ seconds? ago/.test(s9b.message || ""), `${s9a.message} / ${s9b.status} ${s9b.message}`);
  }
  done();
})().catch((e) => { check("requirements check crashed", false, e.stack); done(); });
