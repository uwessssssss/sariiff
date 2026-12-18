// Phone: audit group 3, design (audit of 16 Dec 2026; owner, 18 Dec: "Go"). H11, M25, M26, M27, M0.
// Every test fails on the app before (dec2257).
//   TZ=Africa/Nairobi node design-phone.test.js <sariff-mobile/src> <web>
const { suite, app, mount, text, find, tick, proof, server, world, signedIn, SRC } = require("./phone-kit");
const fs = require("fs"), path = require("path");

const noop = () => {};
const draw = async (m, times = 4) => { for (let i = 0; i < times; i++) { await tick(15); try { m.render(); } catch (e) { m.failed = e; } } return m.tree; };
const manager = { user: { id: "u1", code: "NB-1", fullName: "Amina Hassan", role: 1, companyName: "Nairobi Bureau", staffRole: "Manager" }, logout: noop, isAuthenticated: true };
const down = { __status: 503, __text: "<html><body>Service Unavailable</body></html>" };

function lum(h) {
  h = h.replace("#", ""); const c = [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16) / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
}
const contrast = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };
function walk(dir, out = []) {
  for (const f of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, f.name);
    if (f.isDirectory()) walk(p, out); else if (p.endsWith(".tsx")) out.push(p);
  }
  return out;
}

suite(async () => {
  signedIn();
  app("hooks/useBaseCurrency").resetBaseCurrency();

  for (const [id, screen, re, what] of [
    ["DP1", "screens/office/TransactionsScreen", /\/api\/transaction(\?|$)/, "transactions"],
    ["DP2", "screens/office/ClientsScreen", /\/api\/client(\?|$)/, "clients"],
    ["DP3", "screens/office/ExpensesScreen", /\/api\/expense(\?|$)/, "expenses"],
  ]) {
    await proof(id, `H11: ${what} that fail to load say so, with Try again, not "No ${what}"`, async (expect) => {
      try {
        world.context = manager;
        let up = false;
        server.reply((url) => {
          const u = url.split("?")[0];
          if (u.includes("/currencies")) return { baseCurrency: 0, currencies: [] };
          if (re.test(url) && !up) return down;
          if (re.test(url)) return { items: [], totalPages: 1, totalCount: 0 };
          return undefined;
        });
        const m = mount(app(screen).default, {});
        await draw(m, 6);
        const t = text(m.tree);
        expect(new RegExp(`Couldn't load ${what}`).test(t) && !new RegExp(`No ${what}`).test(t), `shown: ${t.slice(0, 300)}`);
        const retry = find(m.tree, (e) => typeof e.props.onPress === "function" && /Try again/.test(text(e)))[0];
        expect(!!retry, "no Try again");
        if (retry) { up = true; retry.props.onPress(); await draw(m, 6); expect(!/Couldn't load/.test(text(m.tree)), "Try again didn't clear the message"); }
      } finally { world.context = undefined; }
    });
  }

  await proof("DP4", "M26: a network failure reads in plain words, not \"Network request failed\"", async (expect) => {
    server.reply(() => { throw new TypeError("Network request failed"); });
    const r = await app("services/api").getClients(1, 25);
    expect(r.success === false && !/Network request failed/.test(r.message) && /Couldn't reach Sarif/.test(r.message), `message: ${r.message}`);
    let errors = null;
    try { errors = app("utils/errors"); } catch { /* missing before */ }
    expect(!!errors && errors.plainError(new Error("undefined is not an object")) === "Something went wrong. Please try again.", "caught errors are shown raw");
    const raw = walk(path.join(SRC, "screens")).filter((f) => /text2:\s*(e|err)\.message\b/.test(fs.readFileSync(f, "utf8")));
    expect(raw.length === 0, `raw error text in: ${raw.map((f) => path.relative(SRC, f)).join(", ")}`);
  });

  await proof("DP5", "M25 + M0: amounts have separators and a code, the same as the web", async (expect) => {
    const t = app("types");
    const cases = [[t.formatCurrency(-1500000, 2), "-UGX 1,500,000"], [t.formatCurrency(7750, 1), "USD 7,750.00"], [t.formatCurrency(12.5, 3), "EUR 12.50"],
      [t.formatCurrency(1500, 0), "KES 1,500.00"], [t.formatCurrency(-0.001, 0), "KES 0.00"]];
    if (typeof t.formatSigned === "function") cases.push([t.formatSigned(1500, 0), "+KES 1,500.00"], [t.formatSigned(-250, 1), "-USD 250.00"]);
    else cases.push(["(no formatSigned)", "+KES 1,500.00"]);
    const wrong = cases.filter(([g, w]) => g !== w);
    expect(wrong.length === 0, `wrong: ${wrong.map(([g, w]) => `${g} (want ${w})`).join("; ")}`);
    const bare = ["screens/office/exchange/sections/DailyFloatSheet.tsx", "screens/office/exchange/sections/HistoryModal.tsx"]
      .filter((f) => /\.toFixed\(2\)/.test(fs.readFileSync(path.join(SRC, f), "utf8")));
    expect(bare.length === 0, `amounts without separators in: ${bare.join(", ")}`);
  });

  await proof("DP6", "M27: text on the dark screens is at least 4.5:1", async (expect) => {
    const { colors } = app("theme");
    const bgs = [colors.background, colors.surface, colors.surfaceAlt];
    const muted = Math.min(...bgs.map((b) => contrast(colors.textMuted, b)));
    expect(muted >= 4.5, `textMuted is ${muted.toFixed(1)}:1`);
    const low = [];
    for (const f of walk(path.join(SRC, "screens"))) {
      fs.readFileSync(f, "utf8").split("\n").forEach((l, i) => {
        if (/\$\{|style="|<td|<div|<span|PDF/.test(l)) return;          // HTML for printing (white page)
        for (const m of l.matchAll(/(?<![A-Za-z])(?:color|valueColor)\s*[:=]\s*\{?\s*['"](#[0-9A-Fa-f]{6})['"]/g)) {
          const r = Math.min(...bgs.map((b) => contrast(m[1], b)));
          if (r < 4.5) low.push(`${path.relative(SRC, f)}:${i + 1} ${m[1]} ${r.toFixed(1)}:1`);
        }
      });
    }
    expect(low.length === 0, `low contrast: ${low.slice(0, 8).join("; ")}${low.length > 8 ? ` (+${low.length - 8})` : ""}`);
  });
});
