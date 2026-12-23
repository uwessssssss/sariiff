using Microsoft.Extensions.Logging;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// The trial balance (owner, 18 Dec 2026: "In and out must be equal when everything is posted
/// correctly. The difference must be zero."). Rebuilt 19 Dec 2026 from the fix list (TB1–TB7):
/// the first version could say Balanced over a wrong float, a funding with one side, or an
/// exchange with one leg. Those landed in its "opening balances" and "currency conversion" lines,
/// which absorbed them.
///
/// 1. Per currency, at the end of the as-of day: each account's closing balance in one column.
///    The accounts are tills, banks, mobile money, the float, clients in credit and clients
///    overdrawn (two lines), income, expenses, opening balances, and currency conversion (the
///    other side of each currency in a conversion). Debits must equal credits. They don't when a
///    posting names one account on both sides with nothing else, or when its two sides in one
///    currency disagree.
/// 2. In the home currency, at the valuation rate: net assets against opening balances, exchange
///    profit, spread, other income, expenses and revaluation, from the P&amp;L for the books' whole
///    life. What's left is "not explained", e.g. a posting at a wrong rate or a cost taken out wrong.
/// 3. Checks on today's books, each able to fail on its own:
///    - every till, bank, mobile money and client account holds its opening plus its postings;
///    - the float holds what its movements add up to, starting from 0 (TB1: its opening used to be
///      worked out from today's balance, so a wrong float always fitted);
///    - every funding, withdrawal and settlement has its bank or till side for the same amount
///      (TB2), matched by id from 19 Dec, by account and time before;
///    - every exchange that moved the float has both legs, for its own amounts (TB5).
/// All of it is read in one snapshot (TB7), and summed by the database where it can be.
/// </summary>
public class TrialBalanceService
{
    private const decimal Tolerance = 0.01m;
    private const int ListAtMost = 10;
    private static readonly string[] GroupOrder =
        { "Tills", "Banks", "Mobile money", "Exchange float", "Client accounts", "Income", "Expenses", "Opening balances", "Currency conversion", "Unknown accounts" };

    private readonly AppDbContext _db;
    private readonly ProfitLossService _pl;
    private readonly Microsoft.Extensions.Logging.ILogger? _log;
    public TrialBalanceService(AppDbContext db, ProfitLossService pl, Microsoft.Extensions.Logging.ILogger<TrialBalanceService>? log = null)
    { _db = db; _pl = pl; _log = log; }

    // Where the time goes, in the API log (stress test F8: 1.8 s at four years of data).
    private readonly System.Diagnostics.Stopwatch _sw = new();
    private readonly List<string> _marks = new();
    private void Mark(string part) { _marks.Add($"{part} {_sw.ElapsedMilliseconds} ms"); _sw.Restart(); }

    private sealed class Line
    {
        public required string Group { get; init; }
        public required string Name { get; init; }
        /// <summary>True for tills, banks, wallets and the float: a debit adds. False for clients.
        /// Null where no balance is kept (income, expenses, openings, conversion).</summary>
        public bool? AssetSense { get; init; }
        public decimal Debit;
        public decimal Credit;
        public decimal? Held;
        public int? Count;
    }

    public async Task<ApiResponse<TrialBalanceDto>> GetAsync(Guid companyId, DateTime? asOfLocal = null)
    {
        var today = BureauClock.TodayLocal;
        var asOf = (asOfLocal ?? today).Date;
        if (asOf > today)
            return new ApiResponse<TrialBalanceDto>(false, "Pick today or an earlier day: there are no balances for a day still to come.", null);

        // One snapshot (TB7): read in separate statements, a busy bureau's postings landed between
        // them, and 125 of 138 reads said Not balanced. Repeatable read sees one moment throughout.
        var own = _db.Database.IsRelational() && _db.Database.CurrentTransaction == null;
        var tx = own ? await _db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead) : null;
        try { return await BuildAsync(companyId, asOf, today); }
        finally { if (tx != null) { await tx.RollbackAsync(); await tx.DisposeAsync(); } }
    }

    private async Task<ApiResponse<TrialBalanceDto>> BuildAsync(Guid companyId, DateTime asOf, DateTime today)
    {
        _sw.Restart(); _marks.Clear();
        var home = await _db.BaseCurrencyAsync(companyId);
        var isToday = asOf >= today;
        // The end of the as-of day in UTC. For today nothing is cut: a posting dated later today
        // (or tomorrow, which postings allow) is in what the accounts hold now.
        DateTime? cutoff = isToday ? null : BureauClock.DayStartUtc(asOf.AddDays(1));
        var lines = new Dictionary<(string Key, Currency Cur), Line>();
        var problems = new List<string>();
        var checks = new List<TrialBalanceCheckDto>();

        Line Get(string key, Currency cur, string group, string name, bool? asset)
        {
            if (!lines.TryGetValue((key, cur), out var l))
                lines[(key, cur)] = l = new Line { Group = group, Name = name, AssetSense = asset };
            return l;
        }
        static void Post(Line l, TransactionType side, decimal amount)
        {
            if (side == TransactionType.Debit) l.Debit += amount; else l.Credit += amount;
        }
        static TransactionType Other(TransactionType side) => side == TransactionType.Debit ? TransactionType.Credit : TransactionType.Debit;
        Line Float(Currency c) => Get("float", c, "Exchange float", "Exchange float", true);
        Line Conversion(Currency c) => Get("conversion", c, "Currency conversion", "Currency conversion", null);
        Line Openings(Currency c) => Get("opening", c, "Opening balances", "Opening balances", null);
        void Opening(Line l, Currency cur, decimal opening)
        {
            if (opening == 0 || l.AssetSense is not { } asset) return;
            // An asset opens with a debit, what the bureau owes with a credit; the other side is equity.
            var side = (asset ? opening > 0 : opening < 0) ? TransactionType.Debit : TransactionType.Credit;
            Post(l, side, Math.Abs(opening));
            Post(Openings(cur), Other(side), Math.Abs(opening));
        }
        bool OpenBy(DateTime created) => cutoff is not { } c || created < c;

        // ---------------- the accounts, what they held at the start and hold now ----------------
        var known = new Dictionary<(AccountType, Guid), (string Group, string Name, bool? Asset)>();
        var tills = await _db.CashAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync();
        foreach (var a in tills)
        {
            // Two tills of one currency would both read "Cash KES" (L23): the till's code tells them apart.
            var name = $"Cash {CurrencyInfo.Code(a.Currency)}";
            if (tills.Count(x => x.Currency == a.Currency) > 1 && !string.IsNullOrWhiteSpace(a.Code)) name += $" ({a.Code})";
            known[(AccountType.Cash, a.Id)] = ("Tills", name, true);
            if (!OpenBy(a.CreatedAt)) continue;
            var l = Get($"{AccountType.Cash}:{a.Id}", a.Currency, "Tills", name, true);
            l.Held = a.Balance; Opening(l, a.Currency, a.OpeningBalance);
        }
        foreach (var a in await _db.BankAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
        {
            var name = $"{a.BankName} {a.AccountNumber}".Trim();
            known[(AccountType.Bank, a.Id)] = ("Banks", name, true);
            if (!OpenBy(a.CreatedAt)) continue;
            var l = Get($"{AccountType.Bank}:{a.Id}", a.Currency, "Banks", name, true);
            l.Held = a.Balance; Opening(l, a.Currency, a.OpeningBalance);
        }
        foreach (var a in await _db.MpesaAgents.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
        {
            var name = string.IsNullOrWhiteSpace(a.AgentName) ? MobileMoney.Name(a.Provider) : a.AgentName;
            var cur = MobileMoney.CurrencyOf(a, home);
            known[(AccountType.Mpesa, a.Id)] = ("Mobile money", name, true);
            if (!OpenBy(a.CreatedAt)) continue;
            var l = Get($"{AccountType.Mpesa}:{a.Id}", cur, "Mobile money", name, true);
            l.Held = a.Balance; Opening(l, cur, a.OpeningBalance);
        }
        foreach (var c in await _db.ExpenseCategories.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.Id, x.Name }).ToListAsync())
            known[(AccountType.Expense, c.Id)] = ("Expenses", c.Name, null);
        foreach (var c in await _db.IncomeAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.Id, x.Name }).ToListAsync())
            known[(AccountType.Income, c.Id)] = ("Income", c.Name, null);

        // Clients: two lines per currency (in credit, overdrawn: TB6); each client checked on its own.
        var clientNames = new Dictionary<Guid, string>();
        var clientHeld = new Dictionary<(Guid, Currency), (decimal Opening, decimal Held)>();
        foreach (var c in await _db.Users.IgnoreQueryFilters().AsNoTracking()
                     .Where(u => u.CompanyId == companyId && u.Role == UserRole.Client)
                     .Select(u => new { u.Id, u.FullName, u.CreatedAt, u.BalanceKES, u.BalanceUSD, u.OpeningBalanceKES, u.OpeningBalanceUSD }).ToListAsync())
        {
            clientNames[c.Id] = c.FullName;
            if (!OpenBy(c.CreatedAt)) continue;
            clientHeld[(c.Id, Currency.KES)] = (c.OpeningBalanceKES, c.BalanceKES);   // storage slots, not the base
            clientHeld[(c.Id, Currency.USD)] = (c.OpeningBalanceUSD, c.BalanceUSD);
        }
        foreach (var r in await _db.ClientCurrencyBalances.IgnoreQueryFilters().AsNoTracking()
                     .Where(x => x.CompanyId == companyId && !x.IsDeleted).ToListAsync())
            if (clientNames.ContainsKey(r.ClientId) && OpenBy(r.CreatedAt))
                clientHeld[(r.ClientId, r.Currency)] = (r.OpeningBalance, r.Balance);
        var clientFlows = new Dictionary<(Guid, Currency), (decimal Debit, decimal Credit)>();
        void ClientLeg(Guid id, Currency cur, TransactionType side, decimal amount)
        {
            var f = clientFlows.TryGetValue((id, cur), out var had) ? had : (0m, 0m);
            clientFlows[(id, cur)] = side == TransactionType.Debit ? (f.Item1 + amount, f.Item2) : (f.Item1, f.Item2 + amount);
        }

        // ---------------- the postings, summed by the database ----------------
        var live = _db.Transactions.AsNoTracking().Where(t => t.CompanyId == companyId && !t.IsDeleted);
        var upTo = cutoff is { } cut ? live.Where(t => t.TransactionDate < cut) : live;
        var sources = await upTo
            .GroupBy(t => new { t.SourceAccountType, t.SourceAccountId, t.Currency, t.TransactionType })
            .Select(g => new { Type = g.Key.SourceAccountType, Id = g.Key.SourceAccountId, Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount) })
            .ToListAsync();
        var dests = await upTo
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId))
            .GroupBy(t => new { t.DestAccountType, t.DestAccountId, Cur = t.CounterCurrency ?? t.Currency, t.TransactionType })
            .Select(g => new { Type = g.Key.DestAccountType, Id = g.Key.DestAccountId, g.Key.Cur, Side = g.Key.TransactionType, Amount = g.Sum(t => t.CounterAmount ?? t.Amount) })
            .ToListAsync();
        // One-sided postings (an account to itself): the bank or till side of a float funding, or a
        // conversion inside a client account. Their other side is checked below.
        var singles = await upTo
            .Where(t => t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
            .GroupBy(t => new
            {
                Kind = (t.Reference ?? "").EndsWith("FLOAT-TXN") ? 0 : (t.Reference ?? "").Contains("EXC-") ? 1 : 2,
                t.Currency, t.TransactionType
            })
            .Select(g => new { g.Key.Kind, Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount), Count = g.Count() })
            .ToListAsync();
        var crossFrom = await upTo
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
                        && t.CounterCurrency != null && t.CounterCurrency != t.Currency)
            .GroupBy(t => new { t.Currency, t.TransactionType })
            .Select(g => new { Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount) })
            .ToListAsync();
        var crossTo = await upTo
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
                        && t.CounterCurrency != null && t.CounterCurrency != t.Currency)
            .GroupBy(t => new { Cur = t.CounterCurrency!.Value, t.TransactionType })
            .Select(g => new { g.Key.Cur, Side = g.Key.TransactionType, Amount = g.Sum(t => t.CounterAmount ?? t.Amount) })
            .ToListAsync();

        void Unknown(AccountType type, Guid id, Currency cur, TransactionType side, decimal amount) =>
            Post(Get($"{type}:{id}", cur, "Unknown accounts", $"{type} account not on the books ({id.ToString()[..8]})", null), side, amount);
        void AccountLeg(AccountType type, Guid id, Currency cur, TransactionType side, decimal amount)
        {
            if (type == AccountType.Client)
            {
                // A client id that isn't this bureau's client (L24) is named, not folded into clients.
                if (clientNames.ContainsKey(id)) ClientLeg(id, cur, side, amount); else Unknown(type, id, cur, side, amount);
                return;
            }
            if (known.TryGetValue((type, id), out var k))
                Post(Get($"{type}:{id}", cur, k.Group, k.Name, k.Asset), side, amount);
            else
                Unknown(type, id, cur, side, amount);
        }
        foreach (var r in sources) AccountLeg(r.Type, r.Id, r.Cur, r.Side, r.Amount);
        foreach (var r in dests) AccountLeg(r.Type, r.Id, r.Cur, Other(r.Side), r.Amount);
        foreach (var r in singles)
        {
            if (r.Kind is 0 or 1) Post(Conversion(r.Cur), Other(r.Side), r.Amount);
            else problems.Add($"{r.Count} posting{(r.Count == 1 ? "" : "s")} in {CurrencyInfo.Code(r.Cur)} name{(r.Count == 1 ? "s" : "")} one account on both sides ({r.Side.ToString().ToLowerInvariant()} {r.Amount:N2}) with no other side recorded.");
        }
        // A conversion: each currency balances through currency conversion.
        foreach (var r in crossFrom) Post(Conversion(r.Cur), Other(r.Side), r.Amount);
        foreach (var r in crossTo) Post(Conversion(r.Cur), r.Side, r.Amount);

        // ---------------- the float, from its movements, starting at 0 (TB1) ----------------
        var allMoves = _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId);
        var movesUpTo = cutoff is { } mc ? allMoves.Where(m => m.MovementDate < mc) : allMoves;
        var moves = await movesUpTo
            .GroupBy(m => m.Currency)
            .Select(g => new
            {
                Cur = g.Key,
                In = g.Sum(m => m.BalanceAfter > m.BalanceBefore ? m.BalanceAfter - m.BalanceBefore : 0m),
                Out = g.Sum(m => m.BalanceAfter < m.BalanceBefore ? m.BalanceBefore - m.BalanceAfter : 0m)
            })
            .ToListAsync();
        // Every movement's other side is currency conversion: a trade's other currency, or a
        // funding's bank or till side (whose own posting meets conversion above).
        foreach (var r in moves)
        {
            var fl = Float(r.Cur);
            fl.Debit += r.In; Conversion(r.Cur).Credit += r.In;
            fl.Credit += r.Out; Conversion(r.Cur).Debit += r.Out;
        }
        var floatHeld = new Dictionary<Currency, decimal>();
        if (isToday)
        {
            var fx = await _db.ExchangeFloats.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId);
            if (fx != null)
            {
                floatHeld[home] = fx.KesBalance;   // the float's home money, whatever the home currency
                if (home != Currency.USD) floatHeld[Currency.USD] = fx.UsdBalance;
                foreach (var b in await _db.ExchangeFloatBalances.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
                    if (b.Currency != home) floatHeld[b.Currency] = b.Balance;
            }
            foreach (var (cur, held) in floatHeld)
                if (held != 0 || moves.Any(m => m.Cur == cur)) Float(cur).Held = held;
        }

        // ---------------- clients: in credit and overdrawn, per currency ----------------
        var clientMismatch = new List<string>();
        foreach (var key in clientHeld.Keys.Union(clientFlows.Keys).ToList())
        {
            var (id, cur) = key;
            var (opening, held) = clientHeld.TryGetValue(key, out var h) ? h : (0m, 0m);
            var (debit, credit) = clientFlows.TryGetValue(key, out var f) ? f : (0m, 0m);
            var closing = opening + credit - debit;   // what the bureau owes the client
            if (closing != 0)
            {
                var owed = closing > 0;
                var l = Get(owed ? "clients-owed" : "clients-over", cur, "Client accounts",
                    owed ? "Clients in credit (the bureau owes them)" : "Clients overdrawn (they owe the bureau)", false);
                if (owed) l.Credit += closing; else l.Debit += -closing;
                l.Count = (l.Count ?? 0) + 1;
            }
            // The other side of each opening figure.
            if (opening != 0) Post(Openings(cur), opening > 0 ? TransactionType.Debit : TransactionType.Credit, Math.Abs(opening));
            if (isToday && Math.Abs(held - closing) >= Tolerance)
                clientMismatch.Add($"{clientNames[id]} holds {CurrencyInfo.Code(cur)} {held:N2}, but the opening and postings make {closing:N2}.");
        }

        // ---------------- per currency: closing balances in one column (TB6) ----------------
        var currencies = new List<TrialBalanceCurrencyDto>();
        var accountMismatches = new List<string>();
        var floatGaps = new List<string>();
        foreach (var cur in lines.Keys.Select(k => k.Cur).Distinct().OrderBy(c => c == home ? 0 : 1).ThenBy(c => c.ToString()))
        {
            var rows = new List<TrialBalanceLineDto>();
            foreach (var l in lines.Where(kv => kv.Key.Cur == cur).Select(kv => kv.Value)
                         .OrderBy(l => Array.IndexOf(GroupOrder, l.Group)).ThenBy(l => l.Name))
            {
                var net = l.Debit - l.Credit;
                if (net == 0 && (l.Held ?? 0) == 0) continue;
                decimal? by = null, mismatch = null;
                if (isToday && l.AssetSense == true && l.Held is { } held)
                {
                    by = net;
                    mismatch = held - net;
                    if (Math.Abs(mismatch.Value) >= Tolerance)
                    {
                        if (l.Group == "Exchange float")
                            floatGaps.Add($"The float holds {CurrencyInfo.Code(cur)} {held:N2}, but its movements from 0 make {net:N2}: {mismatch.Value:N2} is not explained by any trade, funding or withdrawal.");
                        else
                            accountMismatches.Add($"{l.Name} holds {CurrencyInfo.Code(cur)} {held:N2}, but its opening and postings make {net:N2}: it was changed without a posting.");
                    }
                }
                rows.Add(new TrialBalanceLineDto(l.Group, l.Name,
                    net > 0 ? Math.Round(net, 2) : 0m, net < 0 ? Math.Round(-net, 2) : 0m,
                    by is { } bb ? Math.Round(bb, 2) : null, isToday && l.Held is { } hh ? Math.Round(hh, 2) : null,
                    mismatch is { } mm ? Math.Round(mm, 2) : null, l.Count));
                if (l.Group == "Unknown accounts")
                    problems.Add($"{l.Name}: postings in {CurrencyInfo.Code(cur)} to an account the bureau doesn't have.");
            }
            var debit = rows.Sum(r => r.Debit);
            var credit = rows.Sum(r => r.Credit);
            var diff = Math.Round(debit - credit, 2);
            var ok = Math.Abs(diff) < Tolerance && rows.All(r => r.Mismatch is null || Math.Abs(r.Mismatch.Value) < Tolerance);
            if (Math.Abs(diff) >= Tolerance)
                problems.Insert(0, $"{CurrencyInfo.Code(cur)}: debits {debit:N2}, credits {credit:N2}. Difference {diff:N2}.");
            currencies.Add(new TrialBalanceCurrencyDto(cur, CurrencyInfo.Code(cur), rows, debit, credit, diff, ok));
        }
        var unbalanced = currencies.Where(c => Math.Abs(c.Difference) >= Tolerance).ToList();
        checks.Add(new("Debits equal credits in every currency", unbalanced.Count == 0,
            unbalanced.Count == 0 ? $"Difference 0 in {string.Join(", ", currencies.Select(c => c.Code))}."
                                  : string.Join(" ", unbalanced.Select(c => $"{c.Code} is {c.Difference:N2} out."))));

        if (isToday)
        {
            accountMismatches.AddRange(clientMismatch);
            checks.Add(new("Every account holds what its opening and postings make", accountMismatches.Count == 0,
                accountMismatches.Count == 0 ? "Tills, banks, mobile money and every client account agree with their postings."
                    : $"{accountMismatches.Count} account{(accountMismatches.Count == 1 ? "" : "s")} changed without a posting."));
            problems.AddRange(accountMismatches.Take(ListAtMost));
            if (accountMismatches.Count > ListAtMost) problems.Add($"…and {accountMismatches.Count - ListAtMost} more accounts like that.");

            checks.Add(new("The float holds what its movements make, from 0", floatGaps.Count == 0,
                floatGaps.Count > 0 ? string.Join(" ", floatGaps)
                : floatHeld.Count == 0 ? "No float yet." : "Every amount in the float came in or went out by a trade, a funding, a withdrawal or a settlement."));
            problems.AddRange(floatGaps);

            Mark("balances");
            var fundings = await FundingProblemsAsync(companyId);
            Mark("fundings");
            checks.Add(new("Every float funding, withdrawal and settlement is on both sides", fundings.Problems.Count == 0, fundings.Summary));
            problems.AddRange(fundings.Problems.Take(ListAtMost));
            if (fundings.Problems.Count > ListAtMost) problems.Add($"…and {fundings.Problems.Count - ListAtMost} more fundings like that.");

            var trades = await ExchangeLegProblemsAsync(companyId, home);
            Mark("exchange legs");
            checks.Add(new("Every exchange has both of its float legs", trades.Problems.Count == 0, trades.Summary));
            problems.AddRange(trades.Problems.Take(ListAtMost));
            if (trades.Problems.Count > ListAtMost) problems.Add($"…and {trades.Problems.Count - ListAtMost} more exchanges like that.");
        }
        else
        {
            const string pastDay = "Runs on today's trial balance: it compares what accounts hold now with their postings.";
            checks.Add(new("Every account holds what its opening and postings make", null, pastDay));
            checks.Add(new("The float holds what its movements make, from 0", null, pastDay));
            checks.Add(new("Every float funding, withdrawal and settlement is on both sides", null, pastDay));
            checks.Add(new("Every exchange has both of its float legs", null, pastDay));
        }

        // ---------------- in the home currency (TB4) ----------------
        if (!isToday) Mark("balances");
        var homeTb = await HomeAsync(companyId, home, asOf);
        Mark("home currency");
        _log?.LogInformation("Trial balance timing: {Parts}", string.Join(", ", _marks));
        checks.Add(new("In the home currency, every change in net worth is explained", homeTb.Available ? homeTb.Ok : null,
            !homeTb.Available ? homeTb.Reason ?? "Not available."
            : homeTb.Ok ? "Net assets at the valuation rate equal opening balances plus profit, spread, income, revaluation, less expenses."
            : $"{CurrencyInfo.Code(home)} {homeTb.NotExplained:N2} is not explained: a posting at a wrong rate, or a cost taken out wrong."));
        if (homeTb.Available && !homeTb.Ok)
            problems.Add($"In {CurrencyInfo.Code(home)} at the valuation rate, {homeTb.NotExplained:N2} of the bureau's net worth is not explained by its profit, expenses, revaluation or opening balances.");

        var allOk = problems.Count == 0 && currencies.All(c => c.Ok) && checks.All(c => c.Ok != false);
        return new ApiResponse<TrialBalanceDto>(true, allOk ? "Balanced" : "Not balanced",
            new TrialBalanceDto(DateTime.UtcNow, home, allOk, currencies, problems, asOf, isToday, checks, homeTb));
    }

    // ---------------- TB2: fundings, withdrawals and settlements against their bank or till side ----------------
    private async Task<(List<string> Problems, string Summary)> FundingProblemsAsync(Guid companyId)
    {
        var moves = await _db.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && (m.MovementType == FloatMovementType.Fund
                        || m.MovementType == FloatMovementType.Withdraw || m.MovementType == FloatMovementType.ProfitSettlement))
            .OrderBy(m => m.CreatedAt)
            .Select(m => new { m.Id, m.MovementType, m.Currency, Delta = m.BalanceAfter - m.BalanceBefore, m.RelatedAccountType, m.RelatedAccountId, m.TransactionId, m.Rate, m.CreatedAt })
            .ToListAsync();
        var posts = await _db.Transactions.AsNoTracking()
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.Reference != null && t.Reference.EndsWith("FLOAT-TXN"))
            .Select(t => new { t.Id, t.Code, t.TransactionType, t.Amount, t.Currency, t.SourceAccountType, t.SourceAccountId, t.CreatedAt })
            .ToListAsync();
        var byId = posts.ToDictionary(p => p.Id);
        var used = new HashSet<Guid>();
        var problems = new List<string>();
        var unchecked_ = 0;
        string What(FloatMovementType t) => t switch { FloatMovementType.Fund => "funding", FloatMovementType.Withdraw => "withdrawal", _ => "profit settlement" };

        foreach (var m in moves)
        {
            var qty = Math.Abs(m.Delta);
            var label = $"The float {What(m.MovementType)} of {CurrencyInfo.Code(m.Currency)} {qty:N2} on {BureauClock.ToLocal(m.CreatedAt):d MMM yyyy HH:mm}";
            // Money leaves the bank or till for a funding (a credit there) and arrives for the others.
            var side = m.MovementType == FloatMovementType.Fund ? TransactionType.Credit : TransactionType.Debit;
            var post = m.TransactionId is { } tid
                ? (byId.TryGetValue(tid, out var p) ? p : null)
                // Made before 19 Dec: no id. Its posting was written in the same moment, on the same account.
                : posts.Where(x => !used.Contains(x.Id) && x.TransactionType == side
                                   && x.SourceAccountType == m.RelatedAccountType && x.SourceAccountId == m.RelatedAccountId
                                   && Math.Abs((x.CreatedAt - m.CreatedAt).TotalSeconds) <= 10)
                       .OrderBy(x => Math.Abs((x.CreatedAt - m.CreatedAt).Ticks)).FirstOrDefault();
            if (post == null || used.Contains(post.Id))
            {
                problems.Add($"{label} has no bank or till side: nothing was taken from or paid into an account for it.");
                continue;
            }
            used.Add(post.Id);
            if (post.TransactionType != side || post.SourceAccountType != m.RelatedAccountType || post.SourceAccountId != m.RelatedAccountId)
            {
                problems.Add($"{label}: its posting {post.Code} is on another account or the wrong side.");
                continue;
            }
            decimal? expected = post.Currency == m.Currency ? qty
                : m.Rate is { } rate ? Math.Round(qty * rate, 2, MidpointRounding.AwayFromZero) : null;
            if (expected is null) { unchecked_++; continue; }   // bought in another currency before the rate was kept
            // From 23 Dec 2026 a purchase from a UGX till is in whole shillings; earlier ones kept their cents.
            if (Math.Abs(post.Amount - expected.Value) >= Tolerance
                && (post.Currency == m.Currency || post.Amount != CurrencyInfo.Round(qty * (m.Rate ?? 0m), post.Currency)))
                problems.Add($"{label}: its posting {post.Code} is {CurrencyInfo.Code(post.Currency)} {post.Amount:N2}, not {expected.Value:N2}.");
        }
        foreach (var p in posts.Where(p => !used.Contains(p.Id)))
            problems.Add($"Posting {p.Code} ({CurrencyInfo.Code(p.Currency)} {p.Amount:N2}) is marked as a float transfer, but the float has no movement for it.");

        var summary = problems.Count > 0
            ? $"{problems.Count} funding{(problems.Count == 1 ? "" : "s")} with a missing or different side."
            : moves.Count == 0 ? "No fundings yet."
            : $"All {moves.Count} matched to their posting{(unchecked_ > 0 ? $" ({unchecked_} bought in another currency before 19 Dec 2026 can't be checked for their rate)" : "")}.";
        return (problems, summary);
    }

    // ---------------- TB5: each exchange against its float legs ----------------
    private async Task<(List<string> Problems, string Summary)> ExchangeLegProblemsAsync(Guid companyId, Currency home)
    {
        // What each exchange's float legs add up to, by the database, next to what they should be:
        // a completed cash exchange takes in what the client gave and pays out what they got; a
        // voided one, or a client-account one (which doesn't move the float), nets to 0. A void
        // (VOID-) and a correction (FIX-) are part of the exchange.
        var all = _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId);
        var exchanges = _db.ExchangeTransactions.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && (e.Status == "Completed" || e.Status == "Voided"));
        var count = await exchanges.CountAsync();
        // S8 (23 Dec 2026): the float's movements are added up once per trade, home money apart from the
        // foreign currency (every trade has exactly one of each), and joined. Looked up trade by trade
        // it was most of the 2.9 s this report took at four years of data. A foreign leg in another
        // currency than the trade's counts as none, so the trade is listed.
        var legs = all.Where(m => m.Reference != null)
            .Select(m => new
            {
                Code = m.Reference!.StartsWith("VOID-") ? m.Reference.Substring(5) : m.Reference.StartsWith("FIX-") ? m.Reference.Substring(4) : m.Reference,
                m.Currency,
                Delta = m.BalanceAfter - m.BalanceBefore
            })
            .GroupBy(m => m.Code)
            .Select(g => new
            {
                Code = g.Key,
                Home = g.Sum(m => m.Currency == home ? (decimal?)m.Delta : 0m),
                Foreign = g.Sum(m => m.Currency == home ? 0m : (decimal?)m.Delta),
                From = g.Min(m => m.Currency == home ? null : (int?)m.Currency),
                To = g.Max(m => m.Currency == home ? null : (int?)m.Currency),
            });
        var off = await (
            from e in exchanges
            join l in legs on e.Code equals l.Code into found
            from l in found.DefaultIfEmpty()
            let foreignCur = (int?)(e.CurrencyGiven == home ? e.CurrencyReceived : e.CurrencyGiven)
            let homeSum = l.Home ?? 0m
            let foreignSum = l.From == foreignCur && l.To == foreignCur ? (l.Foreign ?? 0m) : 0m
            select new
            {
                e.Code, e.ExchangeType, e.Status, e.CurrencyGiven, e.AmountGiven, e.CurrencyReceived, e.AmountReceived,
                Moves = e.Status == "Completed" && e.ExchangeType == ExchangeType.Cash,
                Given = e.CurrencyGiven == home ? homeSum : foreignSum,
                Received = e.CurrencyGiven == home ? foreignSum : homeSum,
            })
            .Select(x => new
            {
                x.Code, x.ExchangeType, x.Status, x.CurrencyGiven, x.AmountGiven, x.CurrencyReceived, x.AmountReceived, x.Moves, x.Given, x.Received,
                GivenOff = x.Given - (x.Moves ? x.AmountGiven : 0m),
                ReceivedOff = x.Received + (x.Moves ? x.AmountReceived : 0m),
            })
            .Where(x => x.GivenOff >= Tolerance || x.GivenOff <= -Tolerance || x.ReceivedOff >= Tolerance || x.ReceivedOff <= -Tolerance)
            .OrderBy(x => x.Code)
            .Take(500)
            .ToListAsync();

        var problems = new List<string>();
        var legacy = off.Where(x => x.ExchangeType != ExchangeType.Cash && x.Status == "Completed"
                                    && Math.Abs(x.Given - x.AmountGiven) < Tolerance && Math.Abs(x.Received + x.AmountReceived) < Tolerance).ToList();
        if (legacy.Count > 0)
            problems.Add($"{legacy.Count} client-account exchange{(legacy.Count == 1 ? "" : "s")} made before 16 Dec 2026 still move{(legacy.Count == 1 ? "s" : "")} the float ({string.Join(", ", legacy.Take(3).Select(x => x.Code))}{(legacy.Count > 3 ? ", …" : "")}). Run the client-account correction.");
        foreach (var x in off.Except(legacy))
        {
            var g = x.Moves ? x.AmountGiven : 0m;
            var r = x.Moves ? -x.AmountReceived : 0m;
            var parts = new List<string>();
            if (Math.Abs(x.Given - g) >= Tolerance) parts.Add($"{CurrencyInfo.Code(x.CurrencyGiven)} in {x.Given:N2}, should be {g:N2}");
            if (Math.Abs(x.Received - r) >= Tolerance) parts.Add($"{CurrencyInfo.Code(x.CurrencyReceived)} out {x.Received:N2}, should be {r:N2}");
            problems.Add($"Exchange {x.Code}{(x.Status == "Voided" ? " (voided)" : "")}: the float's legs don't match it ({string.Join("; ", parts)}).");
        }
        var summary = problems.Count == 0
            ? (count == 0 ? "No exchanges yet." : $"All {count} exchanges match their float legs.")
            : $"{off.Count}{(off.Count == 500 ? "+" : "")} exchange{(off.Count == 1 ? "" : "s")} whose float legs don't match.";
        return (problems, summary);
    }

    // ---------------- TB4: the home-currency trial balance, from the P&L over the books' life ----------------
    private async Task<TrialBalanceHomeDto> HomeAsync(Guid companyId, Currency home, DateTime asOf)
    {
        TrialBalanceHomeDto None(string reason, DateTime from) => new(false, reason, from, new(), 0, 0, 0, false);
        var firsts = new List<DateTime?>
        {
            await _db.Transactions.AsNoTracking().Where(t => t.CompanyId == companyId && !t.IsDeleted).MinAsync(t => (DateTime?)t.TransactionDate),
            await _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId).MinAsync(m => (DateTime?)m.MovementDate),
            await _db.ExchangeTransactions.AsNoTracking().Where(e => e.CompanyId == companyId && !e.IsDeleted).MinAsync(e => (DateTime?)e.TransactionDate),
            await _db.ExchangeFloats.AsNoTracking().Where(f => f.CompanyId == companyId).MinAsync(f => (DateTime?)f.CreatedAt),
            await _db.CashAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.CompanyId == companyId).MinAsync(a => (DateTime?)a.CreatedAt),
            await _db.BankAccounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.CompanyId == companyId).MinAsync(a => (DateTime?)a.CreatedAt),
            await _db.MpesaAgents.IgnoreQueryFilters().AsNoTracking().Where(a => a.CompanyId == companyId).MinAsync(a => (DateTime?)a.CreatedAt),
            await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.CompanyId == companyId && u.Role == UserRole.Client).MinAsync(u => (DateTime?)u.CreatedAt),
        };
        var first = firsts.Where(d => d.HasValue).Select(d => d!.Value).DefaultIfEmpty(BureauClock.DayStartUtc(asOf)).Min();
        // The day before the first record, so everything the books hold is opened inside the period.
        var from = BureauClock.ToLocal(first).Date.AddDays(-1);
        if (from > asOf) from = asOf;
        if ((asOf - from).TotalDays > 3700) from = asOf.AddDays(-3700);

        var r = await _pl.GetAsync(companyId, from, asOf);
        if (!r.Success || r.Data is null) return None(r.Message ?? "The P&L for the books' life couldn't be worked out.", from);
        var p = r.Data;
        var n = p.NetWorth;
        if (!n.Available) return None(n.Reason ?? n.Message, from);

        var lines = new List<TrialBalanceHomeLineDto>();
        void Add(string name, decimal amount, bool debitWhenPositive, string? note = null)
        {
            if (amount == 0) return;
            var dr = debitWhenPositive ? amount > 0 : amount < 0;
            lines.Add(new(name, dr ? Math.Abs(amount) : 0m, dr ? 0m : Math.Abs(amount), note));
        }
        Add("Net assets at the valuation rate", n.Closing, true, "Tills, banks, mobile money and the float, less what clients are owed, each currency at the day's official rate or the bureau's mid.");
        Add("Net worth before the first day", n.Opening, false);
        Add("Opening balances", n.OpeningBalances, false, "Accounts, clients and the float opened with a balance.");
        Add("Exchange profit", p.TotalExchangeProfit, false, "Realised on trades: the P&L's exchange profit.");
        Add("Currency spread", p.TotalCurrencySpread, false, "On conversions inside client accounts and two-currency postings.");
        Add("Other income", p.TotalOtherIncome, false);
        Add("Expenses", p.TotalExpenses, true);
        Add("Revaluation", n.Revaluation, false, "Foreign money held, at today's value against what it cost or was posted at.");
        Add("Corrections", n.Corrections, false, "Client-account exchanges taken back out of the float.");
        Add("Not explained", n.Difference, false, "Must be 0.");
        var dr = Math.Round(lines.Sum(l => l.Debit), 2);
        var cr = Math.Round(lines.Sum(l => l.Credit), 2);
        return new TrialBalanceHomeDto(true, null, from, lines, dr, cr, Math.Round(n.Difference, 2), n.Ok);
    }
}
