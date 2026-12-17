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
});
