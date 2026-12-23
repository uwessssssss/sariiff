// SARIFF accuracy test — does every operation move exactly the right money?
//   node tests/e2e/accuracy.mjs <api-url> <api-log> <e2e-state.json>
// Runs after e2e.mjs, in its Ugandan bureau (home currency UGX). For every operation it
// reads the affected balances before and after and compares with an amount the TEST works
// out itself (not the API's own numbers). Then every statement's closing balance must equal
// its account's balance, each statement's running balance must chain line to line, and the
// dashboard / report totals must equal the sum of the accounts. It also leaves a realistic
// bureau behind (tills, bank, wallets, rates, float, trades, expense, invoice) for the
// design review that runs next.
import { readFileSync, writeFileSync } from "node:fs";
import { client, reporter, Cur, Acc, Txn, list, round2 } from "../lib/sarif.mjs";

const BASE = process.argv[2], LOG = process.argv[3], STATE_FILE = process.argv[4];
const S = JSON.parse(readFileSync(STATE_FILE, "utf8"));
const { api, login } = client(BASE, LOG);
const { check, done } = reporter("ACCURACY");
const UGX = Cur.UGX, USD = Cur.USD;
const eq = (a, b) => typeof a === "number" && typeof b === "number" && Math.abs(a - b) < 0.005;
const fmt = (n) => (typeof n === "number" ? n.toLocaleString("en-US", { maximumFractionDigits: 2 }) : String(n));

let T; // office token
const get = async (path) => (await api("GET", path, T)).data;
const bal = {
  client: async (id, cur) => {
    const c = await get(`/api/client/${id}`);
    if (!c) return undefined;
    if (cur === Cur.KES) return c.balanceKES;
    if (cur === USD) return c.balanceUSD;
    return (c.otherBalances || []).find((b) => b.currency === cur)?.balance ?? 0;
  },
  cash: async (id) => (await get(`/api/cash/${id}`))?.balance,
  bank: async (id) => (await get(`/api/bank/${id}`))?.balance,
  wallet: async (id) => (await get(`/api/mpesa/${id}`))?.balance,
  float: async (cur) => {
    const f = await get("/api/exchange/float");
    if (!f) return undefined;
    if (cur === (f.baseCurrency ?? Cur.KES)) return f.kesBalance;
    if (cur === USD) return f.usdBalance;
    return (f.otherBalances || []).find((b) => b.currency === cur)?.balance ?? 0;
  },
};

// Run an operation and check each balance moved by exactly the expected amount.
async function op(name, action, moves) {
  const before = [];
  for (const m of moves) before.push(await m.read());
  const r = await action();
  const ok = r && (r.success === true || r.success === undefined && r.status < 300);
  check(`${name}: accepted`, ok, `${r?.status} ${r?.message || r?.text?.slice(0, 200) || ""}`);
  for (let i = 0; i < moves.length; i++) {
    const after = await moves[i].read();
    const got = round2((after ?? NaN) - (before[i] ?? NaN));
    check(`${name}: ${moves[i].label} ${moves[i].delta >= 0 ? "+" : ""}${fmt(moves[i].delta)}`, eq(got, moves[i].delta),
      `moved ${fmt(got)} (before ${fmt(before[i])}, after ${fmt(after)})`);
  }
  return r;
}
// An operation that must be REFUSED and change nothing.
async function refused(name, action, reads) {
  const before = []; for (const r of reads) before.push(await r());
  const r = await action();
  check(`${name}: refused`, r && r.success === false && r.status < 500, `${r?.status} ${r?.message}`);
  const after = []; for (const rd of reads) after.push(await rd());
  check(`${name}: nothing changed`, before.every((b, i) => eq(b, after[i])), `before ${before.map(fmt)} after ${after.map(fmt)}`);
}

const txn = (type, srcType, srcId, dstType, dstId, amount, currency, description) => ({
  transactionType: type, sourceAccountType: srcType, sourceAccountId: srcId, destAccountType: dstType, destAccountId: dstId,
  amount, currency, counterAmount: null, counterCurrency: null, description, notes: null, exchangeRate: null, paymentMethod: 0,
});

(async () => {
  console.log(`SARIFF accuracy test — ${BASE}\n`);
  T = await login(S.ugOffice);
  if (!check("Ugandan office signs in", !!T)) return done();
  const A = S.client.id, TILL = S.tillId;
  const wallets = list(await get("/api/mpesa"));
  const MTN = wallets.find((w) => w.agentNumber === "E2E-MTN-1")?.id;
  const MPESA = wallets.find((w) => w.agentNumber === "E2E-MP-1")?.id;
  check("Seed wallets found (MTN + M-Pesa)", !!MTN && !!MPESA, JSON.stringify(wallets.map((w) => w.agentNumber)));

  // ---------- new accounts open with exactly their opening balance
  // a bureau has one till per currency: use the USD till if an earlier suite made it
  let USDTILL = list(await get("/api/cash")).find((c) => c.currency === USD)?.id;
  if (!USDTILL) {
    const usdTill = await api("POST", "/api/cash", T, { currency: USD, openingBalance: 2000 });
    check("USD cash till created", usdTill.success, usdTill.message);
    USDTILL = usdTill.data?.id;
    check("USD till opens at exactly 2,000", eq(await bal.cash(USDTILL), 2000), await bal.cash(USDTILL));
  } else {
    const second = await api("POST", "/api/cash", T, { currency: USD, openingBalance: 2000 });
    check("A second USD till is refused (one till per currency)", second.success === false && second.status < 500, `${second.status} ${second.message}`);
  }
  // stock the USD till the way a bureau does: a client deposits dollars
  if ((Number(await bal.cash(USDTILL)) || 0) < 1000)
    await op("Client A deposits USD 1,500 cash (USD till)",
      () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, A, Acc.Cash, USDTILL, 1500, USD, "USD deposit")),
      [{ label: "client A USD", read: () => bal.client(A, USD), delta: 1500 }, { label: "USD till", read: () => bal.cash(USDTILL), delta: 1500 }]);
  const usdHeld = Number(await bal.cash(USDTILL)) || 0;
  const FUND = Math.min(500, Math.floor(usdHeld / 2));
  check("USD till holds enough to stock the float", FUND >= 1, `USD ${usdHeld}`);

  const bank = await api("POST", "/api/bank", T, { bankName: "Stanbic Bank", accountNumber: "9030012345678", accountName: "Test Kampala Bureau", branchCode: "KLA01", currency: UGX, openingBalance: 5000000 });
  check("UGX bank account created", bank.success, bank.message);
  const BANK = bank.data?.id;
  check("Bank opens at exactly 5,000,000", eq(await bal.bank(BANK), 5000000), await bal.bank(BANK));

  const cb = await api("POST", "/api/client", T, { fullName: "Test Brian Okello", whatsAppNumber: "+256772000444", email: null, idPassport: "CM90011223", clientType: 1, password: null, openingBalanceKES: 0, openingBalanceUSD: 0, openingBalanceHome: 250000 });
  check("Second client created with UGX opening 250,000", cb.success, cb.message);
  const B = cb.data?.id;
  check("Second client opens at exactly UGX 250,000", eq(await bal.client(B, UGX), 250000), await bal.client(B, UGX));

  // ---------- ordinary postings
  await op("Deposit UGX 70,000 (client A → till)",
    () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, A, Acc.Cash, TILL, 70000, UGX, "Accuracy deposit")),
    [{ label: "client A", read: () => bal.client(A, UGX), delta: 70000 }, { label: "till", read: () => bal.cash(TILL), delta: 70000 }]);
  await op("Withdrawal UGX 30,000 (client A ← till)",
    () => api("POST", "/api/transaction", T, txn(Txn.Debit, Acc.Client, A, Acc.Cash, TILL, 30000, UGX, "Accuracy withdrawal")),
    [{ label: "client A", read: () => bal.client(A, UGX), delta: -30000 }, { label: "till", read: () => bal.cash(TILL), delta: -30000 }]);
  await op("Till → bank UGX 50,000",
    () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Cash, TILL, Acc.Bank, BANK, 50000, UGX, "Banking")),
    [{ label: "till", read: () => bal.cash(TILL), delta: -50000 }, { label: "bank", read: () => bal.bank(BANK), delta: 50000 }]);
  const mtnDep = await op("Client B deposits UGX 40,000 through MTN",
    () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, B, Acc.Mpesa, MTN, 40000, UGX, "MTN deposit")),
    [{ label: "client B", read: () => bal.client(B, UGX), delta: 40000 }, { label: "MTN wallet", read: () => bal.wallet(MTN), delta: 40000 }]);
  // UGX is kept in whole shillings (stress test 22 Dec 2026, F11): cents are refused, not rounded.
  const cents = await api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, B, Acc.Cash, TILL, 1234.56, UGX, "Decimal deposit"));
  check("UGX 1,234.56 deposit: refused (whole shillings)", cents.success === false && /whole shillings/.test(cents.message || ""), cents.message);
  await op("Whole-shilling amount UGX 1,235 deposit",
    () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, B, Acc.Cash, TILL, 1235, UGX, "Whole deposit")),
    [{ label: "client B", read: () => bal.client(B, UGX), delta: 1235 }, { label: "till", read: () => bal.cash(TILL), delta: 1235 }]);

  const tillNow = await bal.cash(TILL);
  await refused("Withdrawal larger than the till holds",
    () => api("POST", "/api/transaction", T, txn(Txn.Debit, Acc.Client, A, Acc.Cash, TILL, tillNow + 1, UGX, "Too much")),
    [() => bal.cash(TILL), () => bal.client(A, UGX)]);
  await refused("UGX into the KES M-Pesa wallet",
    () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, A, Acc.Mpesa, MPESA, 1000, UGX, "Wrong currency")),
    [() => bal.wallet(MPESA), () => bal.client(A, UGX)]);
  if (mtnDep?.data?.id) await refused("Deleting a client transaction outside the client's statement",
    () => api("DELETE", `/api/transaction/${mtnDep.data.id}`, T, { reason: "Wrong place" }), [() => bal.client(B, UGX), () => bal.wallet(MTN)]);
  await refused("Zero amount", () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, A, Acc.Cash, TILL, 0, UGX, "Zero")), [() => bal.cash(TILL)]);
  await refused("Negative amount", () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Client, A, Acc.Cash, TILL, -5000, UGX, "Negative")), [() => bal.cash(TILL)]);
  await refused("Same account on both sides", () => api("POST", "/api/transaction", T, txn(Txn.Credit, Acc.Cash, TILL, Acc.Cash, TILL, 1000, UGX, "Self")), [() => bal.cash(TILL)]);

  // ---------- delete = exact reversal
  if (mtnDep?.data?.id)
    await op("Reverse the MTN deposit from client B's statement",
      () => api("DELETE", `/api/client/${B}/transaction/${mtnDep.data.id}`, T, { reason: "Entered twice" }),
      [{ label: "client B", read: () => bal.client(B, UGX), delta: -40000 }, { label: "MTN wallet", read: () => bal.wallet(MTN), delta: -40000 }]);

  // ---------- expense and its reversal
  const cat = await api("POST", "/api/expense/category", T, { name: "Office Rent", description: "Monthly rent" });
  check("Expense category created", cat.success, cat.message);
  const exp = await op("Expense UGX 20,000 paid from the till",
    () => api("POST", "/api/expense", T, { categoryId: cat.data?.id, description: "November rent", vendorPayee: "Kampala Properties", amount: 20000, currency: UGX, paymentMethod: 0, paymentAccountType: Acc.Cash, paymentAccountId: TILL, reference: "RENT-11", expenseDate: new Date().toISOString() }),
    [{ label: "till", read: () => bal.cash(TILL), delta: -20000 }]);
  const exp2 = await api("POST", "/api/expense", T, { categoryId: cat.data?.id, description: "Generator fuel", vendorPayee: "Shell Kampala", amount: 85000, currency: UGX, paymentMethod: 1, paymentAccountType: Acc.Bank, paymentAccountId: BANK, reference: "FUEL-3", expenseDate: new Date().toISOString() });
  check("Second expense (from bank) accepted", exp2.success, exp2.message);
  if (exp?.data?.id)
    // A deletion is a reversal: it takes a reason since 17 Dec 2026 (the manager is told why).
    await op("Delete the rent expense (reversal)", () => api("DELETE", `/api/expense/${exp.data.id}?reason=${encodeURIComponent("entered twice")}`, T),
      [{ label: "till", read: () => bal.cash(TILL), delta: 20000 }]);
  // ---------- income accounts the bureau names itself, on the real database (20 Nov; no tax)
  const made = async (name) => (await api("POST", "/api/income/accounts", T, { name }))?.data?.id
    ?? list(await get("/api/income/accounts")).find((a) => a.name === name)?.id;   // a rerun on the same database
  const COMMISSION = await made("Commission"), RENT = await made("Rent received");
  check("Income accounts created by the bureau", !!COMMISSION && !!RENT);
  const dup = await api("POST", "/api/income/accounts", T, { name: "commission" });
  check("A second \"commission\" is refused (names are unique)", dup?.success === false, JSON.stringify(dup));
  const income = async (cur) => (list((await get("/api/income/summary"))?.byCurrency).find((r) => r.currency === cur)) || { totalIncome: 0, byAccount: [] };
  const line = (r, id) => (r.byAccount || []).find((l) => l.id === id) || { amount: 0 };
  const ugx0 = await income(UGX);
  const com = await op("Commission UGX 45,000 into MTN",
    () => api("POST", "/api/income", T, { incomeAccountId: COMMISSION, destAccountType: Acc.Mpesa, destAccountId: MTN, currency: UGX, amount: 45000, description: "October" }),
    [{ label: "MTN wallet", read: () => bal.wallet(MTN), delta: 45000 }]);
  await op("Rent UGX 360,000 into the bank",
    () => api("POST", "/api/income", T, { incomeAccountId: RENT, destAccountType: Acc.Bank, destAccountId: BANK, currency: UGX, amount: 360000, description: "Shop 3, November" }),
    [{ label: "bank", read: () => bal.bank(BANK), delta: 360000 }]);
  await op("Commission KES 2,700 into the M-Pesa (KES) wallet",
    () => api("POST", "/api/income", T, { incomeAccountId: COMMISSION, destAccountType: Acc.Mpesa, destAccountId: MPESA, currency: Cur.KES, amount: 2700 }),
    [{ label: "M-Pesa wallet", read: () => bal.wallet(MPESA), delta: 2700 }]);
  await refused("Income of zero", () => api("POST", "/api/income", T, { incomeAccountId: RENT, destAccountType: Acc.Cash, destAccountId: TILL, currency: UGX, amount: 0 }), [() => bal.cash(TILL)]);
  const ugx1 = await income(UGX);
  check("Summary: commission +45,000, rent +360,000, total +405,000 (UGX only)",
    eq(round2(line(ugx1, COMMISSION).amount - line(ugx0, COMMISSION).amount), 45000) && eq(round2(line(ugx1, RENT).amount - line(ugx0, RENT).amount), 360000)
      && eq(round2(ugx1.totalIncome - ugx0.totalIncome), 405000), JSON.stringify(ugx1));
  check("E-float in the summary = the wallets' balances", eq(ugx1.eFloat, round2(list(await get("/api/mpesa")).filter((w) => w.isActive && (w.currency ?? UGX) === UGX).reduce((t, w) => t + w.balance, 0))), JSON.stringify(ugx1));
  if (com?.data?.id) {
    await op("Reverse the commission into MTN",
      () => api("DELETE", `/api/transaction/${com.data.id}`, T, { reason: "Wrong month" }),
      [{ label: "MTN wallet", read: () => bal.wallet(MTN), delta: -45000 }]);
  }
  const st = (await get(`/api/income/accounts/${COMMISSION}/statement`));
  const stU = list(st?.byCurrency).find((c) => c.currency === UGX), stK = list(st?.byCurrency).find((c) => c.currency === Cur.KES);
  check("Commission statement, UGX: +45,000 then −45,000, closing 0; the original marked reversed",
    !!stU && stU.lines.length === 2 && eq(stU.lines[0].amount, 45000) && stU.lines[0].isReversed && eq(stU.lines[1].amount, -45000) && eq(stU.closing, 0), JSON.stringify(stU));
  check("Commission statement, KES kept apart: closing 2,700", !!stK && eq(stK.closing, 2700), JSON.stringify(stK));
  check("Running totals add up line by line", !!stU && stU.lines.every((l, i) => eq(l.runningTotal, round2(stU.opening + stU.lines.slice(0, i + 1).reduce((t, x) => t + x.amount, 0)))));
  const off = await api("PUT", `/api/income/accounts/${RENT}`, T, { isActive: false });
  check("Rent switched off", off?.success === true, JSON.stringify(off));
  await refused("Income into a switched-off account", () => api("POST", "/api/income", T, { incomeAccountId: RENT, destAccountType: Acc.Cash, destAccountId: TILL, currency: UGX, amount: 1000 }), [() => bal.cash(TILL)]);
  const del = await api("DELETE", `/api/income/accounts/${RENT}`, T);
  check("An income account with postings can't be deleted", del?.success === false, JSON.stringify(del));
  await api("PUT", `/api/income/accounts/${RENT}`, T, { isActive: true });
  const fee = await op("Statement fee UGX 1,000 charged to client B (Dr client, Cr income)",
    () => api("POST", "/api/income", T, { incomeAccountId: COMMISSION, destAccountType: Acc.Client, destAccountId: B, currency: UGX, amount: 1000, description: "Statement fee" }),
    [{ label: "client B", read: () => bal.client(B, UGX), delta: -1000 }]);
  if (fee?.data?.id) {
    await op("…and reversed: client B back where she was",
      () => api("DELETE", `/api/client/${B}/transaction/${fee.data.id}`, T, { reason: "Fee waived" }),
      [{ label: "client B", read: () => bal.client(B, UGX), delta: 1000 }]);
  }
  const incomeOnly = list(await get("/api/transaction?page=1&pageSize=500&accountType=5"));
  check("The transaction list filtered to income shows only income postings", incomeOnly.length >= 4 && incomeOnly.every((t) => t.sourceAccountType === 5 || t.destAccountType === 5), `${incomeOnly.length} rows`);
  await refused("Expense larger than the account holds",
    () => api("POST", "/api/expense", T, { categoryId: cat.data?.id, description: "Too big", vendorPayee: null, amount: 999999999, currency: UGX, paymentMethod: 0, paymentAccountType: Acc.Cash, paymentAccountId: TILL, reference: null, expenseDate: new Date().toISOString() }),
    [() => bal.cash(TILL)]);

  // ---------- exchange: rates, float, trades, rounding, void
  for (const [cur, buy, sell] of [[USD, 3650, 3700], [Cur.KES, 27.5, 28.5], [Cur.EUR, 3950, 4050]]) {
    const r = await api("POST", "/api/exchange/rate", T, { buyRate: buy, sellRate: sell, foreignCurrency: cur });
    check(`Rate set for ${Object.keys(Cur)[cur]} (${buy}/${sell})`, r.success, r.message);
  }
  const rate = await api("GET", `/api/exchange/rate?currency=${USD}`, T);
  check("USD rate reads back exactly 3650 / 3700", eq(rate.data?.buyRate, 3650) && eq(rate.data?.sellRate, 3700), JSON.stringify(rate.data));

  await op("Fund float UGX 3,000,000 from the bank",
    () => api("POST", "/api/exchange/float/fund", T, { currency: UGX, amount: 3000000, sourceType: Acc.Bank, sourceAccountId: BANK, purchaseRate: null, notes: "Opening float" }),
    [{ label: "bank", read: () => bal.bank(BANK), delta: -3000000 }, { label: "float UGX", read: () => bal.float(UGX), delta: 3000000 }]);
  await op(`Fund float USD ${FUND} from the USD till`,
    () => api("POST", "/api/exchange/float/fund", T, { currency: USD, amount: FUND, sourceType: Acc.Cash, sourceAccountId: USDTILL, purchaseRate: null, notes: "USD stock" }),
    [{ label: "USD till", read: () => bal.cash(USDTILL), delta: -FUND }, { label: "float USD", read: () => bal.float(USD), delta: FUND }]);
  await op("Buy float USD 10 with UGX from the till at 3,640 (till pays UGX 36,400)",
    () => api("POST", "/api/exchange/float/fund", T, { currency: USD, amount: 10, sourceType: Acc.Cash, sourceAccountId: TILL, purchaseRate: 3640, notes: "Bought USD" }),
    [{ label: "till", read: () => bal.cash(TILL), delta: -36400 }, { label: "float USD", read: () => bal.float(USD), delta: 10 }]);
  await refused("USD float from the UGX till with no purchase rate",
    () => api("POST", "/api/exchange/float/fund", T, { currency: USD, amount: 10, sourceType: Acc.Cash, sourceAccountId: TILL, purchaseRate: null, notes: null }),
    [() => bal.cash(TILL), () => bal.float(USD)]);

  const ex = (body) => api("POST", "/api/exchange/transaction", T, { clientId: null, customRate: null, clientIdNumber: null, notes: null, foreignCurrency: USD, ...body });
  const buy = await op("Bureau BUYS USD 100 cash at 3,650",
    () => ex({ exchangeType: 0, direction: 0, amount: 100, clientName: "Walk In Customer" }),
    [{ label: "float USD", read: () => bal.float(USD), delta: 100 }, { label: "float UGX", read: () => bal.float(UGX), delta: -365000 }]);
  check("…customer receives exactly UGX 365,000", eq(buy?.data?.amountReceived, 365000), JSON.stringify(buy?.data && { given: buy.data.amountGiven, received: buy.data.amountReceived, rate: buy.data.exchangeRate }));
  await op("Bureau SELLS USD 50 cash at 3,700 (customer gives UGX 185,000)",
    () => ex({ exchangeType: 0, direction: 1, amount: 185000, clientName: "Walk In Customer" }),
    [{ label: "float UGX", read: () => bal.float(UGX), delta: 185000 }, { label: "float USD", read: () => bal.float(USD), delta: -50 }]);
  // 33.33 × 3,650 = 121,654.50: paid in whole shillings, rounded half up (F11)
  const odd = await op("Rounding: buy USD 33.33 at 3,650 = UGX 121,655 (whole shillings)",
    () => ex({ exchangeType: 0, direction: 0, amount: 33.33, clientName: "Walk In Customer" }),
    [{ label: "float USD", read: () => bal.float(USD), delta: 33.33 }, { label: "float UGX", read: () => bal.float(UGX), delta: -121655 }]);
  check("…customer receives exactly UGX 121,655", eq(odd?.data?.amountReceived, 121655), odd?.data?.amountReceived);
  // Since 16 Dec 2026 a conversion inside a client's account moves only the client's balances:
  // no money crosses the counter, so the float stays put (it used to move too, putting the
  // bureau's currency on the books twice).
  const fx = await op("Client A converts UGX 37,000 → USD 10 from his account (the float does not move)",
    () => ex({ clientId: A, exchangeType: 1, direction: 1, amount: 37000 }),
    [{ label: "client A UGX", read: () => bal.client(A, UGX), delta: -37000 }, { label: "client A USD", read: () => bal.client(A, USD), delta: 10 },
     { label: "float UGX", read: () => bal.float(UGX), delta: 0 }, { label: "float USD", read: () => bal.float(USD), delta: 0 }]);
  if (fx?.data?.id)
    await op("Void that exchange (exact reversal)", () => api("POST", `/api/exchange/transaction/${fx.data.id}/void`, T, { reason: "Customer changed mind" }),
      [{ label: "client A UGX", read: () => bal.client(A, UGX), delta: 37000 }, { label: "client A USD", read: () => bal.client(A, USD), delta: -10 },
       { label: "float UGX", read: () => bal.float(UGX), delta: 0 }, { label: "float USD", read: () => bal.float(USD), delta: 0 }]);
  const fUsd = await bal.float(USD);
  await refused("Selling more USD than the float holds",
    () => ex({ exchangeType: 0, direction: 1, amount: round2((fUsd + 100) * 3700), clientName: "Walk In Customer" }),
    [() => bal.float(USD), () => bal.float(UGX)]);
  await refused("Exchange from an account without enough money",
    () => ex({ clientId: B, exchangeType: 1, direction: 1, amount: 999999999 }), [() => bal.client(B, UGX), () => bal.float(UGX)]);
  await refused("Exchange with the home currency as the 'foreign' side",
    () => ex({ exchangeType: 0, direction: 0, amount: 1000, clientName: "Walk In Customer", foreignCurrency: UGX }), [() => bal.float(UGX)]);

  // ---------- the calculator quotes exactly what a trade would pay
  const q1 = await api("POST", "/api/exchange/calculate", T, { amount: 100, direction: 0, foreignCurrency: USD });
  check("Calculator: customer selling USD 100 gets UGX 365,000 at 3,650", eq(q1.data?.outputAmount, 365000) && eq(q1.data?.rate, 3650), JSON.stringify(q1.data));
  const q2 = await api("POST", "/api/exchange/calculate", T, { amount: 37000, direction: 1, foreignCurrency: USD });
  check("Calculator: customer paying UGX 37,000 gets USD 10 at 3,700", eq(q2.data?.outputAmount, 10) && eq(q2.data?.rate, 3700), JSON.stringify(q2.data));

  // ---------- money out of the float, and its history
  await op("Withdraw UGX 200,000 from the float back to the bank",
    () => api("POST", "/api/exchange/float/withdraw", T, { currency: UGX, amount: 200000, destinationType: Acc.Bank, destinationAccountId: BANK, notes: "Excess float" }),
    [{ label: "float UGX", read: () => bal.float(UGX), delta: -200000 }, { label: "bank", read: () => bal.bank(BANK), delta: 200000 }]);
  await op("Withdraw USD 5 from the float to the USD till",
    () => api("POST", "/api/exchange/float/withdraw", T, { currency: USD, amount: 5, destinationType: Acc.Cash, destinationAccountId: USDTILL, notes: null }),
    [{ label: "float USD", read: () => bal.float(USD), delta: -5 }, { label: "USD till", read: () => bal.cash(USDTILL), delta: 5 }]);
  const fUgx = await bal.float(UGX);
  await refused("Withdrawing more than the float holds",
    () => api("POST", "/api/exchange/float/withdraw", T, { currency: UGX, amount: round2(fUgx + 1), destinationType: Acc.Bank, destinationAccountId: BANK, notes: null }),
    [() => bal.float(UGX), () => bal.bank(BANK)]);
  await refused("Withdrawing UGX into the USD till (wrong currency)",
    () => api("POST", "/api/exchange/float/withdraw", T, { currency: UGX, amount: 1000, destinationType: Acc.Cash, destinationAccountId: USDTILL, notes: null }),
    [() => bal.float(UGX), () => bal.cash(USDTILL)]);
  const moves = list(await get("/api/exchange/float/movements?page=1&pageSize=50"));
  const w = moves.find((m) => m.type === "Withdraw" && m.currency === UGX && eq(Math.abs(m.amount), 200000));
  check("Float history shows the UGX 200,000 withdrawal", !!w, JSON.stringify(moves.slice(0, 4)));
  if (w) check("…and its balance after = balance before − 200,000", eq(w.balanceAfter, round2(w.balanceBefore - 200000)), JSON.stringify(w));
  // Newest first: within one currency, each movement must start where the one before it (in time) ended.
  let chained = true, broke = "";
  for (const cur of new Set(moves.map((m) => m.currency))) {
    const ms = moves.filter((m) => m.currency === cur);
    for (let i = 0; i + 1 < ms.length; i++)
      if (!eq(ms[i].balanceBefore, ms[i + 1].balanceAfter)) { chained = false; broke = JSON.stringify([ms[i], ms[i + 1]]); break; }
  }
  check("Float history: each movement starts where the previous one of its currency ended", chained, broke);
  check("Float history pages: pageSize=2 returns 2", list(await get("/api/exchange/float/movements?page=1&pageSize=2")).length === 2);

  // ---------- profit: only what the trades earned can be paid out, and exactly that moves
  const profitNow = async () => (await get("/api/exchange/float"))?.kesProfit;
  const earned = await profitNow();
  check("The USD sale earned a profit", earned > 0, `profit ${fmt(earned)}`);
  const pay = Math.min(1000, round2(earned));
  if (pay > 0)
    await op(`Pay UGX ${fmt(pay)} of exchange profit to the till`,
      () => api("POST", "/api/exchange/float/settle-profit", T, { currency: UGX, amount: pay, destinationType: Acc.Cash, destinationAccountId: TILL, notes: "Profit to till" }),
      [{ label: "float UGX", read: () => bal.float(UGX), delta: -pay }, { label: "till", read: () => bal.cash(TILL), delta: pay }, { label: "profit", read: profitNow, delta: -pay }]);
  const left = await profitNow();
  await refused("Paying out more profit than was earned",
    () => api("POST", "/api/exchange/float/settle-profit", T, { currency: UGX, amount: round2(left + 1), destinationType: Acc.Cash, destinationAccountId: TILL, notes: null }),
    [() => bal.float(UGX), () => bal.cash(TILL), profitNow]);

  // ---------- low-float alerts follow the thresholds set
  const fNow = await bal.float(UGX);
  const th = await api("PUT", "/api/exchange/alerts/thresholds", T, { lowKesThreshold: round2(fNow + 1), lowUsdThreshold: 0, largeTransactionThreshold: 10000000 });
  check("Alert thresholds saved", th.success, th.message);
  const al = list(await get("/api/exchange/alerts"));
  check("Float just below its threshold raises a low-balance alert for UGX", al.some((a) => a.alertType === "LowBalance" && a.currency === UGX && eq(a.currentBalance, fNow)), JSON.stringify(al));
  await api("PUT", "/api/exchange/alerts/thresholds", T, { lowKesThreshold: 0, lowUsdThreshold: 0, largeTransactionThreshold: 10000000 });
  check("Threshold at 0: no low-balance alert", !list(await get("/api/exchange/alerts")).some((a) => a.alertType === "LowBalance"));
  check("Negative thresholds are refused", (await api("PUT", "/api/exchange/alerts/thresholds", T, { lowKesThreshold: -1, lowUsdThreshold: 0, largeTransactionThreshold: 0 })).success === false);

  // ---------- the day: opening count, then the closing count and its variance
  const [openUgx, openUsd] = [await bal.float(UGX), await bal.float(USD)];
  const opening = await api("POST", "/api/exchange/daily/opening", T, { kesCount: openUgx, usdCount: openUsd, notes: "Counted at open" });
  check("Opening count recorded", opening.success, opening.message);
  check(`Opening = the counts given (UGX ${fmt(openUgx)}, USD ${fmt(openUsd)})`, eq(opening.data?.openingKes, openUgx) && eq(opening.data?.openingUsd, openUsd), JSON.stringify(opening.data));
  check("A second opening count the same day is refused", (await api("POST", "/api/exchange/daily/opening", T, { kesCount: 1, usdCount: 1, notes: null })).success === false);
  await op("Bureau BUYS USD 20 after opening (UGX 73,000 out)",
    () => ex({ exchangeType: 0, direction: 0, amount: 20, clientName: "Walk In Customer" }),
    [{ label: "float USD", read: () => bal.float(USD), delta: 20 }, { label: "float UGX", read: () => bal.float(UGX), delta: -73000 }]);
  const [sysUgx, sysUsd] = [await bal.float(UGX), await bal.float(USD)];
  const closing = await api("POST", "/api/exchange/daily/closing", T, { kesCount: round2(sysUgx - 1500), usdCount: sysUsd, notes: "UGX 1,500 short" });
  check("Closing count recorded", closing.success, closing.message);
  check(`Closing = the system float (UGX ${fmt(sysUgx)}, USD ${fmt(sysUsd)})`, eq(closing.data?.closingKes, sysUgx) && eq(closing.data?.closingUsd, sysUsd), JSON.stringify(closing.data));
  check("Closing variance = counted − system: UGX −1,500, USD 0", eq(closing.data?.kesVariance, -1500) && eq(closing.data?.usdVariance, 0), `UGX ${closing.data?.kesVariance}, USD ${closing.data?.usdVariance}`);
  check("The day is marked closed", closing.data?.isClosed === true);
  check("Closing the same day twice is refused", (await api("POST", "/api/exchange/daily/closing", T, { kesCount: sysUgx, usdCount: sysUsd, notes: null })).success === false);
  const today = await get("/api/exchange/daily/today");
  check("Today's sheet shows the recorded opening and the variance", eq(today?.openingKes, openUgx) && eq(today?.kesVariance, -1500), JSON.stringify(today));
  // S4 (stress test, 19 Dec 2026): a closed day is closed; the manager reopens it.
  const afterClose = await ex({ exchangeType: 0, direction: 0, amount: 5, clientName: "Walk In Customer" });
  check("S4: a trade after the day is closed is refused", afterClose.success === false && /closed/.test(afterClose.message || ""), afterClose.message);
  const reopen = await api("POST", "/api/exchange/daily/reopen", T);
  check("S4: the manager reopens the day", reopen.success === true && reopen.data?.isClosed === false, reopen.message);
  const reopenedDay = await get("/api/exchange/daily/today");
  check("S5: today's sheet adds up: opening + trades + fundings/withdrawals = the float", (() => {
    const t = (reopenedDay?.transfers || []).find((x) => x.currency === UGX) || { in: 0, out: 0 };
    return eq(round2(reopenedDay.openingKes - (reopenedDay.openingKesVariance || 0) + reopenedDay.kesVolumeIn - reopenedDay.kesVolumeOut + t.in - t.out), reopenedDay.closingKes);
  })(), JSON.stringify(reopenedDay));
  const afterReopen = await ex({ exchangeType: 0, direction: 0, amount: 5, clientName: "Walk In Customer" });
  check("S4: …and trades go through again", afterReopen.success === true, afterReopen.message);

  // ---------- invoice arithmetic (worked out here)
  const items = [{ description: "Currency consultancy", quantity: 2, unitPrice: 150000 }, { description: "Courier", quantity: 3, unitPrice: 12500.5 }];
  // UGX has no cents (S6, 23 Dec 2026): each line and the tax are whole shillings, halves up.
  const sub = items.reduce((s, i) => s + Math.round(i.quantity * i.unitPrice), 0); // 300,000 + 37,502
  const tax = Math.round(sub * 0.18), disc = 10000, total = sub + tax - disc;      // 60,750; 388,252
  const due = new Date(Date.now() + 14 * 864e5).toISOString();
  const inv = await api("POST", "/api/invoice", T, { clientId: A, clientName: "Test Amina", clientEmail: null, clientPhone: S.client.phone, clientAddress: "Kampala", dueDate: due, currency: UGX, items, taxRate: 18, discountAmount: disc, notes: "Thank you", terms: "Pay within 14 days" });
  check("Invoice created", inv.success, inv.message);
  check(`Invoice subtotal ${fmt(sub)}, tax ${fmt(tax)}, total ${fmt(total)}`,
    eq(inv.data?.subtotal, sub) && eq(inv.data?.taxAmount, tax) && eq(inv.data?.total, total),
    JSON.stringify({ subtotal: inv.data?.subtotal, tax: inv.data?.taxAmount, total: inv.data?.total }));
  check("Invoice total = subtotal + tax − discount exactly", eq(inv.data?.total, round2(inv.data?.subtotal + inv.data?.taxAmount - inv.data?.discountAmount)), JSON.stringify(inv.data));

  // ---------- reconciliation
  const tillBal = await bal.cash(TILL);
  const rec = await api("POST", "/api/reconciliation", T, { accountType: Acc.Cash, accountId: TILL, actualBalance: tillBal - 2500, notes: "Counted at close" });
  check("Reconciliation created", rec.success, rec.message);
  check("Reconciliation expected balance = the till's balance", eq(rec.data?.expectedBalance, tillBal), `${rec.data?.expectedBalance} vs ${tillBal}`);
  check("Reconciliation variance = counted − expected = −2,500", eq(rec.data?.variance, -2500), rec.data?.variance);

  // ---------- statements: closing = balance, running balance chains, opening + movement = closing
  async function statement(label, path, current) {
    const st = await get(path);
    if (!check(`${label} statement loads`, !!st, path)) return;
    check(`${label} statement closing = account balance (${fmt(current)})`, eq(st.closingBalance, current), `closing ${fmt(st.closingBalance)}`);
    const lines = [...(st.transactions || [])].sort((a, b) => new Date(a.date) - new Date(b.date));
    let chain = true, where = "";
    for (let i = 1; i < lines.length; i++)
      if (!eq(lines[i].balanceBefore, lines[i - 1].balanceAfter)) { chain = false; where = `line ${i}: before ${lines[i].balanceBefore} ≠ previous after ${lines[i - 1].balanceAfter}`; break; }
    check(`${label} statement running balance chains line to line (${lines.length} lines)`, chain, where);
    if (lines.length) check(`${label} statement: last line's balance = closing`, eq(lines.at(-1).balanceAfter, st.closingBalance), `${lines.at(-1).balanceAfter} vs ${st.closingBalance}`);
    check(`${label} statement: opening + money in − money out = closing`,
      eq(round2(st.openingBalance + (st.netMovement ?? 0)), st.closingBalance),
      `opening ${st.openingBalance} + net ${st.netMovement} vs closing ${st.closingBalance}`);
  }
  await statement("Client A (UGX)", `/api/client/${A}/statement?currency=${UGX}`, await bal.client(A, UGX));
  await statement("Client B (UGX)", `/api/client/${B}/statement?currency=${UGX}`, await bal.client(B, UGX));
  await statement("UGX till", `/api/cash/statement/${UGX}`, await bal.cash(TILL));
  await statement("USD till", `/api/cash/statement/${USD}`, await bal.cash(USDTILL));
  await statement("Bank", `/api/bank/${BANK}/statement`, await bal.bank(BANK));
  await statement("MTN wallet", `/api/mpesa/${MTN}/statement`, await bal.wallet(MTN));

  // ---------- totals on the dashboard and reports = sum of the accounts
  const tills = list(await get("/api/cash"));
  const banks = list(await get("/api/bank"));
  const dash = await get("/api/dashboard");
  const sumOf = (rows, cur) => round2(rows.filter((t) => t.currency === cur).reduce((s, t) => s + t.balance, 0));
  for (const cur of [UGX, USD]) {
    const row = (dash?.byCurrency || []).find((c) => c.currency === cur);
    const code = Object.keys(Cur)[cur];
    check(`Dashboard ${code} cash = sum of ${code} tills (${fmt(sumOf(tills, cur))})`, eq(row?.cash, sumOf(tills, cur)), `dashboard shows ${fmt(row?.cash)}`);
    check(`Dashboard ${code} bank = sum of ${code} banks (${fmt(sumOf(banks, cur))})`, eq(row?.bank ?? 0, sumOf(banks, cur)), `dashboard shows ${fmt(row?.bank)}`);
  }
  const mm = dash?.mobileMoneyByCurrency || [];
  const mtnBal = await bal.wallet(MTN), mpBal = await bal.wallet(MPESA);
  check(`Dashboard mobile money UGX = MTN wallet (${fmt(mtnBal)})`, eq(mm.find((x) => x.currency === UGX)?.amount, mtnBal), JSON.stringify(mm));
  check(`Dashboard mobile money KES = M-Pesa wallet (${fmt(mpBal)})`, eq(mm.find((x) => x.currency === Cur.KES)?.amount, mpBal), JSON.stringify(mm));
  check("Dashboard 'Total M-Pesa' counts only home-currency (UGX) wallets", eq(dash?.totalMpesa, mtnBal), `totalMpesa ${dash?.totalMpesa}, MTN ${mtnBal}, M-Pesa(KES) ${mpBal}`);

  const rep = await api("GET", "/api/report/client-balances", T);
  check("Client balances report loads", rep.success, rep.message);
  const clients = list(await get("/api/client?page=1&pageSize=100"));
  let owedTo = 0, owedBy = 0;
  for (const c of clients) { const b = (c.otherBalances || []).find((x) => x.currency === UGX)?.balance ?? 0; if (b > 0) owedTo += b; else owedBy -= b; }
  const ru = (rep.data?.byCurrency || []).find((x) => x.currency === UGX);
  check(`Client balances report: UGX owed to clients = ${fmt(round2(owedTo))}`, eq(ru?.totalCredit, round2(owedTo)), JSON.stringify(ru));
  check(`Client balances report: UGX owed by clients = ${fmt(round2(owedBy))}`, eq(ru?.totalDebit ?? 0, round2(owedBy)), JSON.stringify(ru));

  // ---------- the trial balance over everything this suite posted (owner, 18 Dec 2026: "the difference must be zero")
  const tb = await api("GET", "/api/report/trial-balance", T);
  check("Trial balance loads", tb.success === true, tb.message);
  for (const c of tb.data?.currencies || [])
    check(`Trial balance ${c.code}: debits ${fmt(c.totalDebit)} = credits ${fmt(c.totalCredit)} (difference 0)`, eq(c.difference, 0), `difference ${fmt(c.difference)}`);
  check("Trial balance: every account holds what its opening and postings make", tb.data?.ok === true, (tb.data?.problems || []).join(" | "));
  // 19 Dec 2026 (fix list TB1–TB7): every check runs and passes, the home-currency total is explained,
  // a past day loads, and three tampers (a wrong float, a funding's bank side, an exchange's leg) are caught.
  for (const c of tb.data?.checks || []) check(`Trial balance check: ${c.name}`, c.ok === true, c.detail);
  check("Trial balance: the home-currency total is worked out", tb.data?.home?.available === true, tb.data?.home?.reason);
  check("Trial balance: nothing unexplained in the home currency", eq(tb.data?.home?.notExplained, 0) && tb.data?.home?.ok === true, JSON.stringify(tb.data?.home?.lines));
  check("Trial balance: home debits = home credits", eq(tb.data?.home?.totalDebit, tb.data?.home?.totalCredit), `${tb.data?.home?.totalDebit} / ${tb.data?.home?.totalCredit}`);
  check("Trial balance: every line is one closing balance, debit or credit",
    (tb.data?.currencies || []).every((c) => c.lines.every((l) => !(l.debit > 0 && l.credit > 0))), "a line with both columns");
  const yesterday = new Date(Date.now() + 3 * 3600e3 - 86400e3).toISOString().slice(0, 10);   // Nairobi
  const past = await api("GET", `/api/report/trial-balance?asOf=${yesterday}`, T);
  check(`Trial balance as of ${yesterday} loads, balanced, as a past day`, past.success === true && past.data?.isToday === false
    && (past.data?.currencies || []).every((c) => eq(c.difference, 0)), past.message);
  const future = await api("GET", "/api/report/trial-balance?asOf=2099-01-01", T);
  check("Trial balance for a day still to come is refused", future.success === false, future.message);
  if (process.env.TB_TAMPER_DB) {
    const { execFileSync } = await import("node:child_process");
    const sql = (q) => execFileSync("psql", [process.env.TB_TAMPER_DB, "-v", "ON_ERROR_STOP=1", "-qtAc", q], { encoding: "utf8" });
    const again = async () => (await api("GET", "/api/report/trial-balance", T)).data;
    const failed = (d, name) => d && d.ok === false && (d.checks || []).some((c) => c.name.startsWith(name) && c.ok === false);
    sql(`UPDATE "ExchangeFloats" SET "KesBalance" = "KesBalance" + 5000`);
    try { const d = await again(); check("Tamper: KES 5,000 put in the float in the database → Not balanced", failed(d, "The float holds"), (d?.problems || []).join(" | ")); }
    finally { sql(`UPDATE "ExchangeFloats" SET "KesBalance" = "KesBalance" - 5000`); }
    sql(`UPDATE "Transactions" SET "Amount" = "Amount" - 10000 WHERE "Id" IN (SELECT "TransactionId" FROM "FloatMovements" WHERE "TransactionId" IS NOT NULL AND "MovementType" = 0)`);
    try { const d = await again(); check("Tamper: a funding's bank side 10,000 short → Not balanced", failed(d, "Every float funding"), (d?.problems || []).join(" | ")); }
    finally { sql(`UPDATE "Transactions" SET "Amount" = "Amount" + 10000 WHERE "Id" IN (SELECT "TransactionId" FROM "FloatMovements" WHERE "TransactionId" IS NOT NULL AND "MovementType" = 0)`); }
    sql(`UPDATE "FloatMovements" SET "Reference" = 'LOST-' || "Reference" WHERE "MovementType" = 3 AND "Reference" LIKE 'EXC-%'`);
    try { const d = await again(); check("Tamper: an exchange's pay-out leg lost → Not balanced", failed(d, "Every exchange"), (d?.problems || []).join(" | ")); }
    finally { sql(`UPDATE "FloatMovements" SET "Reference" = substr("Reference", 6) WHERE "MovementType" = 3 AND "Reference" LIKE 'LOST-EXC-%'`); }
    check("Tampers put back: balanced again", (await again())?.ok === true, "");
  }

  writeFileSync(STATE_FILE, JSON.stringify({ ...S, usdTillId: USDTILL, bankId: BANK, clientB: B, invoiceId: inv.data?.id }, null, 2));
  done();
})().catch((e) => { check("accuracy test crashed", false, e.stack); done(); });
