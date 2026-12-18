using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// The trial balance (owner, 18 Dec 2026: "In and out must be equal when everything is posted
/// correctly. The difference must be zero.").
///
/// Every posting has two sides of equal amount. Added up per currency over every account the
/// bureau keeps, debits equal credits. The accounts:
///   - tills, banks, mobile money and the exchange float (a debit adds to them);
///   - client accounts (a credit adds: what the bureau owes);
///   - income and expense accounts;
///   - opening balances (the other side of each account's opening figure);
///   - currency conversion (the other side of each currency in a conversion: USD 100 in against
///     KES 13,000 out balances USD and KES separately through it).
/// Where the books keep only one side, the other is "float fundings and withdrawals" (a funding is
/// posted on the bank or till, and as a float movement, possibly in another currency) or currency
/// conversion (a conversion inside a client's account). The float's own lines come from its
/// movements. A one-sided posting with any other reference has no other side: it shows as a
/// difference.
///
/// Second check: every account must hold what its opening and postings add up to. A balance
/// changed without a posting (an edited figure, a lost write) shows as a mismatch on its line.
/// Everything is summed by the database, grouped; nothing is loaded posting by posting.
/// </summary>
public class TrialBalanceService
{
    private const decimal Tolerance = 0.01m;
    private static readonly string[] GroupOrder =
        { "Tills", "Banks", "Mobile money", "Exchange float", "Client accounts", "Income", "Expenses", "Opening balances", "Currency conversion", "Unknown accounts" };

    private readonly AppDbContext _db;
    public TrialBalanceService(AppDbContext db) => _db = db;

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
    }

    public async Task<ApiResponse<TrialBalanceDto>> GetAsync(Guid companyId)
    {
        var home = await _db.BaseCurrencyAsync(companyId);
        var lines = new Dictionary<(string Key, Currency Cur), Line>();
        var problems = new List<string>();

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
        // Fundings, withdrawals and profit settlements: posted once on the bank or till (FLOAT-TXN)
        // and once as a float movement, not always in the same currency (USD bought for the float
        // with shillings from the bank). Both meet here; a same-currency transfer nets to 0.
        Line FloatTransfers(Currency c) => Get("float-transfers", c, "Currency conversion", "Float fundings and withdrawals", null);

        // ---------------- the accounts, what they held at the start and hold now ----------------
        var known = new Dictionary<(AccountType, Guid), (string Group, string Name, bool? Asset)>();
        void Opening(Line l, decimal opening)
        {
            if (opening == 0 || l.AssetSense is not { } asset) return;
            // An asset opens with a debit, what the bureau owes with a credit; the other side is equity.
            var side = (asset ? opening > 0 : opening < 0) ? TransactionType.Debit : TransactionType.Credit;
            Post(l, side, Math.Abs(opening));
            Post(Openings(KeyCurrency(l)), Other(side), Math.Abs(opening));
        }
        Currency KeyCurrency(Line l) => lines.First(kv => ReferenceEquals(kv.Value, l)).Key.Cur;

        foreach (var a in await _db.CashAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
        {
            var name = $"Cash {CurrencyInfo.Code(a.Currency)}";
            known[(AccountType.Cash, a.Id)] = ("Tills", name, true);
            var l = Get($"{AccountType.Cash}:{a.Id}", a.Currency, "Tills", name, true);
            l.Held = a.Balance; Opening(l, a.OpeningBalance);
        }
        foreach (var a in await _db.BankAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
        {
            var name = $"{a.BankName} {a.AccountNumber}".Trim();
            known[(AccountType.Bank, a.Id)] = ("Banks", name, true);
            var l = Get($"{AccountType.Bank}:{a.Id}", a.Currency, "Banks", name, true);
            l.Held = a.Balance; Opening(l, a.OpeningBalance);
        }
        foreach (var a in await _db.MpesaAgents.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
        {
            var name = string.IsNullOrWhiteSpace(a.AgentName) ? MobileMoney.Name(a.Provider) : a.AgentName;
            known[(AccountType.Mpesa, a.Id)] = ("Mobile money", name, true);
            var l = Get($"{AccountType.Mpesa}:{a.Id}", MobileMoney.CurrencyOf(a, home), "Mobile money", name, true);
            l.Held = a.Balance; Opening(l, a.OpeningBalance);
        }
        foreach (var c in await _db.ExpenseCategories.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.Id, x.Name }).ToListAsync())
            known[(AccountType.Expense, c.Id)] = ("Expenses", c.Name, null);
        foreach (var c in await _db.IncomeAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.Id, x.Name }).ToListAsync())
            known[(AccountType.Income, c.Id)] = ("Income", c.Name, null);

        // Clients: one line per currency on the statement; each client is checked on its own.
        var clientNames = new Dictionary<Guid, string>();
        var clientHeld = new Dictionary<(Guid, Currency), (decimal Opening, decimal Held)>();
        foreach (var c in await _db.Users.IgnoreQueryFilters().AsNoTracking()
                     .Where(u => u.CompanyId == companyId && u.Role == UserRole.Client)
                     .Select(u => new { u.Id, u.FullName, u.BalanceKES, u.BalanceUSD, u.OpeningBalanceKES, u.OpeningBalanceUSD }).ToListAsync())
        {
            clientNames[c.Id] = c.FullName;
            clientHeld[(c.Id, Currency.KES)] = (c.OpeningBalanceKES, c.BalanceKES);   // storage slots, not the base
            clientHeld[(c.Id, Currency.USD)] = (c.OpeningBalanceUSD, c.BalanceUSD);
        }
        foreach (var r in await _db.ClientCurrencyBalances.IgnoreQueryFilters().AsNoTracking()
                     .Where(x => x.CompanyId == companyId && !x.IsDeleted).ToListAsync())
            clientHeld[(r.ClientId, r.Currency)] = (r.OpeningBalance, r.Balance);
        var clientFlows = new Dictionary<(Guid, Currency), (decimal Debit, decimal Credit)>();
        void ClientLeg(Guid id, Currency cur, TransactionType side, decimal amount)
        {
            var f = clientFlows.TryGetValue((id, cur), out var had) ? had : (0m, 0m);
            clientFlows[(id, cur)] = side == TransactionType.Debit ? (f.Item1 + amount, f.Item2) : (f.Item1, f.Item2 + amount);
        }

        // ---------------- the postings, summed by the database ----------------
        var live = _db.Transactions.AsNoTracking().Where(t => t.CompanyId == companyId && !t.IsDeleted);
        var sources = await live
            .GroupBy(t => new { t.SourceAccountType, t.SourceAccountId, t.Currency, t.TransactionType })
            .Select(g => new { Type = g.Key.SourceAccountType, Id = g.Key.SourceAccountId, Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount) })
            .ToListAsync();
        var dests = await live
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId))
            .GroupBy(t => new { t.DestAccountType, t.DestAccountId, Cur = t.CounterCurrency ?? t.Currency, t.TransactionType })
            .Select(g => new { Type = g.Key.DestAccountType, Id = g.Key.DestAccountId, g.Key.Cur, Side = g.Key.TransactionType, Amount = g.Sum(t => t.CounterAmount ?? t.Amount) })
            .ToListAsync();
        // One-sided postings (an account to itself): the float side, or a conversion inside a client account.
        var singles = await live
            .Where(t => t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
            .GroupBy(t => new
            {
                Kind = (t.Reference ?? "").EndsWith("FLOAT-TXN") ? 0 : (t.Reference ?? "").Contains("EXC-") ? 1 : 2,
                t.Currency, t.TransactionType
            })
            .Select(g => new { g.Key.Kind, Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount), Count = g.Count() })
            .ToListAsync();
        var crossFrom = await live
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
                        && t.CounterCurrency != null && t.CounterCurrency != t.Currency)
            .GroupBy(t => new { t.Currency, t.TransactionType })
            .Select(g => new { Cur = g.Key.Currency, Side = g.Key.TransactionType, Amount = g.Sum(t => t.Amount) })
            .ToListAsync();
        var crossTo = await live
            .Where(t => !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId)
                        && t.CounterCurrency != null && t.CounterCurrency != t.Currency)
            .GroupBy(t => new { Cur = t.CounterCurrency!.Value, t.TransactionType })
            .Select(g => new { g.Key.Cur, Side = g.Key.TransactionType, Amount = g.Sum(t => t.CounterAmount ?? t.Amount) })
            .ToListAsync();

        void AccountLeg(AccountType type, Guid id, Currency cur, TransactionType side, decimal amount)
        {
            if (type == AccountType.Client) { ClientLeg(id, cur, side, amount); return; }
            if (known.TryGetValue((type, id), out var k))
                Post(Get($"{type}:{id}", cur, k.Group, k.Name, k.Asset), side, amount);
            else
                Post(Get($"{type}:{id}", cur, "Unknown accounts", $"{type} account not on the books ({id.ToString()[..8]})", null), side, amount);
        }
        foreach (var r in sources) AccountLeg(r.Type, r.Id, r.Cur, r.Side, r.Amount);
        foreach (var r in dests) AccountLeg(r.Type, r.Id, r.Cur, Other(r.Side), r.Amount);
        foreach (var r in singles)
        {
            if (r.Kind == 0) Post(FloatTransfers(r.Cur), Other(r.Side), r.Amount);
            else if (r.Kind == 1) Post(Conversion(r.Cur), Other(r.Side), r.Amount);
            else problems.Add($"{r.Count} posting{(r.Count == 1 ? "" : "s")} in {CurrencyInfo.Code(r.Cur)} name{(r.Count == 1 ? "s" : "")} one account on both sides ({r.Side.ToString().ToLowerInvariant()} {r.Amount:N2}) with no other side recorded.");
        }
        // A conversion: each currency balances through currency conversion.
        foreach (var r in crossFrom) Post(Conversion(r.Cur), Other(r.Side), r.Amount);
        foreach (var r in crossTo) Post(Conversion(r.Cur), r.Side, r.Amount);

        // ---------------- the float: trades and corrections (fundings come through FLOAT-TXN) ----------------
        var moves = await _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId)
            .GroupBy(m => new { m.Currency, m.MovementType })
            .Select(g => new
            {
                Cur = g.Key.Currency, Type = g.Key.MovementType,
                In = g.Sum(m => m.BalanceAfter > m.BalanceBefore ? m.BalanceAfter - m.BalanceBefore : 0m),
                Out = g.Sum(m => m.BalanceAfter < m.BalanceBefore ? m.BalanceBefore - m.BalanceAfter : 0m)
            })
            .ToListAsync();
        foreach (var r in moves)
        {
            var fl = Float(r.Cur);
            var cv = r.Type is FloatMovementType.ExchangeIn or FloatMovementType.ExchangeOut or FloatMovementType.Adjustment
                ? Conversion(r.Cur) : FloatTransfers(r.Cur);
            fl.Debit += r.In; cv.Credit += r.In;
            fl.Credit += r.Out; cv.Debit += r.Out;
        }
        var floatHeld = new Dictionary<Currency, decimal>();
        var fx = await _db.ExchangeFloats.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId);
        if (fx != null)
        {
            floatHeld[home] = fx.KesBalance;   // the float's home money, whatever the home currency
            if (home != Currency.USD) floatHeld[Currency.USD] = fx.UsdBalance;
            foreach (var b in await _db.ExchangeFloatBalances.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
                if (b.Currency != home) floatHeld[b.Currency] = b.Balance;
        }
        foreach (var (cur, held) in floatHeld)
        {
            if (held == 0 && !moves.Any(m => m.Cur == cur)) continue;
            var l = Float(cur);
            l.Held = held;
            // The float has no opening figure of its own: what it held before its first movement.
            Opening(l, held - moves.Where(m => m.Cur == cur).Sum(m => m.In - m.Out));
        }

        // ---------------- clients: one line per currency; each client checked ----------------
        var clientMismatch = new List<string>();
        foreach (var key in clientHeld.Keys.Union(clientFlows.Keys).ToList())
        {
            var (id, cur) = key;
            var (opening, held) = clientHeld.TryGetValue(key, out var h) ? h : (0m, 0m);
            var (debit, credit) = clientFlows.TryGetValue(key, out var f) ? f : (0m, 0m);
            if (opening == 0 && held == 0 && debit == 0 && credit == 0) continue;
            var l = Get("clients", cur, "Client accounts", "Client accounts", false);
            l.Held = (l.Held ?? 0) + held;
            l.Debit += debit; l.Credit += credit;
            Opening(l, opening);
            var byPostings = opening + credit - debit;
            if (Math.Abs(held - byPostings) >= Tolerance)
                clientMismatch.Add($"{(clientNames.TryGetValue(id, out var n) ? n : "A client")} holds {CurrencyInfo.Code(cur)} {held:N2}, but the opening and postings make {byPostings:N2}.");
        }

        // ---------------- per currency ----------------
        var currencies = new List<TrialBalanceCurrencyDto>();
        foreach (var cur in lines.Keys.Select(k => k.Cur).Distinct().OrderBy(c => c == home ? 0 : 1).ThenBy(c => c.ToString()))
        {
            var rows = new List<TrialBalanceLineDto>();
            foreach (var l in lines.Where(kv => kv.Key.Cur == cur).Select(kv => kv.Value)
                         .OrderBy(l => Array.IndexOf(GroupOrder, l.Group)).ThenBy(l => l.Name))
            {
                if (l.Debit == 0 && l.Credit == 0 && (l.Held ?? 0) == 0) continue;
                // In the account's own sense: a debit adds to an asset, a credit to what is owed.
                decimal? by = null;
                if (l.AssetSense.HasValue) by = l.AssetSense.Value ? l.Debit - l.Credit : l.Credit - l.Debit;
                decimal? mismatch = by is { } b && l.Held is { } held ? held - b : null;
                if (mismatch is { } m && Math.Abs(m) >= Tolerance && l.Group != "Client accounts")
                    problems.Add($"{l.Name} holds {CurrencyInfo.Code(cur)} {l.Held:N2}, but its opening and postings make {by:N2}: it was changed without a posting.");
                rows.Add(new TrialBalanceLineDto(l.Group, l.Name, Math.Round(l.Debit, 2), Math.Round(l.Credit, 2),
                    by is { } bb ? Math.Round(bb, 2) : null, l.Held is { } hh ? Math.Round(hh, 2) : null, mismatch is { } mm ? Math.Round(mm, 2) : null));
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
        problems.AddRange(clientMismatch.Take(10));
        if (clientMismatch.Count > 10) problems.Add($"…and {clientMismatch.Count - 10} more client accounts like that.");

        var allOk = problems.Count == 0 && currencies.All(c => c.Ok);
        return new ApiResponse<TrialBalanceDto>(true, allOk ? "Balanced" : "Not balanced",
            new TrialBalanceDto(DateTime.UtcNow, home, allOk, currencies, problems));
    }
}
