// The 22 Dec findings again, black-box, then new attacks around the fixes, then races.
//   node attack.mjs <api> <api-log> <database> <out.json>
import { readFileSync } from "node:fs";
import { api, bureau, trade, post, txn, expense, flt, tb, tbBad, sql, check, note, finish, alerts, admin, tillOf, bankOf, clientBal, Cur, Acc, Txn, list, r2, near, cur, day, sleep, phone, login } from "./kit.mjs";
const { UGX, KES, USD, EUR } = Cur;
const ROOT = new URL("../../../", import.meta.url);
// The apps' own conversion, lifted from their source, so this posts what a cashier's screen posts.
const lift = (p) => { const s = readFileSync(new URL(p, ROOT), "utf8"), i = s.indexOf("function convertAmount("), j = s.indexOf("\n}", i) + 2; return new Function("currencyDecimals", "Currency", `${s.slice(i, j).replace(/: number/g, "")}; return convertAmount;`)((c) => (c === UGX ? 0 : 2), Cur); };
const isoAgo = (d) => new Date(Date.now() - d * 864e5).toISOString();
(async () => {
  const K = await bureau("Recheck Kenya", KES, { cashiers: 2 }), U = await bureau("Recheck Uganda", UGX, { cashiers: 2, foreign: [USD, EUR, KES] });
  const dep = (B, tok, n, more) => post(tok, txn(Txn.Credit, 3, B.clients[0], 0, B.till[B.home], n, B.home, "Deposit", more));
  // ---- F1
  const f1 = [await dep(K, K.C[0], 100, { transactionDate: isoAgo(40) }), await dep(K, K.C[0], 100, { transactionDate: new Date(Date.now() + 20 * 3600e3).toISOString() }), await expense(K, K.C[0], 100, { expenseDate: isoAgo(3) }), await dep(K, K.M, 100, { transactionDate: new Date(Date.now() + 26 * 3600e3).toISOString() })];
  check("F1", "A cashier can't post into the past or tomorrow; nobody into tomorrow", f1.every((r) => !r.success), f1.map((r) => `${r.success} ${r.message}`).join(" | "));
  check("F1b", "The manager can still back-date a deposit", (await dep(K, K.M, 100, { transactionDate: isoAgo(2) })).success);
  const inc = (await api("POST", "/api/income/accounts", K.M, { name: "Stress fees" })).data?.id;
  const incR = await api("POST", "/api/income", K.C[0], { incomeAccountId: inc, destAccountType: 0, destAccountId: K.till[KES], currency: KES, amount: 100, date: isoAgo(5) });
  check("F1c", "Other income follows the same date rule for a cashier", !incR.success, `income dated 5 days back: ${incR.success} ${incR.message}`);
  // ---- F2
  await api("POST", "/api/transaction-pin/set", await admin(), { pin: "4826", companyId: U.id });
  let last; for (let i = 0; i < 6; i++) last = await api("POST", "/api/transaction-pin/verify", U.C[0], { pin: "0000" });
  const others = [await api("POST", "/api/transaction-pin/verify", U.C[1], { pin: "4826" }), await api("POST", "/api/transaction-pin/verify", U.M, { pin: "4826" })];
  check("F2", "One cashier's wrong PINs lock only that cashier", others.every((r) => r.data === true) && /Too many/i.test(last.message || ""), `${last.message} | ${others.map((o) => o.message)}`);
  await api("POST", `/api/transaction-pin/toggle?companyId=${U.id}&enabled=false`, await admin());
  // ---- F5
  const b5 = await api("DELETE", `/api/bank/${K.bank[USD]}`, K.M); check("F5", "A bank that holds money can't be deleted", !b5.success, b5.message);
  // ---- F6
  const a0 = (await alerts(K)).length; await trade(K.C[0], USD, 0, 9000); await sleep(400);
  const lg = (await alerts(K)).slice(0, 5).map((a) => a.kind + ":" + a.title); check("F6-large", "A large trade by a cashier alerts the manager", (await alerts(K)).length > a0, lg.join(" | "));
  const R0 = { ...K.rate[USD] }; let sent = 0; for (let i = 1; i <= 3; i++) { const n = (await alerts(K)).length; await api("POST", "/api/exchange/rate", K.C[0], { buyRate: r2(R0.buy * (1 + 0.019 * i)), sellRate: r2(R0.sell * (1 + 0.019 * i)), foreignCurrency: USD }); await sleep(300); sent += (await alerts(K)).length - n; }
  check("F6-rate", "Three 1.9% rate steps in a day alert the manager", sent > 0, `${sent} alerts`);
  await api("POST", "/api/exchange/rate", K.M, { buyRate: R0.buy, sellRate: R0.sell, foreignCurrency: USD, confirmLargeMove: true });
  // ---- F10 and the case after it: part of the stock sold before the void
  {
    const V = await bureau("Void Case", KES, { cashiers: 1, clients: 1 });
    await api("POST", "/api/exchange/float/withdraw", V.M, { currency: USD, amount: 19900, destinationType: 0, destinationAccountId: V.till[USD], notes: null });   // 100 left at 127.97
    const s0 = await flt(V), up = { buyRate: 133, sellRate: 135, foreignCurrency: USD }; await api("POST", "/api/exchange/rate", V.M, up);
    const dear = await trade(V.C[0], USD, 0, 100);                                     // 100 more at 133
    await trade(V.C[0], USD, 1, 99 * 135);                                             // 99 sold at the average
    const f1 = await flt(V), v = await api("POST", `/api/exchange/transaction/${dear.data?.id}/void`, V.C[0], { reason: "Keyed twice" }), f2 = await flt(V), T = await tb(V);
    const pl = (await api("GET", `/api/report/profit-loss?from=${day()}&to=${day()}`, V.M)).data;
    // One dollar is left. It cost about 128 or 133, never 0; whatever the void leaves over belongs in profit.
    check("N1", "Voiding a buy after most of the stock was sold leaves the last dollar at a real cost", !v.success || (f2.avg > 120 && f2.avg < 140), `void ${v.success} ${v.message}; USD ${f2[USD]} left at average ${f2.avg} (before the void ${f1.avg}; stock began at ${s0.avg})`);
    check("N1b", "…and the books still explain the profit", T.ok && !tbBad(T) && pl.check.ok && (!pl.netWorth.available || pl.netWorth.ok), `${tbBad(T)} | ${pl.check.message} | ${pl.netWorth.message} (difference ${pl.netWorth.difference})`);
  }
  // ---- F11, F12 and what is next to them
  check("F11", "UGX cents refused on a deposit", !(await dep(U, U.C[0], 10000.37)).success);
  check("F12", "A UGX 1,200,000,000 deposit saves", (await dep(U, U.M, 1.2e9)).success);
  await api("POST", "/api/exchange/float/fund", U.M, { currency: USD, amount: 30000, sourceType: 1, sourceAccountId: U.bank[USD], purchaseRate: null, notes: null });
  await api("POST", "/api/exchange/float/fund", U.M, { currency: USD, amount: 40000, sourceType: 1, sourceAccountId: U.bank[USD], purchaseRate: null, notes: null });
  { const have = (await flt(U))[USD], g = 1.1e9, r = await trade(U.M, USD, 1, g); check("N2", "A UGX 1,100,000,000 cash sale of dollars is allowed (the new limit is 99,999,999,999)", r.success || /Insufficient/.test(r.message), `float USD ${have}; ${r.message}`); }
  { const t0 = await tillOf(U), r = await api("POST", "/api/exchange/float/fund", U.C[0], { currency: USD, amount: 10.01, sourceType: 0, sourceAccountId: U.till[UGX], purchaseRate: 3640.55, notes: null }), t1 = await tillOf(U); check("N3", "Buying dollars for the float from the UGX till takes whole shillings", !r.success || Number.isInteger(t1), `${r.success} ${r.message}; till ${t0} → ${t1}`); if (r.success) U.cents = true; }
  { const q = (await api("POST", "/api/exchange/calculate", U.C[0], { amount: 10.01, direction: 0, foreignCurrency: USD })).data, r = await trade(U.C[0], USD, 0, 10.01); check("N4", "The calculator quotes what the trade then pays, in UGX", near(q?.outputAmount, r.data?.amountReceived), `quoted ${q?.outputAmount}, paid ${r.data?.amountReceived}`); }
  { const r = await api("POST", "/api/mpesa", U.M, { agentName: "Cents Agent", phoneNumber: phone(UGX), agentNumber: "CENTS-1", storeNumber: null, agentType: 0, openingBalance: 5000.37, provider: 1 }); check("N5", "A UGX wallet can't open with cents", !r.success, `${r.success} balance ${r.data?.balance}`); }
  { // money saved with cents before the rule
    const cl = U.clients[1]; await post(U.M, txn(Txn.Credit, 3, cl, 0, U.till[UGX], 10000, UGX)); sql(`update "ClientCurrencyBalances" set "Balance"="Balance"+0.37,"OpeningBalance"="OpeningBalance"+0.37 where "ClientId"='${cl}' and "Currency"=2`);
    sql(`update "BankAccounts" set "Balance"=10000.37,"OpeningBalance"=10000.37 where "Id"='${U.bank[KES]}'`); sql(`update "BankAccounts" set "Currency"=2 where "Id"='${U.bank[KES]}'`);
    const w = await post(U.M, txn(Txn.Debit, 3, cl, 0, U.till[UGX], 10000.37, UGX)), w2 = await post(U.M, txn(Txn.Debit, 3, cl, 0, U.till[UGX], 10000, UGX)), left = await clientBal(U, cl, UGX), del = await api("DELETE", `/api/client/${cl}`, U.M);
    const out = await post(U.M, txn(Txn.Credit, 1, U.bank[KES], 0, U.till[UGX], 10000.37, UGX)), out2 = await post(U.M, txn(Txn.Credit, 1, U.bank[KES], 0, U.till[UGX], 10000, UGX)), bd = await api("DELETE", `/api/bank/${U.bank[KES]}`, U.M);
    check("N6", "An account left with cents from before the rule can still be emptied and closed", (w.success || left === 0) && (out.success || bd.success), `client: pay out 10,000.37 → ${w.message}; 10,000 → ${w2.success}, ${left} left, delete → ${del.message} | bank: ${out.message}; ${out2.success}; delete → ${bd.message}`);
  }
  // ---- the real screens' two-currency posting
  for (const [who, file] of [["Web", "web/components/office/transaction-form/helpers.tsx"], ["Phone", "sariff-mobile/src/screens/office/TransactionsScreen.tsx"]]) {
    const conv = lift(file), res = [];
    for (const [B, given, gc, pc, tillC, amt] of [[U, "USD 33.33 credited in UGX", USD, UGX, USD, 33.33], [U, "UGX 100,000 credited in USD", UGX, USD, UGX, 100000], [K, "KES 10,000 credited in USD", KES, USD, KES, 10000], [K, "USD 33.33 credited in KES", USD, KES, USD, 33.33]]) {
      const f = gc === B.home ? pc : gc, rate = pc === B.home ? B.rate[f].buy : B.rate[f].sell, n = conv(amt, gc, pc, rate, B.home);
      const r = await post(B.C[0], txn(Txn.Credit, 3, B.clients[2], 0, B.till[tillC], n, pc, "From the screen", { counterAmount: amt, counterCurrency: gc, exchangeRate: rate })); res.push({ given, n, ok: r.success, m: r.message });
    }
    check("N7", `${who}: ordinary two-currency deposits, posted exactly as the screen works them out, are saved`, res.every((r) => r.ok), res.map((r) => `${r.given} = ${r.n}: ${r.ok ? "saved" : r.m}`).join("\n          "));
  }
  // ---- decisions of 22 Dec
  { const n = (await alerts(K)).length, cl = K.clients[1], r = await post(K.C[0], txn(Txn.Debit, 3, cl, 0, K.till[KES], 5000, KES, "Credit")); await sleep(400); check("D1", "Any credit given by a cashier alerts the manager", r.success && (await alerts(K)).length > n, `${r.message}`);
    const x = await expense(K, K.C[0], 100); check("D2", "A cashier can't delete an expense", (await api("DELETE", `/api/expense/${x.data?.id}?reason=x`, K.C[0])).status === 403);
    const e = await api("PUT", `/api/expense/${x.data?.id}`, K.C[1], { amount: 1, description: null, vendorPayee: null, reference: null }); const got = (await api("GET", `/api/expense/${x.data?.id}`, K.M)).data; check("D2b", "…nor shrink it to almost nothing by editing it", !!x.data?.id && (!e.success || got?.amount === 100), `edit ${e.success} ${e.message}; amount now ${got?.amount}`);
    const n2 = (await alerts(K)).length, dp = await dep(K, K.C[0], 4000); await post(K.C[0], txn(Txn.Debit, 3, K.clients[0], 0, K.till[KES], r2(await clientBal(K, K.clients[0], KES)), KES)); const rv = await api("DELETE", `/api/client/${K.clients[0]}/transaction/${dp.data?.id}`, K.C[0], { reason: "x" }); await sleep(400); check("D1b", "A reversal that puts a client in debt alerts the manager too", !rv.success || (await alerts(K)).length > n2, `${rv.success} ${rv.message}`); }
  // ---- F13: every code counter falls behind, not just postings
  {
    for (let i = 0; i < 4; i++) { await dep(K, K.M, 100 + i); await trade(K.M, USD, 0, 10 + i); await expense(K, K.M, 50 + i); }
    const n = sql(`select string_agg("Scope"||'='||"Value",' ') from "CodeCounters" where "Scope" like '${K.id}%'`); note(n.replaceAll(K.id + "_", ""));
    for (const [what, run] of [["posting", () => dep(K, K.M, 111)], ["other income", () => api("POST", "/api/income", K.M, { incomeAccountId: inc, destAccountType: 0, destAccountId: K.till[KES], currency: KES, amount: 90 })], ["trade", () => trade(K.M, USD, 0, 11)], ["expense", () => expense(K, K.M, 51)], ["client-account exchange", () => trade(K.M, USD, 1, 1400, { clientId: K.clients[2], exchangeType: 1, clientName: null })]]) {
      if (what.startsWith("client")) await post(K.M, txn(Txn.Credit, 3, K.clients[2], 0, K.till[KES], 20000, KES));
      sql(`update "CodeCounters" set "Value"=greatest(0,"Value"-3) where "Scope" like '${K.id}%'`);
      const rs = []; for (let i = 0; i < 4; i++) rs.push(await run());
      check("F13", `With every code counter 3 behind, a ${what} still saves first time`, rs[0].success, rs.map((r) => (r.success ? "saved" : r.message)).join(" | "));
    }
  }
  // ---- F15–F18
  { const inv = await api("POST", "/api/invoice", K.M, { clientId: null, clientName: "Kamau (Jnr)", clientEmail: null, clientPhone: null, clientAddress: "x".repeat(20000), dueDate: isoAgo(-9), currency: KES, items: [{ description: "Fee", quantity: 1, unitPrice: 100 }], taxRate: 0, discountAmount: 0, notes: null, terms: null }); check("F15", "A 20,000-character invoice address is refused", !inv.success, inv.message);
    const q = await api("POST", "/api/invoice", U.M, { clientId: null, clientName: "Okello, Peter", clientEmail: null, clientPhone: null, clientAddress: null, dueDate: isoAgo(-9), currency: UGX, items: [{ description: "Fee", quantity: 1, unitPrice: 1001 }], taxRate: 18, discountAmount: 0, notes: null, terms: null }); check("N8", "A UGX invoice totals to whole shillings", !q.success || Number.isInteger(q.data.total), `UGX 1,001 + 18% = ${q.data?.total} ${q.message}`);
    check("F16", "“Kamau (Jnr)” is accepted", (await api("POST", "/api/client", K.M, { fullName: "Kamau (Jnr)", whatsAppNumber: phone(KES), email: null, idPassport: null, clientType: 1, password: null })).success);
    const s404 = []; for (const [m, p, b] of [["PUT", `/api/balance-alerts/${crypto.randomUUID()}/toggle`], ["DELETE", `/api/balance-alerts/${crypto.randomUUID()}`], ["POST", `/api/staff/alerts/${crypto.randomUUID()}/read`], ["GET", `/api/client/${crypto.randomUUID()}`], ["GET", `/api/transaction/${crypto.randomUUID()}`], ["GET", `/api/bank/${crypto.randomUUID()}/statement`], ["DELETE", `/api/transaction/${crypto.randomUUID()}`, { reason: "x" }], ["POST", `/api/exchange/transaction/${crypto.randomUUID()}/void`, { reason: "x" }], ["GET", `/api/invoice/${crypto.randomUUID()}`]]) { const r = await api(m, p, K.M, b); if (r.status !== 404) s404.push(`${m} ${p.replace(/[0-9a-f-]{36}/, "{id}")} → ${r.status} ${r.message}`); }
    check("F18", "Something that doesn't exist answers 404", !s404.length, s404.join("; ")); }
  // ==== RACES
  const all = (fs) => Promise.all(fs.map((f) => f())), rep = (n, f) => Array.from({ length: n }, (_, i) => () => f(i));
  const X = await bureau("Race Bureau", UGX, { cashiers: 2, clients: 4 }), clean = (rs) => rs.every((r) => r.status > 0 && r.status < 500), tok = (i) => [X.M, ...X.C][i % 3];
  const tied = async (id, name, ok, d) => { const t = await tb(X); check(id, name, ok && t.ok && !tbBad(t), `${d} ${tbBad(t)}`); };
  { const rs = await all(rep(120, (i) => post(tok(i), txn(Txn.Credit, 3, X.clients[i % 4], i % 2, i % 2 ? X.bank[UGX] : X.till[UGX], 1000 + i, UGX)))), codes = rs.filter((r) => r.success).map((r) => r.data.code); await tied("R1", "120 postings at once: unique codes, none lost, books tie", clean(rs) && new Set(codes).size === codes.length, `${codes.length} saved, refused: ${[...new Set(rs.filter((r) => !r.success).map((r) => r.message))]}`); check("F14", "…and none is turned away as busy", codes.length === 120, `${120 - codes.length} refused`); }
  { // in a bureau of its own: what it breaks must not colour the races after it
    const Z = await bureau("Double Void", KES, { cashiers: 1, clients: 1 }); let twice = 0; const f0 = await flt(Z);
    for (let i = 0; i < 20; i++) { const t = await trade(Z.M, USD, 0, 100), rs = await Promise.all([Z.M, Z.C[0]].map((k) => api("POST", `/api/exchange/transaction/${t.data.id}/void`, k, { reason: "race" }))); if (rs.filter((r) => r.success).length > 1) twice++; }
    const f1 = await flt(Z), T = await tb(Z); check("R2", "The manager and a cashier voiding the same trade at the same moment void it once (20 tries)", twice === 0 && T.ok, `${twice} of 20 were voided twice; float USD ${f0[USD]} → ${f1[USD]}, KES ${f0[KES]} → ${f1[KES]} (both should be unchanged); trial balance ${T.ok ? "ok" : "flags it"}`);
    const t = await trade(X.M, USD, 0, 5), once = await api("POST", `/api/exchange/transaction/${t.data.id}/void`, X.M, { reason: "one" }), again = await api("POST", `/api/exchange/transaction/${t.data.id}/void`, X.M, { reason: "two" }); check("R2b", "One after the other, the second void is refused", once.success && !again.success, again.message);
    const x = await expense(X, X.M, 7000), b0 = await tillOf(X), ds = await all(rep(8, () => api("DELETE", `/api/expense/${x.data.id}?reason=race`, X.M))), b1 = await tillOf(X); check("R2c", "One expense deleted 8 times at once refunds the till once", b1 - b0 === 7000 && clean(ds), `till +${b1 - b0}, ${ds.filter((r) => r.success).length} went through`); }
  { const es = await all(rep(24, (i) => expense(X, tok(i), 100 + i))); await tied("R10", "24 expenses at once from one till all save", es.every((r) => r.success), `${es.filter((r) => !r.success).length} of 24 refused: ${[...new Set(es.filter((r) => !r.success).map((r) => r.message))]}`); }
  { const d = await post(X.M, txn(Txn.Credit, 3, X.clients[0], 0, X.till[UGX], 50000, UGX)), rs = await all(rep(10, (i) => api("DELETE", `/api/client/${X.clients[0]}/transaction/${d.data.id}`, tok(i), { reason: "race" }))); await tied("R3", "One deposit reversed 10 times at once: once only", rs.filter((r) => r.success).length === 1 && clean(rs), `${rs.filter((r) => r.success).length} went through`); }
  { const g = (await flt(X))[USD], each = r2(g / 5), rs = await all(rep(15, (i) => trade(tok(i), USD, 1, Math.round(each * X.rate[USD].sell)))), f = await flt(X); await tied("R4", "15 sales racing for 5 sales' worth of dollars never oversell", f[USD] >= 0 && clean(rs), `${rs.filter((r) => r.success).length} saved, USD ${f[USD]} left`); const p = f.profit; const ps = await all(rep(8, () => api("POST", "/api/exchange/float/settle-profit", X.M, { currency: UGX, amount: Math.floor(p * 0.6), destinationType: 0, destinationAccountId: X.till[UGX], notes: null }))); await tied("R5", "8 profit settlements of 60% at once: only one fits", ps.filter((r) => r.success).length === 1 && clean(ps), `${ps.filter((r) => r.success).length} saved of profit ${p}`); }
  { const c = X.clients[3], b = await clientBal(X, c, UGX); if (b > 0) await post(X.M, txn(Txn.Debit, 3, c, 0, X.till[UGX], b, UGX)); const rs = await all(rep(12, (i) => post(X.C[i % 2], txn(Txn.Debit, 3, c, 0, X.till[UGX], 1000000, UGX)))), now = await clientBal(X, c, UGX); await tied("R6", "12 withdrawals on credit at once stay inside the limit (UGX 2,800,000)", now >= -2800000 && clean(rs), `owes ${-now}`); }
  { const c = await api("POST", "/api/bank", X.M, { bankName: "Doomed Bank", accountNumber: "5550001112", accountName: "Doomed Account", branchCode: "001", currency: UGX, openingBalance: 0 }); if (!c.data) throw new Error("doomed bank: " + c.message); const id = c.data.id, rs = await all([() => api("DELETE", `/api/bank/${id}`, X.M), ...rep(6, (i) => post(tok(i), txn(Txn.Credit, 3, X.clients[1], 1, id, 7000, UGX)))]); const t = await tb(X), row = sql(`select "IsDeleted","Balance" from "BankAccounts" where "Id"='${id}'`); check("R7", "Deleting an empty bank while deposits land in it can't strand money in a deleted bank", !(row.startsWith("t") && Number(row.split("|")[1]) !== 0) && t.ok, `deleted|balance ${row}; ${tbBad(t)}`); }
  { const p = phone(UGX), rs = await all(rep(8, () => api("POST", "/api/client", X.M, { fullName: "Twin Client", whatsAppNumber: p, email: null, idPassport: null, clientType: 1, password: null }))); check("R8", "The same client registered 8 times at once exists once", rs.filter((r) => r.success).length === 1 && clean(rs), `${rs.filter((r) => r.success).length} created; ${[...new Set(rs.map((r) => r.status))]}`); }
  { const rs = await all(rep(10, (i) => api("POST", "/api/exchange/rate", tok(i), { buyRate: 3600 + i, sellRate: 3660 + i, foreignCurrency: USD }))); const n = sql(`select count(*) from "ExchangeRates" where "CompanyId"='${X.id}' and "IsActive" and "ForeignCurrency"=1 and not "IsDeleted"`); check("R9", "10 rate changes at once leave one active rate", n === "1" && clean(rs), `${n} active; ${[...new Set(rs.map((r) => r.status))]}`); }
  { // the close against everything that moves money, not only trades
    await api("POST", "/api/exchange/daily/opening", X.M, { kesCount: 0, usdCount: 0, notes: null }); const f = await flt(X);
    const work = rep(40, (i) => [() => trade(tok(i), USD, 0, 10 + i), () => post(tok(i), txn(Txn.Credit, 3, X.clients[2], 0, X.till[UGX], 1000 + i, UGX)), () => expense(X, tok(i), 100 + i), () => api("POST", "/api/exchange/float/withdraw", tok(i), { currency: UGX, amount: 1000 + i, destinationType: 0, destinationAccountId: X.till[UGX], notes: null })][i % 4]());
    const rs = await Promise.all([...work.slice(0, 20).map((w) => w()), api("POST", "/api/exchange/daily/closing", X.M, { kesCount: f[UGX], usdCount: f[USD], notes: null }), ...work.slice(20).map((w) => w())]), S = (await api("GET", "/api/exchange/daily/today", X.M)).data;
    const at = sql(`select "ClosedAt" from "DailyExchangeSummaries" where "CompanyId"='${X.id}' and "IsClosed"`), lateX = sql(`select count(*) from "ExchangeTransactions" where "CompanyId"='${X.id}' and "Status"='Completed' and "ExchangeType"=0`), late = sql(`select count(*) from "Transactions" where "CompanyId"='${X.id}' and "CreatedAt">'${at}'`), lateM = sql(`select count(*) from "FloatMovements" where "CompanyId"='${X.id}' and "CreatedAt">'${at}'`);
    check("F3", "Trades keyed during the close all count on the sheet", S.exchangeCount === Number(lateX), `sheet ${S.exchangeCount}, saved ${lateX}`);
    check("N9", "No deposit, expense or float move is saved after the day's closing time", late === "0" && lateM === "0" && clean(rs), `closed ${at}; ${late} postings and ${lateM} float moves saved after it`);
    const t = await tb(X); check("N9b", "Books tie after the close race", t.ok && !tbBad(t), tbBad(t)); }
  for (const B of [K, U]) { const t = await tb(B); const only = tbBad(t); if (B === U) note(`Uganda recheck books: ${t.ok} ${only} (its cents were planted by this script)`); else check("BOOKS", `${B.name}: books tie after all of it`, t.ok && !only, only); }
  const errs = sql(`select coalesce(string_agg(distinct left("Source"||': '||"Message",140),' || '),'') from "SystemLogs" where "Level"='Error'`); note(`API error log: ${errs || "nothing"}`);
  finish("ATTACK");
})().catch((e) => { check("CRASH", "attack script ran to the end", false, e.stack); finish("ATTACK"); });
