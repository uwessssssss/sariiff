// Web: no dead screen parts (audit L16, owner 22 Dec 2026 "Go").
// 45 UI components under components/ui were never imported by any page. Unused parts get out of date,
// and the next person copies an old one. Fails on the app before (48149bd).
//   node unused-web.test.js <web>
const fs = require("fs");
const path = require("path");
const { suite, proof, SRC } = require("./kit");

function walk(dir, out = []) {
  if (!fs.existsSync(dir)) return out;
  for (const f of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, f.name);
    if (f.isDirectory()) { if (f.name !== "node_modules") walk(p, out); }
    else if (/\.(ts|tsx)$/.test(f.name) && !/\.d\.ts$/.test(f.name)) out.push(p);
  }
  return out;
}

function resolve(from, spec) {
  let base;
  if (spec.startsWith("@/")) base = path.join(SRC, spec.slice(2));
  else if (spec.startsWith(".")) base = path.resolve(path.dirname(from), spec);
  else return null;
  for (const c of [base + ".tsx", base + ".ts", path.join(base, "index.tsx"), path.join(base, "index.ts"), base]) {
    if (fs.existsSync(c) && fs.statSync(c).isFile()) return c;
  }
  return null;
}

suite(async () => {
  await proof("UW1", "Every file under components/ is reached from a page (app/ or middleware)", async (expect) => {
    const files = ["app", "components", "lib", "hooks", "contexts", "providers"].flatMap((d) => walk(path.join(SRC, d)));
    const mw = ["middleware.ts"].map((f) => path.join(SRC, f)).filter((f) => fs.existsSync(f));
    const imp = /(?:import|export)[^'"]*?from\s*['"]([^'"]+)['"]|import\(\s*['"]([^'"]+)['"]\s*\)/g;
    const graph = new Map();
    for (const f of [...files, ...mw]) {
      const src = fs.readFileSync(f, "utf8");
      graph.set(f, [...src.matchAll(imp)].map((m) => resolve(f, m[1] || m[2])).filter(Boolean));
    }
    const seen = new Set();
    const stack = [...graph.keys()].filter((f) => f.startsWith(path.join(SRC, "app") + path.sep) || mw.includes(f));
    while (stack.length) for (const d of graph.get(stack.pop()) || []) if (!seen.has(d)) { seen.add(d); stack.push(d); }
    const dead = files.filter((f) => f.startsWith(path.join(SRC, "components") + path.sep) && !seen.has(f)).map((f) => path.relative(SRC, f));
    expect(dead.length === 0, `${dead.length} unused: ${dead.slice(0, 8).join(", ")}${dead.length > 8 ? " …" : ""}`);
  });
});
