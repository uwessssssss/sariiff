// Phone: speed (audit of 16 Dec 2026, group 2). Account statements ask for a period instead of
// the whole history. Fails on the app before (16bb9c1).
//   TZ=Africa/Nairobi node speed-phone.test.js <sariff-mobile/src> <web>
const { suite, app, proof, server, signedIn } = require("./phone-kit");

suite(async () => {
  signedIn();

  await proof("SPP1", "Phone: till, bank and wallet statements ask the server for a period and its newest lines (the whole history came every time)", async (expect) => {
    const api = app("services/api/accounts");
    await api.getCashStatement(0, "2026-12-01", "2026-12-18", 300);
    await api.getBankStatement("b1", "2026-12-01", "2026-12-18", 300);
    await api.getMpesaStatement("m1", "2026-12-01", "2026-12-18", 300);
    const want = "?startDate=2026-12-01&endDate=2026-12-18&take=300";
    const urls = server.requests.map((r) => r.url);
    for (const path of ["/api/cash/statement/0", "/api/bank/b1/statement", "/api/mpesa/m1/statement"])
      expect(urls.some((u) => u.endsWith(path + want)), `${path}: asked ${urls.filter((u) => u.includes(path)).join(" | ") || "nothing"}`);
  });
});
