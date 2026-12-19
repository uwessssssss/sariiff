// Web: super admin security screen (audit L18, owner 19 Dec 2026: "yes" to the security group).
// Removing an approved IP used to happen on one click. Every test fails on the screens before (b98964f).
//   node security-web.test.js <web>
const { suite, app, mountHook, tick, proof, server, withBrowser } = require("./kit");

const bare = (url) => String(url).split("?")[0];
const noop = () => {};
const asyncNoop = async () => {};

function hook() {
  try { return app("components/super-admin/hooks/useSuperAdminDashboardExport").useSuperAdminDashboardExport; } catch { return null; }
}

function prev(fetched) {
  return {
    userName: "Sarif Admin", onLogout: noop, initialTab: "security", activeTab: "security",
    closeModal: noop, openModal: noop, dashboard: null, formData: {}, mobileMenuOpen: false,
    fetchAnalytics: asyncNoop, fetchAuditLogs: asyncNoop, fetchCompanies: asyncNoop, fetchDashboard: asyncNoop,
    fetchFinancial: asyncNoop, fetchSystemHealth: asyncNoop, fetchSystemLogs: asyncNoop,
    fetchSecurity: async () => { fetched.push(1); },
    setActiveTab: noop, setIsSubmitting: noop, setLoading: noop, setMobileMenuOpen: noop, setSidebarOpen: noop,
  };
}

suite(async () => {
  await proof("SEC1", "Removing an approved IP asks first, names the IP, and No removes nothing", async (expect) => { await withBrowser(async () => {
    const useIt = hook();
    expect(!!useIt, "no super admin dashboard hook");
    if (!useIt) return;
    const asked = [];
    global.window.confirm = (q) => { asked.push(String(q)); return false; };
    global.window.innerWidth = 1440;
    server.reply((url, body, method) => (method === "DELETE" ? true : undefined));
    const fetched = [];
    const h = mountHook(useIt, prev(fetched));
    await tick(20);
    server.clear();
    await h.api.handleRemoveWhitelist("ip-1", "196.201.214.1");
    await tick(20);
    expect(asked.length === 1, `asked ${asked.length} time(s)`);
    expect(asked.length === 1 && /196\.201\.214\.1/.test(asked[0]), `the question doesn't name the IP: ${asked[0]}`);
    const deletes = server.requests.filter((r) => r.method === "DELETE");
    expect(deletes.length === 0, "it removed the IP without a yes");
  }); });

  await proof("SEC2", "Yes removes that IP once and reloads the list", async (expect) => { await withBrowser(async () => {
    const useIt = hook();
    expect(!!useIt, "no super admin dashboard hook");
    if (!useIt) return;
    const asked = [];
    global.window.confirm = (q) => { asked.push(String(q)); return true; };
    global.window.innerWidth = 1440;
    server.reply((url, body, method) => (method === "DELETE" ? true : undefined));
    const fetched = [];
    const h = mountHook(useIt, prev(fetched));
    await tick(20);
    server.clear();
    await h.api.handleRemoveWhitelist("ip-1", "196.201.214.1");
    await tick(20);
    const deletes = server.requests.filter((r) => r.method === "DELETE");
    expect(asked.length === 1, `asked ${asked.length} time(s)`);
    expect(deletes.length === 1 && bare(deletes[0].url).endsWith("/admin/security/ip-whitelist/ip-1"), `deletes: ${deletes.map((r) => r.url).join(" | ")}`);
    expect(fetched.length >= 1, "the list was not reloaded");
  }); });
});
