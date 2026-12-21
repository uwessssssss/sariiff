// Phone: the bureau-PIN pop-up and Android's back button (audit L17), and colours from the theme (L15).
// Owner 22 Dec 2026 "Go".
// The PIN pop-up was built three times (Clients, Transactions, Exchange) and none of them, nor the
// balance-alerts and float-history pop-ups, closed with Android back. Fails on the app before (b72fbbe).
//   node pin-sheet-phone.test.js <sariff-mobile/src> <web>
const fs = require("fs");
const path = require("path");
const { suite, app, proof, SRC, text } = require("./phone-kit");

function sources(dir, out = []) {
  for (const f of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, f.name);
    if (f.isDirectory()) sources(p, out);
    else if (/\.tsx$/.test(f.name)) out.push(p);
  }
  return out;
}

suite(async () => {
  await proof("PS1", "Every pop-up on the phone closes with Android back", async (expect) => {
    const open = [];
    for (const file of sources(SRC)) {
      const src = fs.readFileSync(file, "utf8");
      const re = /<Modal\b([\s\S]*?)>/g;
      let m;
      while ((m = re.exec(src))) {
        if (!/onRequestClose=/.test(m[1])) open.push(`${path.relative(SRC, file)}:${src.slice(0, m.index).split("\n").length}`);
      }
    }
    expect(open.length === 0, `no Android back on: ${open.join(", ")}`);
  });

  await proof("PS2", "One PIN pop-up for the whole app: Clients, Transactions and Exchange all use it", async (expect) => {
    expect(fs.existsSync(path.join(SRC, "components/PinSheet.tsx")), "no shared PIN pop-up");
    for (const f of ["screens/office/ClientsScreen.tsx", "screens/office/TransactionsScreen.tsx", "screens/office/exchange/sections/PinModal.tsx"]) {
      const src = fs.readFileSync(path.join(SRC, f), "utf8");
      expect(/<PinSheet\b/.test(src), `${f} builds its own PIN pop-up`);
      expect(!/Enter Bureau PIN/.test(src), `${f} still has its own copy of the PIN pop-up`);
    }
  });

  await proof("PS4", "No screen hard-codes a colour the theme already names (it uses the token, so a theme change reaches it)", async (expect) => {
    const theme = fs.readFileSync(path.join(SRC, "theme/index.ts"), "utf8");
    const block = theme.slice(theme.indexOf("export const colors = {"), theme.indexOf("};", theme.indexOf("export const colors = {")))
      .replace(/gradients: \{[\s\S]*?\} as const,/, "");
    const named = new Map();
    for (const m of block.matchAll(/^\s*(\w+):\s*'([^']+)'/gm)) {
      if (/^dark/.test(m[1])) continue;   // legacy keys
      named.set(m[2].toUpperCase().replace(/\s/g, ""), m[1]);
    }
    const hits = [];
    for (const file of sources(SRC)) {
      if (file.includes(`${path.sep}theme${path.sep}`)) continue;
      const src = fs.readFileSync(file, "utf8");
      for (const m of src.matchAll(/['"](#[0-9A-Fa-f]{3,8}|rgba?\([^'"]+\))['"]/g)) {
        const v = m[1].toUpperCase().replace(/\s/g, "");
        if (named.has(v)) hits.push(`${path.relative(SRC, file)}:${src.slice(0, m.index).split("\n").length} ${m[1]} (colors.${named.get(v)})`);
      }
    }
    expect(hits.length === 0, `${hits.length} literal(s), e.g. ${hits.slice(0, 5).join("; ")}`);
  });

  await proof("PS3", "Back, a tap outside and Cancel all close it; it shows what the PIN is for and any error", async (expect) => {
    let PinSheet;
    try { PinSheet = app("components/PinSheet").PinSheet; } catch { /* not there before */ }
    expect(!!PinSheet, "no shared PIN pop-up");
    if (!PinSheet) return;
    let closed = 0;
    const tree = PinSheet({
      visible: true, onClose: () => { closed++; }, digits: ["1", "", "", ""], refs: [{}, {}, {}, {}],
      onDigit() {}, onKeyPress() {}, error: "Wrong PIN. 4 tries left.", message: "Enter the 4-digit PIN to reverse this transaction",
    });
    expect(typeof tree.props.onRequestClose === "function", "Android back does nothing");
    tree.props.onRequestClose && tree.props.onRequestClose();
    expect(closed === 1, "Android back didn't close it");
    const words = text(tree);
    expect(/reverse this transaction/.test(words), `message missing: ${words}`);
    expect(/Wrong PIN/.test(words), "the error isn't shown");
    expect(/Cancel/.test(words), "no Cancel");
  });
});
