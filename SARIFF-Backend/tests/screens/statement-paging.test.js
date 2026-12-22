// Statements open on their newest lines (stress test 22 Dec 2026, F8). Owner: "do what is most appropriate".
// A till's whole life was sent every time its statement opened: 7.9 MB at four years of data.
// The web pop-up now asks for the newest 500, says so, and fetches every line for "Show all",
// the PDF and print. The phone's client sheet asks for the 30 it shows. Fails on the app before (8e02636).
//   node statement-paging.test.js <web under test> <web with node_modules> <sariff-mobile/src under test> [--expect-fail]
const fs = require("fs");
const path = require("path");
const zlib = require("zlib");
const os = require("os");
const { world, withBrowser, suite, signedInBureau, app, mount, text, find, tag, pressable, tick, proof, server, toasts } = require("./kit");

const UGX = 2;
const noop = () => {};
const PHONE = path.resolve(process.argv.slice(2).filter((a) => !a.startsWith("--"))[2] || ".");

// A till with 1,200 lines in the period; the newest first, like the API.
const ALL = Array.from({ length: 1200 }, (_, i) => `LINE-${String(1200 - i).padStart(4, "0")}`);
const statement = (take) => {
  const lines = take ? ALL.slice(0, take) : ALL;
  return { openingBalance: 0, closingBalance: 1200, totalDebit: 1200, totalCredit: 0, periodStart: "", periodEnd: "", totalLines: ALL.length,
    transactions: lines.map((w) => ({ transactionId: w, transactionCode: w, date: "2026-12-10T09:30:00Z", description: w, debit: 1, credit: 0, balanceAfter: 1 })) };
};
const takeOf = (url) => { const m = /[?&]take=(\d+)/.exec(url); return m ? Number(m[1]) : undefined; };

suite(async () => {
  await signedInBureau(UGX);
  const { StatementModal } = app("components/office/StatementModal");
  world.context = { user: { companyName: "Kampala Bureau" } };
  // proof() resets the server's answers, so each test sets them again
  const answer = () => server.reply((url) => (url.includes("/statement") ? statement(takeOf(url)) : undefined));
  let m;
  const settle = async () => { for (let i = 0; i < 5; i++) { await tick(10); m.render(); } return m.tree; };

  await proof("SP1", "A statement opens asking for its newest 500 lines, not the account's whole life", async (expect) => {
    answer();
    await withBrowser(async () => {
      m = mount(StatementModal, { kind: "cash", cashCurrency: UGX, title: "UGX till", currency: UGX, currencies: [UGX], onClose: noop });
      await settle();
    });
    const asked = server.requests.filter((r) => r.url.includes("/statement"));
    expect(asked.length > 0, "the statement was never asked for");
    expect(asked.every((r) => takeOf(r.url) === 500), `asked for: ${asked.map((r) => r.url).join(" | ")}`);
    const t = text(m.tree);
    expect(/LINE-1200/.test(t) && !/LINE-0001/.test(t), `the screen should show the newest lines only; it shows: ${t.replace(/\s+/g, " ").slice(0, 400)}`);
  });

  await proof("SP2", "It says it shows the newest 500 of 1,200, and Show all brings the rest", async (expect) => {
    const t = text(m.tree);
    expect(/newest 500 of 1,200 lines/.test(t), "no word that only the newest lines are shown");
    const all = pressable(m.tree, /^Show all$/);
    expect(!!all, "no Show all");
    if (!all) return;
    answer();
    await withBrowser(async () => { all.props.onClick(); await settle(); });
    const asked = server.requests.filter((r) => r.url.includes("/statement"));
    expect(asked.length > 0 && asked.every((r) => takeOf(r.url) === undefined), `Show all asked for: ${asked.map((r) => r.url).join(" | ")}`);
    expect(/LINE-0001/.test(text(m.tree)), "the oldest line is still not shown");
  });

  await proof("SP3", "The PDF carries every line of the period, even when only the newest are on screen", async (expect) => {
    answer();
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "stmt-")); const cwd = process.cwd();
    process.chdir(dir);
    try {
      await withBrowser(async () => {
        const fresh = mount(StatementModal, { kind: "bank", accountId: "b1", title: "Stanbic", currency: UGX, currencies: [UGX], onClose: noop });
        for (let i = 0; i < 5; i++) { await tick(10); fresh.render(); }
        expect(!/LINE-0001/.test(text(fresh.render())), "the screen holds every line, so this PDF proves nothing about lines off screen");
        const pdf = pressable(fresh.render(), /^PDF$/);
        expect(!!pdf, "PDF button not found");
        if (pdf) pdf.props.onClick();
        for (let i = 0; i < 10; i++) await tick(20);
      });
    } finally { process.chdir(cwd); }
    const file = fs.readdirSync(dir).find((f) => f.endsWith(".pdf"));
    expect(!!file, `no PDF written: ${JSON.stringify(toasts)}`);
    if (!file) return;
    const raw = fs.readFileSync(path.join(dir, file));
    let words = raw.toString("latin1");
    for (let at = raw.indexOf("stream"); at >= 0; at = raw.indexOf("stream", at + 6)) {
      const start = raw[at + 6] === 13 ? at + 8 : at + 7; const end = raw.indexOf("endstream", start);
      if (end < 0) break;
      try { words += zlib.inflateSync(raw.subarray(start, end)).toString("latin1"); } catch { /* not compressed */ }
    }
    expect(/LINE-1200/.test(words) && /LINE-0001/.test(words), "the PDF misses the lines that were not on screen");
  });

  await proof("SP4", "Phone: the client sheet asks for the 30 lines it shows, not the client's whole history", async (expect) => {
    const src = fs.readFileSync(path.join(PHONE, "screens/office/ClientsScreen.tsx"), "utf8");
    const api = fs.readFileSync(path.join(PHONE, "services/api/clients.ts"), "utf8");
    const calls = src.match(/getClientStatement\([^)]*\)/g) || [];
    expect(calls.length > 0, "the client sheet never loads a statement");
    expect(calls.every((c) => c.split(",").length >= 5), `called without a line count: ${calls.join(" | ")}`);
    expect(/take=\$\{take\}/.test(api), "the phone's statement call can't ask for a line count");
  });
  world.context = undefined;
});
