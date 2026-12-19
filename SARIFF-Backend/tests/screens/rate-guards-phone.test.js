// Phone: rate guards (19 Dec 2026, stress test S1). Fails on the app before (bf12e0b).
//   TZ=Africa/Nairobi node rate-guards-phone.test.js <sariff-mobile/src> <web>
const { suite, app, proof, server, signedIn } = require("./phone-kit");

suite(async () => {
  signedIn();
  await proof("RGP1", "S1: the phone can send the manager's confirmation of a big rate move", async (expect) => {
    server.reply(() => ({ id: "r1" }));
    server.requests.length = 0;
    await app("services/api").setExchangeRate(4500, 4560, 1, true);
    const raw = server.requests.find((r) => /\/api\/exchange\/rate$/.test(r.url))?.body;
    const body = typeof raw === "string" ? JSON.parse(raw) : raw || {};
    expect(body.confirmLargeMove === true && body.buyRate === 4500, `sent: ${JSON.stringify(body)}`);
  });
});
