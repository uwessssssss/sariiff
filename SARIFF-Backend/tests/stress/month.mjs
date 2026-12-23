// A messy month in three bureaus, checked every evening against a ledger this script keeps
// itself: accounts, clients, float, average cost and profit. Money moves only through the API;
// each evening the bureau's rows are moved back one day in the local database.
//   node month.mjs <api> <api-log> <database> <out.json>
import { api, bureau, trade, post, txn, expense, flt, tb, tbBad, sql, check, note, finish, Cur, Acc, Txn, list, r2, rd, near, cur, day } from "./kit.mjs";
const DAYS = Number(process.env.STRESS_DAYS || 30), OPS = Number(process.env.STRESS_OPS || 40);
let seed = 20261223; const rnd = () => ((seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648);
const pick = (a) => a[Math.floor(rnd() * a.length)], between = (a, b) => a + rnd() * (b - a);
let calls = 0, ties = 0, bad = 0; const why = {}, refusedWhy = {};
const tie = (B, what, got, want, t) => { ties++; if (!near(got, want, t)) { bad++; (why[what] ??= []).push(`${B.name} day ${B.day}: SARIFF ${got}, ledger ${want}`); } };

const model = async (B) => {
  const m = B.m = { acc: {}, cl: {}, f: { home: 6e6 * B.k, profit: 0, x: {} }, days: [], exp: 0, prof: 0, trades: [], posts: [] };
  for (const c of [B.home, ...B.foreign]) { const o = c === B.home ? 20e6 * B.k : 60000; m.acc[B.till[c]] = { t: Acc.Cash, c, b: o - (c === B.home ? 6e6 * B.k : 20000) }; m.acc[B.bank[c]] = { t: Acc.Bank, c, b: o * 2 }; }
  m.acc[B.wallet] = { t: Acc.Mpesa, c: B.home, b: 3e6 * B.k };
  for (const c of B.foreign) m.f.x[c] = { q: 20000, cost: 20000 * B.rate[c].buy };
  for (const id of B.clients) m.cl[id] = {};
};
const bal = (m, id, c) => m.cl[id][c] || 0;
async function op(B) {
  const m = B.m, H = B.home, tok = pick([B.M, ...B.C]), roll = rnd(); calls++;
  const amt = () => rd(between(500, 60000) * B.k, H), cl = pick(B.clients), accs = Object.keys(m.acc).filter((a) => m.acc[a].c === H);
  const say = (r, expectOk, what) => { if (!!r.success !== expectOk) { bad++; ties++; (why[`${what}: ${expectOk ? "should save" : "should be refused"}`] ??= []).push(`${B.name} day ${B.day}: ${r.status} ${r.message}`); } else ties++; return r.success; };
  if (roll < 0.2) { const a = pick(accs), n = amt(), r = await post(tok, txn(Txn.Credit, 3, cl, m.acc[a].t, a, n, H, "Deposit")); if (say(r, true, "deposit")) { m.cl[cl][H] = r2(bal(m, cl, H) + n); m.acc[a].b = r2(m.acc[a].b + n); m.posts.push({ id: r.data.id, cl, a, n: n }); } }
  else if (roll < 0.3) { const a = pick(accs), has = bal(m, cl, H); if (has < 100 * B.k) return; const n = rd(has * between(0.1, 0.9), H), ok = m.acc[a].b >= n, r = await post(tok, txn(Txn.Debit, 3, cl, m.acc[a].t, a, n, H, "Withdrawal")); if (say(r, ok, "withdrawal")) { m.cl[cl][H] = r2(has - n); m.acc[a].b = r2(m.acc[a].b - n); m.posts.push({ id: r.data.id, cl, a, n: -n }); } }
  else if (roll < 0.36) { const [a, b] = rnd() < 0.5 ? [B.till[H], B.bank[H]] : [B.bank[H], B.till[H]], n = amt(), r = await post(tok, txn(Txn.Credit, m.acc[a].t, a, m.acc[b].t, b, n, H, "Banking")); if (say(r, m.acc[a].b >= n, "transfer")) { m.acc[a].b = r2(m.acc[a].b - n); m.acc[b].b = r2(m.acc[b].b + n); } }
  else if (roll < 0.70) {
    const c = pick(B.foreign), x = m.f.x[c], R = B.rate[c];
    if (rnd() < 0.5) { const q = c === Cur.KES ? rd(between(1000, 90000), c) : rd(between(20, 1500), c), pay = rd(q * R.buy, H), ok = m.f.home >= pay, r = await trade(tok, c, 0, q); if (say(r, ok, "buy")) { tie(B, "amount paid on a buy", r.data.amountReceived, pay); tie(B, "profit on a buy is nil", r.data.profit, 0); x.q = r2(x.q + q); x.cost = r2(x.cost + pay); m.f.home = r2(m.f.home - pay); m.trades.push({ day: B.day, id: r.data.id, c, buy: true, q, h: pay, p: 0 }); } }
    else { const g = c === Cur.KES ? rd(between(1000, 90000) * R.sell, H) : rd(between(20, 1500) * R.sell, H), q = rd(g / R.sell, c), ok = x.q >= q && q > 0, r = await trade(tok, c, 1, g); if (say(r, ok, "sale")) { const cost = x.cost / x.q * q, p = r2(g - cost); tie(B, "amount given on a sale", r.data.amountReceived, q); tie(B, "profit on a sale", r.data.profit, p, 0.011 + q * 2e-6); x.q = r2(x.q - q); x.cost = x.q > 0 ? r2(x.cost - cost) : 0; m.f.home = r2(m.f.home + g); m.f.profit += r.data.profit; m.prof += r.data.profit; m.trades.push({ day: B.day, id: r.data.id, c, buy: false, q, h: g, p: r.data.profit }); } }
  }
  else if (roll < 0.75) { const c = Cur.USD, R = B.rate[c], has = bal(m, cl, H); if (has < 300 * R.sell) return; const g = rd(has * between(0.1, 0.5), H), q = rd(g / R.sell, c), r = await trade(tok, c, 1, g, { clientId: cl, exchangeType: 1, clientName: null }); if (say(r, true, "client-account exchange")) { m.cl[cl][H] = r2(has - g); m.cl[cl][c] = r2(bal(m, cl, c) + q); const p = r2(g - q * (R.buy + R.sell) / 2); tie(B, "client-account spread", r.data.profit, p, 0.011); m.prof += r.data.profit; } }
  else if (roll < 0.79) { const n = rd(between(100, 9000) * B.k, H), r = await expense(B, tok, n); if (say(r, m.acc[B.till[H]].b >= n, "expense")) { m.acc[B.till[H]].b = r2(m.acc[B.till[H]].b - n); m.exp = r2(m.exp + n); } }
  else if (roll < 0.83) { const c = pick([H, ...B.foreign]), a = B.till[c], n = c === H ? amt() : rd(between(100, 2000), c), into = rnd() < 0.5; const f = c === H ? m.f.home : m.f.x[c].q;
    const r = into ? await api("POST", "/api/exchange/float/fund", tok, { currency: c, amount: n, sourceType: 0, sourceAccountId: a, purchaseRate: null, notes: null }) : await api("POST", "/api/exchange/float/withdraw", tok, { currency: c, amount: n, destinationType: 0, destinationAccountId: a, notes: null });
    const free = c === H ? f - Math.max(0, m.f.profit) : f; if (!into && n > free) { if (!r.success) { refusedWhy[r.message?.replace(/[\d,.]+/g, "#")] = (refusedWhy[r.message?.replace(/[\d,.]+/g, "#")] || 0) + 1; return; } }
    if (say(r, into ? m.acc[a].b >= n : f >= n, into ? "float funding" : "float withdrawal")) { m.acc[a].b = r2(m.acc[a].b + (into ? -n : n)); if (c === H) m.f.home = r2(m.f.home + (into ? n : -n)); else { const x = m.f.x[c]; const cost = into ? n * B.rate[c].buy : x.cost / x.q * n; x.q = r2(x.q + (into ? n : -n)); x.cost = x.q > 0 ? r2(x.cost + (into ? cost : -cost)) : 0; } } }
  else if (roll < 0.88) { const t = m.trades.at(-1 - Math.floor(rnd() * 4)); if (!t || t.void) return; const x = m.f.x[t.c], ok = t.buy ? x.q >= t.q : m.f.home >= t.h, r = await api("POST", `/api/exchange/transaction/${t.id}/void`, tok, { reason: "Keyed wrong" }); if (say(r, ok, "void")) { t.void = true; if (t.day !== B.day) for (const d of [B.day]) (B.lateVoid ??= new Set()).add(d); if (t.buy) { const avg = x.cost / x.q; x.q = r2(x.q - t.q); x.cost = x.q > 0 ? r2(x.cost - t.h) : 0; if (x.q > 0 && Math.abs(x.cost / x.q / avg - 1) > 0.25) x.cost = r2(avg * x.q); m.f.home = r2(m.f.home + t.h); } else { x.q = r2(x.q + t.q); x.cost = r2(x.cost + t.h - t.p); m.f.home = r2(m.f.home - t.h); m.f.profit -= t.p; m.prof -= t.p; } } }
  else if (roll < 0.92) { const p = m.posts.at(-1 - Math.floor(rnd() * 3)); if (!p || p.rev) return; const ok = m.acc[p.a].b - p.n >= 0 && bal(m, p.cl, H) - p.n >= 0; if (!ok) return; const r = await api("DELETE", `/api/client/${p.cl}/transaction/${p.id}`, tok, { reason: "Entered twice" }); if (say(r, true, "reversal")) { p.rev = true; m.cl[p.cl][H] = r2(bal(m, p.cl, H) - p.n); m.acc[p.a].b = r2(m.acc[p.a].b - p.n); } }
  else if (roll < 0.96) { const u = Cur.USD, n = rd(between(50, 900), u), h = rd(n * (B.rate[u].buy + B.rate[u].sell) / 2, H), r = await post(tok, txn(Txn.Credit, 3, cl, 0, B.till[u], h, H, "USD in, credited at home", { counterAmount: n, counterCurrency: u, exchangeRate: r2(h / n) })); if (say(r, true, "two-currency deposit")) { m.cl[cl][H] = r2(bal(m, cl, H) + h); m.acc[B.till[u]].b = r2(m.acc[B.till[u]].b + n); B.two = true; } }
  else { const w = pick(["till", "float", "zero", "neg"]); const r = w === "till" ? await post(tok, txn(Txn.Debit, 3, cl, 0, B.till[H], rd(m.acc[B.till[H]].b + 1000, H), H)) : w === "float" ? await trade(tok, Cur.USD, 1, rd((m.f.x[Cur.USD].q + 500) * B.rate[Cur.USD].sell, H)) : await post(tok, txn(Txn.Credit, 3, cl, 0, B.till[H], w === "zero" ? 0 : -500, H)); say(r, false, `mistake (${w})`); }
}
async function evening(B) {
  const m = B.m, H = B.home;
  if (B.day % 7 === 0 && m.f.profit > 1000 * B.k) { const n = Math.floor(m.f.profit / 2), r = await api("POST", "/api/exchange/float/settle-profit", B.M, { currency: H, amount: n, destinationType: 0, destinationAccountId: B.till[H], notes: null }); ties++; if (r.success) { m.f.home = r2(m.f.home - n); m.f.profit -= n; m.acc[B.till[H]].b = r2(m.acc[B.till[H]].b + n); } else { bad++; (why["settle profit"] ??= []).push(r.message); } }
  const got = {}; for (const p of ["cash", "bank", "mpesa"]) for (const a of list((await api("GET", `/api/${p}`, B.M)).data)) got[a.id] = a.balance;
  for (const [id, a] of Object.entries(m.acc)) tie(B, `account ${["till", "bank", "wallet"][a.t]} ${cur(a.c)}`, got[id], a.b);
  const f = await flt(B); tie(B, "float home", f[H], m.f.home); tie(B, "settleable profit", f.profit, m.f.profit, 0.02);
  for (const c of B.foreign) tie(B, `float ${cur(c)}`, f[c], m.f.x[c].q);
  tie(B, "USD average cost", f.avg, m.f.x[Cur.USD].cost / m.f.x[Cur.USD].q, 0.02 * B.k);
  for (const id of B.clients) { const d = (await api("GET", `/api/client/${id}`, B.M)).data; for (const c of [H, Cur.USD]) tie(B, `client ${cur(c)}`, c === Cur.USD ? d.balanceUSD : c === Cur.KES ? d.balanceKES : (d.otherBalances || []).find((x) => x.currency === c)?.balance ?? 0, bal(m, id, c)); }
  const t = await tb(B); ties++; if (!t?.ok || tbBad(t)) { bad++; (why["trial balance"] ??= []).push(`${B.name} day ${B.day}: ${tbBad(t)}`); }
  const short = B.day % 9 === 0 ? 500 * B.k : 0;
  const cl = await api("POST", "/api/exchange/daily/closing", B.M, { kesCount: m.f.home - short, usdCount: m.f.x[Cur.USD].q, notes: null, otherCounts: B.foreign.filter((c) => c !== Cur.USD).map((c) => ({ currency: c, count: m.f.x[c].q })) });
  ties++; if (!cl.success) { bad++; (why.close ??= []).push(cl.message); } else tie(B, "closing variance", cl.data.kesVariance ?? 0, -short);
  const late = await trade(pick(B.C), Cur.USD, 0, 10); ties++; if (late.success) { bad++; (why["trade after the close"] ??= []).push(B.name); }
  m.days.push({ prof: m.prof, exp: m.exp }); m.prof = 0; m.exp = 0;
}
const shiftable = () => sql(`select c.table_name||'.'||c.column_name from information_schema.columns c join information_schema.columns k on k.table_name=c.table_name and k.table_schema='public' and k.column_name='CompanyId' where c.table_schema='public' and c.data_type like 'timestamp%' and c.table_name not in ('UserSessions','PinGrants','StaffMembers','Companies','DeviceTokens','Users','OtpCodes') order by 1`).split("\n").reduce((m, s) => { const [t, c] = s.split("."); (m[t] ??= []).push(c); return m; }, {});
(async () => {
  const Bs = [await bureau("Nairobi Stress", Cur.KES, { cashiers: 2, clients: 12, foreign: [Cur.USD, Cur.EUR] }), await bureau("Kampala Stress", Cur.UGX, { cashiers: 2, clients: 12, foreign: [Cur.USD, Cur.EUR, Cur.KES] }), await bureau("Mombasa Stress", Cur.KES, { cashiers: 1, clients: 8, foreign: [Cur.USD, Cur.EUR] })];
  for (const B of Bs) await model(B);
  const cols = shiftable(), who = Bs.map((B) => `'${B.id}'`).join(","); const t0 = Date.now();
  for (let d = 1; d <= DAYS; d++) {
    await Promise.all(Bs.map(async (B) => {
      B.day = d;
      if (d > 1) for (const c of B.foreign) { const g = 1 + (rnd() - 0.5) * 0.03, R = B.rate[c], n = { buy: r2(R.buy * g), sell: r2(R.sell * g) }; const r = await api("POST", "/api/exchange/rate", B.M, { buyRate: n.buy, sellRate: n.sell, foreignCurrency: c }); if (r.success) B.rate[c] = n; }
      const m = B.m; await api("POST", "/api/exchange/daily/opening", B.C[0], { kesCount: m.f.home, usdCount: m.f.x[Cur.USD].q, notes: null, otherCounts: B.foreign.filter((c) => c !== Cur.USD).map((c) => ({ currency: c, count: m.f.x[c].q })) });
      for (let i = 0; i < OPS; i++) await op(B);
      await evening(B);
    }));
    // The whole bureau one day older (in two steps: a unique day per bureau must not clash on the way).
    for (const [t, cs] of Object.entries(cols)) for (const n of ["- interval '5000 days'", "+ interval '4999 days'"]) sql(`update "${t}" set ${cs.map((c) => `"${c}"="${c}" ${n}`).join(",")} where "CompanyId" in (${who})`);
  }
  note(`${DAYS} days × 3 bureaus, ${calls} operations, ${ties} tie-out checks in ${((Date.now() - t0) / 1000).toFixed(0)} s`); note(`float withdrawals refused: ${JSON.stringify(refusedWhy)}`);
  check("MONTH", `A messy month ties to an independent ledger every evening (${ties} checks)`, bad === 0, Object.entries(why).map(([k, v]) => `${k} ×${v.length}: ${v[0]}`).join("\n          "));
  // Month end
  for (const B of Bs) {
    const from = day(-DAYS), to = day(-1), pl = (await api("GET", `/api/report/profit-loss?from=${from}&to=${to}`, B.M)).data;
    const P = B.m.days.reduce((s, x) => s + x.prof, 0), E = B.m.days.reduce((s, x) => s + x.exp, 0);
    check("MONTH-PL", `${B.name}: the month's exchange profit and expenses match the ledger`, near(pl.totalExchangeProfit, P, 0.05) && near(pl.totalExpenses, E, 0.05), `profit ${pl.totalExchangeProfit} vs ${r2(P)}, expenses ${pl.totalExpenses} vs ${E}`);
    check("MONTH-NW", `${B.name}: net worth explains the profit; stored profit checks`, pl.check.ok && (!pl.netWorth.available || pl.netWorth.ok), `${pl.check.message} / ${pl.netWorth.message} diff ${pl.netWorth.difference}`);
    let off = []; for (let i = 0; i < DAYS; i++) { const x = day(-(DAYS - i)), q = (await api("GET", `/api/report/profit-loss?from=${x}&to=${x}`, B.M)).data; if (!near(q.totalExchangeProfit, B.m.days[i].prof, 0.05) || !near(q.totalExpenses, B.m.days[i].exp, 0.05)) off.push(`${x}: ${q.totalExchangeProfit}/${r2(B.m.days[i].prof)}`); }
    check("DAY-PL", `${B.name}: each closed day's P&L reads the same at month end`, !off.length, off.slice(0, 3).join("; "));
    const S = list((await api("GET", `/api/exchange/daily/summaries?from=${from}&to=${to}`, B.M)).data), offDays = new Set(); off = [];
    // The first day is left out: this script funds the float before it counts the opening.
    for (const s of S) if (s.date.slice(0, 10) !== day(-DAYS)) for (const [c, o, i, u, z] of [[B.home, s.openingKes, s.kesVolumeIn, s.kesVolumeOut, s.closingKes], [Cur.USD, s.openingUsd, s.usdVolumeIn, s.usdVolumeOut, s.closingUsd]]) { const t = (s.transfers || []).find((x) => x.currency === c) || { in: 0, out: 0 }; if (!near(o + i - u + t.in - t.out, z, 0.02)) { off.push(`${s.date?.slice(0, 10)} ${cur(c)}: ${r2(o + i - u + t.in - t.out)} vs ${z}`); offDays.add(s.date.slice(0, 10)); } }
    check("F4", `${B.name}: every past day's float sheet adds up (${S.length} days)`, S.length === DAYS && !off.length, `${S.length} sheets, ${off.length} off: ${off.slice(0, 3).join("; ")}`);
    { const late = new Set([...(B.lateVoid || [])].map((d) => day(-(DAYS - d + 1)))), other = [...offDays].filter((d) => !late.has(d)); note(`${offDays.size} days off; ${late.size} days had a void of an earlier day's trade; days off for any other reason: ${other.length ? other.join(" ") : "none"}`); }
    off = [];
    for (const [url, end, c] of [...Object.entries(B.m.acc).map(([id, a]) => [a.t === 0 ? `/api/cash/statement/${a.c}?x=1` : `/api/${a.t === 1 ? "bank" : "mpesa"}/${id}/statement?x=1`, a.b, a.c]), ...B.clients.flatMap((id) => [B.home, Cur.USD].map((c) => [`/api/client/${id}/statement?currency=${c}`, bal(B.m, id, c), c]))]) {
      const mid = day(-Math.floor(DAYS / 2)), next = day(-Math.floor(DAYS / 2) + 1), all = (await api("GET", url, B.M)).data, a = (await api("GET", `${url}&endDate=${mid}`, B.M)).data, b = (await api("GET", `${url}&startDate=${next}`, B.M)).data;
      if (!near(all?.closingBalance, end)) off.push(`${url} closes ${all?.closingBalance}, holds ${end}`); else if (!near(a.closingBalance, b.openingBalance) || !near(b.closingBalance, end)) off.push(`${url} halves don't join: ${a.closingBalance} / ${b.openingBalance}`);
    }
    check("STATEMENTS", `${B.name}: every till, bank, wallet and client statement closes on the balance and its halves join`, !off.length, `${off.length} off: ${off.slice(0, 3).join("; ")}`);
    off = []; for (const d of [-DAYS, -20, -10, -1]) { const t = await tb(B, `?asOf=${day(d)}`); if (!t?.ok) off.push(`${day(d)}: ${tbBad(t)}`); }
    check("TB-ASOF", `${B.name}: the trial balance balances as of four past dates`, !off.length, off.join("; "));
  }
  // Does closing a day protect its numbers? Undo something from a closed day today.
  for (const B of Bs.slice(0, 2)) {
    const x = day(-3), before = (await api("GET", `/api/report/profit-loss?from=${x}&to=${x}`, B.M)).data, i = DAYS - 3;
    const old = JSON.parse(sql(`select coalesce(json_agg(t),'[]') from (select "Id" id,"Profit" p from "ExchangeTransactions" where "CompanyId"='${B.id}' and "Status"='Completed' and "ExchangeType"=0 and "Profit">0 and ("TransactionDate"+interval '3 hours')::date='${x}' order by "AmountGiven" limit 1) t`))[0];
    if (!old) continue;
    const v = await api("POST", `/api/exchange/transaction/${old.id}/void`, B.C[0], { reason: "Voided days later" });
    const after = (await api("GET", `/api/report/profit-loss?from=${x}&to=${x}`, B.M)).data;
    check("CLOSED-VOID", `${B.name}: a cashier's void of a trade from a closed day leaves that day's P&L alone`, !v.success || near(before.totalExchangeProfit, after.totalExchangeProfit), `void ${v.success ? "saved" : "refused: " + v.message}; ${x} profit ${before.totalExchangeProfit} → ${after.totalExchangeProfit}`);
    const e = JSON.parse(sql(`select coalesce(json_agg(t),'[]') from (select "Id" id,"Amount" a from "Expenses" where "CompanyId"='${B.id}' and not "IsDeleted" and ("ExpenseDate"+interval '3 hours')::date between '${day(-12)}' and '${day(-2)}' limit 1) t`))[0];
    if (e) { const pd = `/api/report/profit-loss?from=${day(-12)}&to=${day(-2)}`, b4 = (await api("GET", pd, B.M)).data, r = await api("DELETE", `/api/expense/${e.id}?reason=late`, B.M), a4 = (await api("GET", pd, B.M)).data; check("CLOSED-EXP", `${B.name}: deleting an expense from a closed day leaves the closed days' P&L alone`, !r.success || near(b4.totalExpenses, a4.totalExpenses), `delete ${r.success ? "saved" : "refused: " + r.message}; closed days' expenses ${b4.totalExpenses} → ${a4.totalExpenses}`); }
    const t = await tb(B); check("CLOSED-TB", `${B.name}: books still balance after those`, t.ok && !tbBad(t), tbBad(t));
  }
  finish("MONTH");
})().catch((e) => { check("CRASH", "month script ran to the end", false, e.stack); finish("MONTH"); });
