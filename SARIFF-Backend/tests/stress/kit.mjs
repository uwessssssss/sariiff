// Shared by the stress scripts: bureaus, sign-ins, SQL, and a result list that separates
// "holds" from "finding" (a finding is reported, it does not stop the run).
import { execFileSync } from "node:child_process";
import { appendFileSync, writeFileSync } from "node:fs";
import { client, Cur, Acc, Txn, sleep, list } from "../lib/sarif.mjs";
export { Cur, Acc, Txn, sleep, list };
export const [BASE, LOG, DB, OUT] = process.argv.slice(2);
export const { api, login } = client(BASE, LOG);
export const cur = (c) => Object.keys(Cur)[c];
export const r2 = (n) => Math.round((n + Number.EPSILON * Math.sign(n)) * 100) / 100;
export const dec = (c) => (c === Cur.UGX ? 0 : 2);
export const rd = (n, c) => { const f = 10 ** dec(c); return Math.round(n * f + 1e-7) / f; };
export const near = (a, b, t = 0.005) => typeof a === "number" && typeof b === "number" && Math.abs(a - b) <= t;
export const sql = (q) => execFileSync("psql", ["-h", "127.0.0.1", "-U", "postgres", "-d", DB, "-At", "-v", "ON_ERROR_STOP=1", "-c", q], { env: { ...process.env, PGPASSWORD: "test" }, encoding: "utf8", maxBuffer: 1 << 28 }).trim();
const rows = [];
export const check = (id, name, ok, detail = "") => {
  rows.push({ id, name, ok: !!ok, detail: String(detail ?? "").slice(0, 900) });
  console.log(`${ok ? "HOLDS  " : "FINDING"} [${id}] ${name}${ok && !detail ? "" : `\n          ${String(detail).slice(0, 900)}`}`);
  return !!ok;
};
export const note = (s) => console.log(`          ${s}`);
export const finish = (title) => {
  const bad = rows.filter((r) => !r.ok);
  console.log(`\n${title}: ${rows.length - bad.length} hold, ${bad.length} findings`);
  bad.forEach((b) => console.log(`  - [${b.id}] ${b.name}`));
  if (OUT) writeFileSync(OUT, JSON.stringify(rows, null, 1));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### ${title}: ${rows.length - bad.length} hold, ${bad.length} findings\n${bad.map((b) => `- **${b.id}** ${b.name}: ${b.detail.replace(/\n/g, " ").slice(0, 300)}`).join("\n")}\n`);
  process.exit(0);
};
export const txn = (type, st, sid, dt, did, amount, currency, description = "Stress", more = {}) => ({
  transactionType: type, sourceAccountType: st, sourceAccountId: sid, destAccountType: dt, destAccountId: did, amount, currency,
  counterAmount: null, counterCurrency: null, description, notes: null, exchangeRate: null, paymentMethod: 0, ...more });
export const ids = { sa: null };
export const admin = async () => (ids.sa ??= await login({ code: "SA-2026-001", phone: "+254700000000", password: "Test@123" }));
let phoneN = 0;
export const phone = (home) => `${home === Cur.UGX ? "+25677" : "+25472"}${String(3000000 + ++phoneN * 37)}`;
const L = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
export const word = (i) => L[Math.floor(i / 26) % 26] + L[i % 26].toLowerCase();
// A working bureau: tills, banks, wallet, clients, rates, a stocked float, cashiers.
export async function bureau(name, home, { cashiers = 1, clients = 3, foreign = [Cur.USD], big = 1 } = {}) {
  const SA = await admin(), k = home === Cur.UGX ? 28 : 1;
  const own = phone(home), password = "Stress-Bureau#26";
  const co = await api("POST", "/api/company", SA, { name, ownerName: "Stress Owner", whatsAppNumber: own, email: null, password, baseCurrency: home });
  if (!co.data?.code) throw new Error(`bureau ${name}: ${co.message}`);
  const B = { name, home, k, id: co.data.id, code: co.data.code, phone: own, password, M: null, C: [], staff: [], clients: [], till: {}, bank: {}, foreign };
  B.M = await login({ code: B.code, phone: own, password });
  if (!B.M) throw new Error("manager sign-in failed");
  await api("PUT", `/api/admin/companies/${B.id}/cashier-seats`, SA, { seats: cashiers + 1 });
  for (let i = 0; i < cashiers; i++) {
    const p = phone(home), s = await api("POST", "/api/staff", B.M, { fullName: `Cashier ${word(i)}`, phoneNumber: p, password: "Cashier#2026" });
    B.staff.push(s.data?.id); B.C.push(await login({ code: B.code, phone: p, password: "Cashier#2026" }));
  }
  const need = async (path, body) => { const r = await api("POST", path, B.M, body); if (!r.success) throw new Error(`${name} ${path}: ${r.message}`); return r.data; };
  const have = list((await api("GET", "/api/cash", B.M)).data);
  for (const c of [home, ...foreign]) {
    const open = (c === home ? 20e6 * k : 60000) * big;
    const old = have.find((x) => x.currency === c);
    if (old) { await api("PUT", `/api/cash/${old.id}`, B.M, { openingBalance: open }); B.till[c] = old.id; }
    else B.till[c] = (await need("/api/cash", { currency: c, openingBalance: open })).id;
    B.bank[c] = (await need("/api/bank", { bankName: "Stress Bank", accountNumber: `90${Date.now()}${c}`.slice(0, 16), accountName: name, branchCode: "001", currency: c, openingBalance: open * 2 })).id;
  }
  B.wallet = (await need("/api/mpesa", { agentName: "Stress Agent", phoneNumber: phone(home), agentNumber: `ST-${B.code}`, storeNumber: null, agentType: 0, openingBalance: 3e6 * k, provider: home === Cur.UGX ? 1 : 0 })).id;
  B.rate = {};
  for (const c of foreign) {
    const mid = { [Cur.USD]: 129, [Cur.EUR]: 140, [Cur.KES]: 1 }[c] * k;
    B.rate[c] = { buy: r2(mid * 0.992), sell: r2(mid * 1.008) };
    await need("/api/exchange/rate", { buyRate: B.rate[c].buy, sellRate: B.rate[c].sell, foreignCurrency: c });
  }
  for (let i = 0; i < clients; i++) B.clients.push((await need("/api/client", { fullName: `Client ${word(i)} ${name.split(" ")[0]}`, whatsAppNumber: phone(home), email: null, idPassport: null, clientType: 0, password: "Client#2026x", openingBalanceKES: 0, openingBalanceUSD: 0, openingBalanceHome: 0 })).id);
  await need("/api/exchange/float/fund", { currency: home, amount: 6e6 * k * big, sourceType: Acc.Cash, sourceAccountId: B.till[home], purchaseRate: null, notes: null });
  for (const c of foreign) await need("/api/exchange/float/fund", { currency: c, amount: 20000 * big, sourceType: Acc.Cash, sourceAccountId: B.till[c], purchaseRate: null, notes: null });
  const cat = await need("/api/expense/category", { name: "Stress costs", description: null }); B.cat = cat.id;
  return B;
}
export const trade = (tok, c, dir, amount, more = {}) => api("POST", "/api/exchange/transaction", tok, { clientId: null, exchangeType: 0, direction: dir, amount, customRate: null, clientIdNumber: null, clientName: "Walk In", notes: null, foreignCurrency: c, ...more });
export const post = (tok, body) => api("POST", "/api/transaction", tok, body);
export const expense = (B, tok, amount, more = {}) => api("POST", "/api/expense", tok, { categoryId: B.cat, description: "Stress expense", vendorPayee: null, amount, currency: B.home, paymentMethod: 0, paymentAccountType: 0, paymentAccountId: B.till[B.home], reference: null, expenseDate: new Date().toISOString(), ...more });
export const flt = async (B) => { const f = (await api("GET", "/api/exchange/float", B.M)).data; const m = { [B.home]: f.kesBalance, profit: f.kesProfit, avg: f.usdAverageCost }; if (B.home !== Cur.USD) m[Cur.USD] = f.usdBalance; for (const o of f.otherBalances || []) m[o.currency] = o.balance; return m; };
export const tillOf = async (B, c = B.home) => (await api("GET", `/api/cash/${B.till[c]}`, B.M)).data?.balance;
export const bankOf = async (B, c = B.home) => (await api("GET", `/api/bank/${B.bank[c]}`, B.M)).data?.balance;
export const clientBal = async (B, id, c) => { const d = (await api("GET", `/api/client/${id}`, B.M)).data; return c === Cur.USD ? d.balanceUSD : c === Cur.KES ? d.balanceKES : (d.otherBalances || []).find((x) => x.currency === c)?.balance ?? 0; };
export const tb = async (B, q = "") => (await api("GET", `/api/report/trial-balance${q}`, B.M)).data;
export const tbBad = (t) => !t ? "no trial balance" : [...(t.problems || []), ...(t.checks || []).filter((c) => c.ok === false).map((c) => `${c.name}: ${c.detail}`), ...(t.home?.available && !t.home.ok ? [`home currency: not explained ${t.home.notExplained}`] : [])].join(" | ");
export const alerts = async (B) => (await api("GET", "/api/staff/alerts?pageSize=100", B.M)).data?.items || [];
export const day = (off = 0) => new Date(Date.now() + 3 * 3600e3 + off * 864e5).toISOString().slice(0, 10);
export const pct = (a, p) => { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(p * s.length))] || 0; };
