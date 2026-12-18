// Web: speed (audit of 16 Dec 2026, group 2; owner, 18 Dec: "Go"). The screens ask the server for
// what they show instead of downloading everything and filtering it. Every test fails on the
// screens before (16bb9c1).
//   node speed-web.test.js <web>
const { suite, app, mountHook, tick, proof, server } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const query = (url) => new URLSearchParams(String(url).split("?")[1] || "");
const settle = async (m, n = 8) => { for (let i = 0; i < n; i++) { await tick(10); m.render(); } };
const pad = (n) => String(n).padStart(2, "0");
const now = new Date();
const today = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
const monthStart = today.slice(0, 8) + "01";

suite(async () => {
  await proof("SPW1", "The till page asks the server for this month's lines (it downloaded the till's whole history)", async (expect) => {
    server.reply((url) => {
      const u = bare(url);
      if (u.endsWith("/api/cash")) return [{ id: "k1", currency: 0, balance: 0, isActive: true }];
      if (u.includes("/api/cash/statement/")) return { transactions: [], openingBalance: 0, closingBalance: 0 };
      return undefined;
    });
    const { useCashAtHandData } = app("components/office/cash/hooks/useCashAtHandData");
    const m = mountHook(useCashAtHandData);
    expect(m.api.dateFilter === "month", `the page opens on "${m.api.dateFilter}" (want this month)`);
    await m.api.fetchTransactions();
    const asked = server.requests.find((r) => r.url.includes("/api/cash/statement/"));
    const q = query(asked && asked.url);
    expect(!!asked && q.get("startDate") === monthStart && q.get("endDate") === today && q.get("take") === "1000", `asked: ${asked && asked.url}`);
  });

  await proof("SPW2", "Reports ask the server for the picked dates, 500 a page (it pulled every transaction 200 at a time and filtered here)", async (expect) => {
    server.reply((url) => (bare(url).endsWith("/api/report/transactions") ? { items: [], totalCount: 0, page: 1, pageSize: 500 } : undefined));
    const { useReportsState } = app("components/office/reports/hooks/useReportsState");
    const m = mountHook(useReportsState);
    await m.api.fetchTransactions();
    const asked = server.requests.filter((r) => bare(r.url).endsWith("/api/report/transactions"));
    const q = query(asked[0] && asked[0].url);
    expect(asked.length === 1, `${asked.length} requests for one empty day`);
    expect(q.get("startDate") === today && q.get("endDate") === today && q.get("pageSize") === "500", `asked: ${asked[0] && asked[0].url}`);

    // Exchanges too: only the picked dates.
    server.clear();
    await m.api.fetchExchangeSummary();
    const ex = server.requests.find((r) => bare(r.url).endsWith("/api/exchange/transactions"));
    const eq = query(ex && ex.url);
    expect(!!ex && eq.get("from") === today && eq.get("to") === today, `exchanges asked: ${ex && ex.url}`);
  });

  await proof("SPW3", "The posting form loads the first 50 clients, and asks the server when a name is typed (it loaded every client)", async (expect) => {
    server.reply((url) => {
      const u = bare(url);
      if (u.endsWith("/api/client")) {
        const s = query(url).get("search");
        return s ? { items: [{ id: "c9", fullName: "Joseph Okello", code: "CL-9", isActive: true }], totalCount: 1, page: 1, pageSize: 50 }
                 : { items: [{ id: "c1", fullName: "Amina Wanjiru", code: "CL-1", isActive: true }], totalCount: 900, page: 1, pageSize: 50 };
      }
      return undefined;
    });
    const { useTransactionForm } = app("components/office/transaction-form/useTransactionForm");
    const m = mountHook(useTransactionForm, { onClose: () => {}, onSuccess: () => {} });
    await settle(m, 10);
    const first = server.requests.filter((r) => bare(r.url).endsWith("/api/client"));
    expect(first.length === 1 && query(first[0].url).get("pageSize") === "50", `opening the form asked: ${first.map((r) => r.url).join(" | ")}`);

    m.api.setPrimarySearchTerm("Okello"); m.render();
    await tick(400); await settle(m, 4);
    const searched = server.requests.find((r) => bare(r.url).endsWith("/api/client") && query(r.url).get("search") === "Okello");
    expect(!!searched, "typing a name never asked the server");
    expect((m.api.clients || []).some((c) => c.id === "c9") && (m.api.clients || []).some((c) => c.id === "c1"),
      `the match joins the clients known: ${(m.api.clients || []).map((c) => c.id).join(",")}`);
  });
});
