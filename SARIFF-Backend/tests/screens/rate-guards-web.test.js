// Web: rate guards (19 Dec 2026, stress test S1 and fix list M9). Fails on the screens before (bf12e0b).
//   node rate-guards-web.test.js <web>
const { suite, app, mountHook, tick, proof, server, toasts, withBrowser } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const refuse = (message, data) => ({ __status: 400, __text: JSON.stringify({ success: false, message, data }) });

suite(async () => {
  await proof("RGW1", "S1: a big rate move asks the manager to confirm, and pressing Set again confirms it", async (expect) => { await withBrowser(async () => {
    const sent = [];
    server.reply((url, body, method) => {
      if (method === "POST" && bare(url).endsWith("/api/exchange/rate")) {
        const b = typeof body === "string" ? JSON.parse(body) : body || {}; sent.push(b);
        return b.confirmLargeMove ? { id: "r1", buyRate: b.buyRate, sellRate: b.sellRate, foreignCurrency: 1 }
          : refuse("USD 4500/4560 is 23.2% away from the current 3650/3700. Check for a typo, then confirm the new rate if it is right.", { confirmRequired: true, movePercent: 23.2 });
      }
      return undefined;
    });
    const h = mountHook(app("components/office/exchange/hooks/useExchangeSectionState").useExchangeSectionState);
    await tick(20); h.render();
    toasts.length = 0;
    await h.api.handleSetRate(4500, 4560, 1); await tick(10); h.render();
    expect(sent.length === 1 && !sent[0].confirmLargeMove, `first send: ${JSON.stringify(sent)}`);
    expect(toasts.some(([k, m]) => k === "warning" && /Press Set again to confirm/.test(m)), `no confirm prompt: ${JSON.stringify(toasts)}`);
    await h.api.handleSetRate(4500, 4560, 1); await tick(10);
    expect(sent.length === 2 && sent[1].confirmLargeMove === true, `second send: ${JSON.stringify(sent)}`);
    expect(toasts.some(([k]) => k === "success"), "not set after confirming");
  }); });

  await proof("RGW2", "M9: recording an expense asks for the PIN first when the bureau has one", async (expect) => { await withBrowser(async () => {
    const posts = [];
    server.reply((url, body, method) => {
      if (bare(url).endsWith("/api/transaction-pin/status")) return { isEnabled: true, hasPin: true };
      if (method === "POST" && bare(url).endsWith("/api/expense")) { posts.push(body); return { id: "e1" }; }
      return undefined;
    });
    const h = mountHook(app("components/office/expenses/hooks/useExpensesAccountState").useExpensesAccountState);
    await tick(20); h.render();
    h.api.setFormData({ ...h.api.formData, categoryId: "c1", description: "Rent", amount: 5000, paymentAccountId: "till-1" });
    await tick(5); h.render();
    await h.api.handleCreateExpense({ preventDefault() {} }); await tick(20); h.render();
    expect(posts.length === 0, "the expense was sent without the PIN");
    expect(h.api.pinModal?.props?.isOpen === true, "no PIN pop-up");
  }); });
});
