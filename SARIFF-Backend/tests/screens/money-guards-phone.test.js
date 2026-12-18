// Phone: money guards (audit of 16 Dec 2026; owner's decisions of 17 Dec). Every test fails on the
// app before (0915d3d).
//   TZ=Africa/Nairobi node money-guards-phone.test.js <sariff-mobile/src> <web>
const { suite, app, proof, server, signedIn } = require("./phone-kit");

suite(async () => {
  signedIn();

  await proof("MGP1", "Phone: deleting an expense sends the reason (the server refuses one without)", async (expect) => {
    const { deleteExpense } = app("services/api/expenses");
    await deleteExpense("e1", "paid twice");
    const sent = server.requests.find((r) => r.method === "DELETE");
    expect(sent && /\/api\/expense\/e1\?reason=paid%20twice$/.test(sent.url), `sent: ${sent && sent.url}`);
  });

  await proof("MGP2", "Phone: credit limits follow the bureau's currency, and the server's over-limit refusal is recognised", async (expect) => {
    let c;
    try { c = app("utils/credit"); } catch { /* not there before 18 Dec */ }
    expect(!!c, "the phone has no credit limits: a client is either allowed credit or not");
    if (!c) return;
    expect(c.creditDefault(0) === 100000 && c.creditMax(0) === 1000000, "KES default 100,000, most 1,000,000");
    expect(c.creditDefault(2) === 2800000 && c.creditMax(2) === 28000000, "UGX default 2,800,000, most 28,000,000");
    expect(JSON.stringify(c.creditPresets(0)) === "[100000,250000,500000,1000000]", `presets ${JSON.stringify(c.creditPresets(0))}`);
    expect(c.creditUse(85000, 100000).tone === "near" && c.creditUse(120000, 100000).tone === "over" && c.creditUse(10000, 100000).tone === "ok", "meter tones");
    expect(c.isCreditLimitRefusal({ code: "CREDIT_LIMIT" }) && !c.isCreditLimitRefusal({ code: "X" }) && !c.isCreditLimitRefusal(null), "refusal check");
    expect(c.shortAmount(2800000) === "2.8M" && c.shortAmount(250000) === "250k", "short labels");
  });
});
