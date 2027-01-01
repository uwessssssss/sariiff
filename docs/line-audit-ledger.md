# Line-by-line audit ledger

Every source file, read in full, with what was found. "Proven" = a test failed on the
unfixed code and passes after the fix. Started 13 Nov 2026.

Status key: READ = every line read; FIXED = bug fixed with a test; OPEN = found, not yet fixed.

## Backend: Services/Transactions (1,700 lines) — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| TransactionService.cs | 53 | READ | none |
| TransactionService.Create.cs | 333 | READ, FIXED | T1, T2, T3, T4 |
| TransactionService.Balances.cs | 241 | READ, FIXED | T5 |
| BalanceLock.cs | 42 | READ | none |
| TransactionService.Delete.cs | 229 | READ, FIXED | T6, R4 |
| TransactionService.Queries.cs | 82 | READ, FIXED | Q1, Q2 |
| TransactionService.Summary.cs | 81 | READ, FIXED | S1 |
| ReconciliationService.cs | 439 | READ, FIXED | R1, R3 |
| InvoiceService.cs | 200 | READ, FIXED | I1 (rounding and discount fixed 12 Nov) |

All 13 proven: each had a failing test in LineAuditTransactionsTests before its fix.

| Id | Bug | Fix |
|---|---|---|
| T1 | A posting in two currencies with no amount for the second posted the SAME number in it (USD 100 booked as KES 100) | Refused: the second amount is required |
| T2 | A "counter amount" in the same currency moved 100 on one side and 90 on the other; the row kept only 100, so the statement no longer matched the balance | Refused unless the two amounts are equal |
| T3 | An unknown transaction type number was treated as a Credit | Refused |
| T4 | Any transaction date was accepted (year 2090, year 1900) | Future dates and dates before 2000 refused; back-dating stays |
| T5 | An expense leg was accepted with any category id, even another bureau's: cash could leave a till against nothing | The category must be one of the bureau's own |
| T6 | Reversing the same transaction from several requests at once reversed it every time (6 of 6 in the test): the "already reversed" check ran before any lock | The transaction row is locked first |
| R4 | A reversed posting stayed "pending" in reconciliation for ever, and its reversal counted alone (expected balance off by the amount) | The pair is marked matched and cancels out |
| Q1 | The currency filter on the transaction list missed postings whose second side was in that currency | Matches either side |
| Q2 | Editing a transaction accepted a description or notes of any length | Same limits as when posting (500 / 2,000) |
| S1 | Today's summary showed money moved into the exchange float as both in and out of the till (net 0) | Counted once, as out |
| R1 | A cash count could be saved for an account id that does not exist, or for a client | Only the bureau's own tills |
| R3 | Reconciling a till that received the second currency used the first currency's amount (a shilling bank account showed "USD 100" and expected 100, not 13,000) | Uses the till's own side |
| I1 | An invoice could be linked to another bureau's client id | The client must be the bureau's own |

Noted, not changed (design, not a defect): client accounts may go below zero (overdraft) with no limit; a reconciled transaction can be reversed; office "Credit/Debit" filter means the posting's type.

## Backend: Services/Exchange (2,176 lines) and ExchangeController (358) — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| ExchangeService.cs | 46 | READ | none |
| ExchangeService.Trades.cs | 577 | READ, FIXED | X1, X2, X3, X13, X14 |
| ExchangeService.Helpers.cs | 176 | READ, FIXED | X10 (other currencies) |
| ExchangeService.Currencies.cs | 198 | READ | none |
| ExchangeService.Rates.cs | 117 | READ, FIXED | X5 |
| ExchangeRateService.cs | 129 | READ, FIXED | X4, X5, X15 |
| ExchangeService.Float.cs | 358 | READ, FIXED | X7, X8, X13 |
| ExchangeService.DailyFloat.cs | 257 | READ, FIXED | X9, X10, X11, X13 |
| ExchangeService.Reports.cs | 318 | READ, FIXED | X12 |
| ExchangeController.cs | 358 | READ | none (its checks are repeated in the service) |

All 14 proven: each had a failing test in LineAuditExchangeTests before its fix.

| Id | Bug | Fix |
|---|---|---|
| X1 | An unknown exchange type number was booked like a cash exchange but skipped the "does the float hold enough" check | Refused |
| X2 | Searching exchanges did not find a walk-in customer by name (only registered clients) | The walk-in name is searched too |
| X3 | Voiding a cash exchange went through even when the float no longer held what had to be handed back, leaving the float below zero | Refused, with the amount the float is short |
| X4 | The older rate endpoints reported every rate as USD (a EUR rate read "USD"), and accepted rates of any size | They name the currency and use the same limits |
| X5 | With two active rates for one currency (left by two Set Rate requests at the same moment), the screen could show one rate while trades used the other, and the stale one stayed active for ever | Reads use the newest, the one trades use; setting a rate switches off every older one |
| X7 | Buying float at a rate took a fraction of a cent from the till (1 × 129.535 = 129.535), while the posting was rounded | Rounded once, to cents |
| X8 | Foreign currency moved into the float with no rate set entered at a cost of ZERO; its whole sale price was later booked as profit that could be paid out | Refused until today's rate is set |
| X9 | Once the opening count was recorded, "today's summary" froze: 0 exchanges, no volumes and the morning's float, until the day was closed | An open day is always built live |
| X10 | With no opening count, the day "opened" on the last count ever recorded (even from days before), or else on the balance right now (so opening always equalled closing). Closing without an opening did the same | Opens on the float as it stood when the day began: the balance now minus today's movements |
| X11 | A negative physical count was accepted for other currencies (EUR −5), and for KES/USD when not called through the controller | Refused in every currency |
| X12 | The profit report's daily breakdown grouped by the UTC date: a trade at 00:30 bureau time was reported on the previous day | Grouped by the bureau's calendar day |
| X13 | Exchange notes, float notes, opening/closing notes and void reasons had no length limit; a blank void reason was accepted by the service | 2,000 characters for notes, 500 for a void reason, which is required |
| X14 | A walk-in with a blank name was saved with an empty name | Recorded as "Walk-in Client" |
| X15 | The converter accepted zero and negative amounts | Refused |

Noted, not changed (needs the owner's decision): exchanges can still be made after the day is closed, and those trades appear in no daily summary; an exchange from a client's account may take the float below zero (by design: no cash moves); voided exchanges are hidden from the exchange list; a large-transaction threshold of 0 flags every exchange.

## Backend: Services/Clients (2,755 lines) and the client controllers (441) — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| ClientService.cs | 735 | READ, FIXED | CL1–CL7 |
| StatementHelper.cs | 682 | READ | none confirmed (see notes) |
| ClientAlertHelper.cs | 125 | READ | none |
| BalanceAlertService.cs | 216 | READ (12 Nov bug hunt, fixed then: undefined currency/direction) | none new |
| ClientPortalService.cs and its 7 parts | 997 | READ (12 Nov bug hunt, ledger rewritten then) | CL3 (password), CL7 (alerts paging) |
| ClientController.cs | 132 | READ | none (paging is clamped by the global filter) |
| ClientPortalController.cs | 255 | READ | none |
| BalanceAlertController.cs | 54 | READ | none (see notes) |

6 defects proven, plus 1 hardening item (CL7): each test failed in CI before its fix (commits 133c7e6 and 6be4942).

| Id | Bug | Fix |
|---|---|---|
| CL1 | Editing a client's phone number did nothing: both edit forms send it, the service never read it, and still answered "Client updated successfully". When added, it must also be checked (format, another client's number) and cut a phone login proved on the old number | Saved, checked, and the old number's phone login is cut |
| CL2 | Deactivating a client through edit left their portal sessions open (Archive ended them) | Ended, as Archive does |
| CL3 | Convert-to-permanent, office password reset and the client's own password change accepted passwords over 128 characters (create refuses them) | Same rule everywhere |
| CL4 | Edit stored an ID/passport of any length (create refuses more than 50) | Same limit |
| CL5 | A client of an undefined type (5) could be created: neither permanent nor walk-in | Refused |
| CL6 | Names were stored with surrounding spaces, and a search with a space around the word found nobody (list and lookup) | Trimmed |
| CL7 (hardening, corrected 13 Nov) | The services themselves accepted page 0 and any page size. **Correction:** through the API this was never reachable: a global filter (PagingClampFilter) already clamps `page` and `pageSize` on every endpoint. It was first recorded here as a server error; that was wrong. Not counted as a defect | The services clamp too (cap 500 for clients, 200 for alerts) |

Noted, not changed: statements match a cash till by type and currency, so two tills in the same currency would share one statement (checked in Accounts); the stats' "clients with debit" counts positive balances (the web compensates); stats debit/credit totals include reversed pairs (both legs, so they net out in the balance, but inflate the turnover figures); BalanceAlertController answers 200 even when a rule is refused (the body says success=false, and the web reads it); a duplicate alert with the same title and transaction within an hour is dropped on purpose. Found for the mobile audit: the mobile transaction form loads only the first 500 clients, so client 501 onward cannot be picked there.

## Backend: Services/Accounts (1,331 lines + AccountActivity, new) — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| CashAccountService.cs | 285 | READ | none (one till per currency is enforced by a unique index, which settles the statement question left open under Clients) |
| BankAccountService.cs | 223 | READ, FIXED | AC1, AC2, AC4, CM1 |
| MpesaAgentService.cs | 228 | READ, FIXED | AC1, AC4, AC5, CM1 |
| MobileMoney.cs | 80 | READ, FIXED | AC3 |
| ExpenseService.cs | 515 | READ, FIXED | EX1–EX6, AC2, FL1, LEN1 |

| Id | Bug | Fix |
|---|---|---|
| AC1 | Bank, account-holder and agent names were checked with the rule for people's names: letters only. "I&M Bank" (a major Kenyan bank), "Shop 24", "Amana Forex (K) Ltd" were refused | A business-name rule: any characters, 2 to the column's length, no script |
| AC2 | A switched-off bank account or wallet, or an archived client, still took new postings, expenses, float funding and exchanges. The web hid them; the API and the mobile app did not | Refused with the reason; reversing an old posting still works |
| AC3 | The start-up currency backfill looked only at the sending side of each posting, so a wallet that had only received money (then paid it out) counted as unused and had its UGX history relabelled as KES | Both sides are looked at |
| AC4 | Branch codes and store numbers had no length limit | 50 characters |
| AC5 | An undefined agent type number was stored | Refused |
| CM1 | Phone, e-mail and account numbers were CHECKED trimmed but stored and compared untrimmed, so a trailing space got a second client, bank account or bureau past the duplicate check | Trimmed before checking and storing (clients, portal profile, bank accounts, wallets, bureaus) |
| EX1 | An expense dated in the future or with no date (stored as year 1) was accepted; postings refuse both | Same rule as postings |
| EX2 | Editing an expense skipped every check that recording it applies | Same limits |
| EX3 | Renaming a category was not checked (blank, too long, another category's name); "rent" next to "Rent" was allowed | Checked; names unique ignoring case |
| EX4 | An expense could be booked to a switched-off category | Refused |
| EX6 | An undefined payment-method number was stored | Refused |
| EX5 (hardening) | The expense list service accepted page 0 and any size; the API filter already clamps them | Clamped in the service too; not counted |

## Backend: Services/Reports (453) — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| ReportService.cs | 244 | READ (rewritten 12 Nov) | none new |
| DashboardService.cs | 173 | READ | none |
| CurrencyRollup.cs | 36 | READ | none |
| ReportController.cs | 53 | READ, FIXED | RP1 (not proven, see below) |

RP1, fixed but NOT proven by a test: the daily report with no date asked for the UTC day, which from 00:00 to 03:00 in Nairobi/Kampala is yesterday. Both apps always send a date, so only direct API callers saw it; the test would depend on the time of day it runs. Now the bureau's day.

Noted, not changed: the super-admin "transactions today" also counts removed bureaus' postings.

## Backend: Services/Notifications (509) and the device-token controller — complete

| File | Lines | Status | Findings |
|---|---|---|---|
| NotificationService.cs | 253 | READ, FIXED | NT1 |
| PushNotificationService.cs | 101 | READ | none |
| SmsService.cs | 155 | READ | none (it logs full numbers on success: noted) |
| DeviceTokenController.cs | 76 | READ, FIXED | DT1 |

| Id | Bug | Fix |
|---|---|---|
| NT1 | Every SMS is copied to NotificationLogs, and the copies kept new accounts' passwords and live sign-in codes in plain text | The stored copy blanks the secret |
| DT1 | One phone's push token stayed active for every account ever signed in on it. The app keeps the token after sign-out (its comment said notifications carry no amounts; they do), so after an office tablet changed hands, office balance alerts and the previous client's amounts went to the next user | Registering a token switches it off for every other account; the app's comment corrected |

## Backend: Services/Common (713) — complete

BureauClock, CsvText, RequestMetrics, CodeGenerator and ValidationHelper read in full. Findings: CM1 (above, the trimming gap is in how callers use ValidationHelper) and the code prefix (CP1 below). New helpers: `ValidateLabel` (business names) and `Fit` (text cut to its column).

## Backend: Services/Auth (1,464) — complete (re-read in full; the 13 Nov sign-in audit fixes are not repeated here)

| Id | Bug | Fix |
|---|---|---|
| AU1 | Sign-in routed on the upper-cased code but looked the account up with the code as typed. The mobile app only trims it, and phone keyboards capitalise the first letter, so "Qab-cl-…" was "Invalid credentials". The SMS-code step had the same problem | Code upper-cased and phone trimmed once, used everywhere |
| AU2 | One refresh token sent twice at the same moment opened two sessions (both requests read "not revoked yet") | Taken in one database statement; the second is refused |
| AU3 | Linking a bureau to the phone login kept the old wrong-password count after a lock ran out, so the first typo locked the account for another 30 minutes (fixed for the password sign-in on 13 Nov, missed here) | The count restarts |

Noted, not changed: an OTP can be requested twice in the same instant (two SMS); a revoked phone-login session's access token still works while the same person has another live session (the per-request check is per person, not per session).

## Backend: Services/Admin (2,168) — complete

| Id | Bug | Fix |
|---|---|---|
| CP1 | Bureau names used the person-name rule ("24/7 Forex & Exchange" refused); the code prefix made from a name kept "&" and "(" | Business-name rule; prefix from letters and digits only |
| CP2 | (CM1) a trailing space got a second bureau onto one number | Trimmed |
| CP3 | Tax ID, website and address had no limits or script check | 50 / 255 / 500, checked |
| DUP | New clients, converted clients and new bureaus got their password by SMS twice (the "WhatsApp" notification is SMS now, and a second SMS followed) | One SMS |
| FN2 | A subscription payment of 1500.005 was recorded; reference and notes had no limits | Same amount rule as everywhere; limits |
| AN1 | The super-admin Analytics screen showed "Avg. session 30m" for every platform: a constant, never measured | Reported as not measured |
| BC1 | Both screens offer KES or UGX as a bureau's home currency, but the API accepted USD or EUR, which makes a bureau that trades "USD against USD" | KES or UGX only |
| PG1 (hardening) | Admin, audit, invoice and reconciliation list services accepted page 0 and any size; the API filter already clamps them | Clamped in the services; not counted |

Noted, not changed: the platform "total volume" figures add different currencies (the screens show the per-currency lists instead); a trial bureau never expires unless an expiry date is set; the audit CSV stops at 10,000 rows without saying so; trusted-device ids appear in the audit log.

## Backend: failure paths (every money service) — FL1

| Id | Bug | Fix |
|---|---|---|
| FL1 | When a save failed, the services rolled the database transaction back and then wrote the error to the system log through the SAME context, whose save wrote the half-done posting, expense, exchange or float move again: the money moved although the user was told it failed (and could retry, moving it twice) | Tracked changes are dropped after every rollback |

## Backend: API controllers (2,671) — complete

All 22 controllers read in full. Findings: CC1, DT1 (above), RC1, and RP1 (Reports).

| Id | Bug | Fix |
|---|---|---|
| CC1 | The cash statement accepted the money-in/money-out filter and dropped it (passed null); bank and wallet statements pass it | Passed on |
| RC1 | /api/transaction/recent?count=1000000 loaded and mapped the whole history ("count" is not covered by the paging filter) | 1 to 100 |

## Backend: Middleware (650) and Program.cs (536) — complete

Read in full. No new defect proven. Noted: unexpected InvalidOperationExceptions under 100 characters are shown to the user with a 400 (e.g. "Sequence contains no elements"); a failed 5xx after money was saved releases the idempotency key; the development seed log lists five test clients it never creates.

## Backend: Data (792) — complete

| Id | Bug | Fix |
|---|---|---|
| LEN1 | Text built from user input plus a prefix overflowed its column in PostgreSQL: "REVERSAL: " + a 500-character description, so any posting described in more than 490 characters could never be reversed; "Expense: Rent - " + description, so a long expense description could not be saved; category names were checked to 255 against a 100-character column (a server error) | Built text is cut to the column; category names to 100 |

## Backend: Core (3,458) — complete at declaration level

Enums, entity defaults and every record default were read; DTO and interface bodies were read where the services use them. No defect of their own.

## Corrections and the sign-out round (13 Nov)

- AC3: the first test also posted from a till, which the old backfill did count; it passed before the fix, so it proved nothing. Rewritten to the real gap (a wallet-to-wallet move that was reversed) and proven failing alone (b7befa6) before the fix.
- LEN1 (reversal): the first test reversed a client posting, which the general reversal always refuses, so it failed for the wrong reason. Moved to cash-to-bank, proven failing with the old reversal text restored for one run, then fixed (c44e9b6).
- An older test expected the category name "Fuel#2" to be refused; that was the letters-only rule replaced under AC1. It now expects acceptance, and script is still refused.

| Id | Bug | Fix |
|---|---|---|
| LO1 | Signing out on one office device ended EVERY session of the bureau. Both apps sign out by themselves after a few idle minutes (3 on the phone), so an idle counter tablet logged the back office out mid-work | The apps send their own refresh token and only that session ends; without a token the old behaviour stays |

## Mobile (14,621 lines) — in progress

When these were found there was no React Native test harness, so they were fixed by reading. Since 14 Nov the phone screens run in tests/screens (phone-kit.js) and each fix below is proven there: see "Proof of the fixes first made by reading" at the end.

| Id | Bug | Fix |
|---|---|---|
| M1 | The posting form loaded only the first 500 clients, and offered switched-off bank accounts, wallets and archived clients | Every client, page by page; only active accounts |
| M2 | Screens cache data (dashboard balances) under keys not tied to the account. Sign-out cleared the cache, but session expiry and a new sign-in did not, so the next person on the phone could see the previous account's figures | Cleared on expiry and on every sign-in |
| M3 | Closing the PIN box after starting a reversal left the reversal pending; entering the PIN for the next NEW transaction then started that old reversal instead of saving the transaction | Cleared when the box closes and when a new transaction starts |
| M4 | Making a walk-in client permanent set the password "Change@123" for every client (and the server texted it). Anyone with a client's code and phone number could sign in as them. The web asks staff for the password | The phone asks for the password too |
| M5 | The client search was sent unencoded: "+" in a phone number arrived as a space and "&" cut the query | Encoded |
| (LO1) | Sign-out sent no token, so it ended every device's session | Sends this phone's refresh token |
| M6 | The exchange client picker searched only the first 200 clients the lookup returns, so client 201 onward could never be picked | The search asks the server (name, phone or code) |
| M7 | Exchange PIN: closing the PIN box after starting a void left the void pending, so the PIN for the next exchange started the old void instead (same as M3) | Cleared when a new exchange starts |
| M8 | Float and expense forms offered switched-off bank accounts and wallets; the expense currency was not tied to the chosen account | Only active accounts; choosing an account sets the currency |
| M9 | The invoices screen loaded the latest 50 invoices, and its "Paid" and "Outstanding" totals were sums of those 50 only | Every invoice, page by page |
| M10 | The invoice client picker showed the first 200 clients, with no search | A search box that asks the server |
| M11 | The phone's transaction search box sent `search`, which the API ignored: typing filtered nothing (proven failing first) | The API searches code, reference and description |

Backend, found while reading the mobile expense form:

| Id | Bug | Fix |
|---|---|---|
| EX7 | A cash expense was paid from the till of the expense's currency, whatever till was chosen: "Cash USD" with the currency left at KES quietly paid from the shilling till (proven failing first, af8fece) | Refused unless the chosen till holds that currency |

| Id | Bug | Fix |
|---|---|---|
| M12 | Every money field read typed text with parseFloat, which stops at the first character it does not understand: "1,500" was recorded as 1, "15o0" as 15. Android number keyboards offer "," and pasted amounts carry thousands separators (proven failing first, f93b931: 9 of 17 cases) | utils/amount.ts parseAmount: commas only as thousands separators, anything else refused; every form refuses text that is not an amount before sending |
| M13 | The SMS code boxes took one digit each, with no one-time-code hint: a code pasted or filled in from the SMS kept only its first digit (proven by a screen test: fails on the old screens, passes now) | A whole code spreads over the boxes; the first box is marked as the one-time-code field (iOS and Android autofill) |
| M14 | The super admin could sign in on the phone and landed in the bureau tabs, where every request is refused (proven by a screen test: fails on the old screens, passes now) | Refused with "the super admin dashboard is on the web"; the session it opened is ended |
| M15 | Phone sign-in: a failing encrypted store left the opening spinner up for good (proven by a screen test: fails on the old screens, passes now) | Falls back to the phone-number step |
| AU5 | React Native's Hermes engine has no crypto.getRandomValues without a polyfill, so [Likely] the AU4 device id came out empty on phones (every office sign-in asked for a code) and the phone-sign-in secret fell back to Math.random. Proven by a screen test | expo-crypto (added through the fix-mobile-deps workflow, which regenerates the lock file on GitHub); no secure source means no trusted device, never Math.random |
| M16 | Receipts and CSV exports on the phone bypassed the token refresh: after the one-hour sign-in they failed with "Server returned 401" (proven by a screen test: fails on the old screens, passes now) | Refresh once on 401, as every other request |
| M17 | A Render outage page (HTML) showed as "JSON Parse error: Unexpected character <" (proven by a screen test: fails on the old screens, passes now) | Plain message: the server is starting or unavailable |
| M18 | Unused helpers that would mislead: daily summaries sent startDate/endDate (the API reads from/to); "getMonthlyReport" fetched one day (proven by a screen test: fails on the old screens, passes now) (route/parameter cross-check script over both apps) | Corrected / removed |
| M19 | The phone showed Ugandan shillings with cents ("USh 1,800,000.00") (proven failing first, d7f4552) | Whole shillings; statements, receipts, invoices and WhatsApp confirmations use each currency's decimals |
| M20 | The exchange confirmation sent the received amount as String(n): "15467.5" (proven by a screen test: fails on the old screens, passes now) | Formatted in its currency |
| M21 | Password and email fields let Android keyboards capitalise the first letter (the login password did so whenever shown) (proven by a screen test: fails on the old screens, passes now) | No auto-capitalisation or correction on those fields |
| M22 | A password change ends every session on the server, this phone's too: the client was thrown out at the next tap with "Session expired" (proven by a screen test: fails on the old screens, passes now) (web: W12) | Says so and signs out |
| M23 | Reports: ‹ › changed the date in the heading but left the previous day's figures under it (proven by a screen test: fails on the old screens, passes now) | A new day loads its own report |
| M24 | Reports: switching type quickly could draw one report's answer in another's view (proven by a screen test: fails on the old screens, passes now) | Latest request only |
| M25 | Office dashboard "today" compared the API's UTC date: from 00:00 to 03:00 the night's entries were left out (proven by a screen test: fails on the old screens, passes now) | Local date |
| M26 | Phone sign-in did not clear the screen cache or the home currency like the code+password sign-in (proven by a screen test: fails on the old screens, passes now) | Cleared |
| M27 | The phone's invoice PDF was headed "Sarif · Forex Bureau Services" on every invoice a bureau sent; values were not escaped (proven by a screen test: fails on the old screens, passes now) | The bureau's name, address, phone, tax ID; every value escaped; discount shows its minus |
| M28 | The expense list stopped at the latest 50 and its "total" was of those 50 (proven by a screen test: fails on the old screens, passes now) | Pages on scroll; total from the server |
| M29 | A second invoice started with the first one's client and lines (proven by a screen test: fails on the old screens, passes now) | Form reset |
| M30 | Settle profit for a Ugandan bureau sent currency KES with its USD profit amount (the home-currency chip had the value 0): always refused, and KES accounts were offered (proven by a screen test: fails on the old screens, passes now) | Home currency, default, and "no profit to settle" |
| M31 | One tap on Logout in the More menu signed out mid-shift (proven by a screen test: fails on the old screens, passes now) | Asks first |
| M32 | Alerts: "Read all" disappeared when the loaded page was read even if older pages were not (proven by a screen test: fails on the old screens, passes now) | Stays while more pages exist |
| M33 | Withdrawing float in anything but KES hid mobile-money destinations (UGX float → MTN wallet) (proven by a screen test: fails on the old screens, passes now) | Wallets listed by their own currency |
| M34 | The conversion preview showed × instead of ÷ when the counter account was a Ugandan bureau's UGX (display only) (proven by a screen test: fails on the old screens, passes now) (web: W13) | Compared with the home currency |
| M35 | A client's profile always listed KES ("KES 0.00" for a Ugandan client) (proven by a screen test: fails on the old screens, passes now) | Currencies used |

Read in full (logic; style sheets not audited): services/api/core.ts, auth.ts, clients.ts, invoices.ts; hooks/useAuth.tsx; utils/moneyflow.ts, cache.ts; components/InactivityWrapper.tsx; screens/office/TransactionsScreen.tsx, ClientsScreen.tsx, exchange/hooks/useExchangeScreenState.tsx. Read at logic-line level only (API calls, number parsing, totals): Accounts, Expenses, Reports, Invoices, Reconciliation, both dashboards, statements, alerts, analytics, profile. Not yet read: exchange sections, auth screens (Login, Otp, PhoneLogin), components/ui, utils/notifications and dates, navigation, types.

## Trusted devices (found reading the mobile sign-in) — AU4

| Id | Bug | Fix |
|---|---|---|
| AU4 | A trusted device skips the office/super-admin SMS code, but the server trusted a device id of any length. The phone app made its id with Math.random, kept it in plain storage, and fell back to the constant "unknown-device" when storage failed; the web also used Math.random. A bureau that once trusted "unknown-device" let anyone with its password skip the code (proven failing first) | The server trusts only ids of 16 to 200 characters; both apps make them from secure random bytes (the phone in the encrypted store) and send none rather than a constant; old Math.random ids on the web are replaced (one more SMS code each) |

## Web (48,815 lines) — in progress

| Id | Bug | Fix |
|---|---|---|
| W1 | Tabs share one stored sign-in, but the "one refresh at a time" guard is per tab. When two tabs hit an expired token together both spent the same refresh token; since AU2 (refresh tokens are single-use, atomically) the second was refused, and that tab cleared the stored sign-in, including the token the first tab had just saved: every tab signed out. A regression caused by AU2, proven failing first in tests/app-logic/tabs.test.js | A refused refresh first waits up to 3 s for another tab's new token |
| W2 | The idle sign-out timer ran per tab while the sign-in is shared: an office tab left in the background signed out after 3 minutes, ending the shared session and clearing the stored sign-in, so the tab in use was signed out too. Found (proven by a screen test: fails on the old screens, passes now); the timer lives in a React provider the logic harness cannot run, so NOT proven by a test | Last activity is shared between tabs |
| W3 | The exchange form's client list was the lookup's first 200 clients with no search, so client 201 onward could not be chosen; its float accounts included switched-off bank accounts and wallets | A search box that asks the server; only active accounts |
| W4 | Both apps offered switched-off expense categories, which the API now refuses (EX4) | Only active categories are offered |
| W5 | The bank statement upload split each CSV line on every comma: a quoted "1,500.00" deposit whose description had a comma was dropped, and a "25,000.00" withdrawal was read as 25 (proven failing first, a4ec68d: 0 of 7) | A real CSV splitter; amounts read with thousands separators, "(2,000.00)" and trailing "-"/"DR" as money out; parser moved to lib/statement.ts |
| W6 | Statement dates are written day first in Kenya and Uganda: "13/11/2026" was an invalid date and "05/11/2026" read as 11 May, so the date part of every match score was lost or wrong (proven failing first, 5464384) | Dates read day first (also "07-Nov-2026", "9 Nov 26", M-Pesa "2026-11-08 14:22:10") and stored as YYYY-MM-DD |
| W7 | After an exchange with a client found by search (beyond the first 200), no receipt share was offered: the share looked the client up in the page's first-200 list. "STATEMENT.CSV" was refused for its capital letters (proven by a screen test: fails on the old screens, passes now) | The modal hands over the chosen client; the extension check ignores case |
| SM1 | Statements (web; phone client and account statements): switching currency or period quickly could leave the older answer on screen, KES lines under the USD tab, or client A's statement in client B's sheet (proven by a screen test: fails on the old screens, passes now) | Only the latest request may fill the screen |
| SM2 | Client portal list (web and phone) and its month summary: same race on search and filter chips (proven by a screen test: fails on the old screens, passes now) | Same |
| SM3 | A statement PDF printed with a search or in/out filter on listed the matching lines under the whole period's totals without saying so (proven by a screen test: fails on the old screens, passes now) | The PDF says it is filtered and that totals are for the whole period |
| SM4 | Client list (web, server search per keystroke), transaction list (phone) and the exchange client search: an answer for an earlier spelling could replace the current one (proven by a screen test: fails on the old screens, passes now) | Same latest-answer rule |
| W8 | Client portal (web): "Download statement" and "Print statement" held only the page of transactions on screen, cut at 50, under a "Client Account Statement" heading (proven by a screen test: fails on the old screens, passes now) | Both fetch every transaction matching the filters on screen |
| W9 | The home currency was cached even when its first request failed (KES for good: a Ugandan bureau's figures labelled KES until reload), and an answer for the previous bureau could land after a switch (proven failing first, cbf3df2: 2 of 3; web and phone fixed) | Failed loads not cached; answers from before a sign-out/switch dropped |
| W10 | After the one-hour sign-in every super-admin screen failed ("Request failed with status 401": the 401 body was read before the status, so it never refreshed), and receipt, invoice PDF, statement, CSV and audit-log downloads failed (fetch without refresh) (proven failing first, e207042: 0 of 5) | One authorizedFetch refreshes once; super-admin checks 401 first |
| W11 | A token refresh rebuilt the stored user with id = company id and an empty phone (proven by a screen test: fails on the old screens, passes now) | Keeps what sign-in stored |
| W12 | See M22 (portal password change) (proven by a screen test: fails on the old screens, passes now) | Signs out |
| W13 | See M34 (proven by a screen test: fails on the old screens, passes now) | Home currency |
| W14 | The transaction form asks for "Transaction Date *" but never sent it: a back-dated entry was recorded today (proven by a screen test: fails on the old screens, passes now) | Sent (noon that local day); no future days offered |
| W15 | Cash accounts were listed as "Cash 0" / "Cash 1" in the transaction form (the API sends no name) (proven by a screen test: fails on the old screens, passes now) | Currency code |
| W16 | The WhatsApp confirmation was never offered for a client's UGX or EUR account (only _KES/_USD ids were recognised) (proven by a screen test: fails on the old screens, passes now) | Every currency |
| W17 | On a forex entry the confirmation gave the typed amount in the other side's currency (proven by a screen test: fails on the old screens, passes now) | The client's own amount and currency |
| W18 | Reconciliation "Create Adjustment" said "✓ Adjustment entry created" and created nothing (proven by a screen test: fails on the old screens, passes now) | Says how to clear a variance (expense / transaction); no fake success |
| W19 | "Auto Match All" (or the "a" key) marked every pending transaction matched without comparing anything or asking (proven by a screen test: fails on the old screens, passes now) | Says exactly that and asks |
| W20 | "Accept all suggestions" could match two transactions to one statement line (proven by a screen test: fails on the old screens, passes now) | Strongest pairs first, each used once |
| W21 | "Profile picture updated successfully!" kept it in memory only (proven by a screen test: fails on the old screens, passes now) | Kept on this browser per bureau, and says so |
| W22 | Generated client passwords used Math.random (proven by a screen test: fails on the old screens, passes now) | crypto.getRandomValues |
| W23 | The web refused an invoice without a client email (the API and phone take one) (proven by a screen test: fails on the old screens, passes now) | Optional |
| W24 | Reports "Date Range" (Today by default) filtered nothing (proven by a screen test: fails on the old screens, passes now); the new inDateRange is tested in app-logic | Applied, page resets |
| W25 | The transactions report PDF listed the first 50 of every transaction ever, whatever the filters (proven by a screen test: fails on the old screens, passes now) | Every row on screen |
| W26 | The transactions report's CSV exported the daily summary (proven by a screen test: fails on the old screens, passes now) | The transactions |
| W27 | CSV cells not escaped: quotes broke rows; =,+,@ opened as formulas (proven by a screen test: fails on the old screens, passes now) | Escaped |
| W28 | The web login's code check (letters only, 2-4) refused real codes whose prefix has digits ("24/7 Forex" → 2FK-…) or one letter (proven by a screen test: fails on the old screens, passes now) | Letters and digits, 1-4 |
| W29 | Expenses paid by account transfer were labelled "Credit Card" (proven by a screen test: fails on the old screens, passes now) | Correct label |
| W30 | Super-admin sign-out cleared the browser before asking the server, which then refused (no token): the refresh token stayed valid (proven by a screen test: fails on the old screens, passes now) | Server first |
| W31 | Portal statement PDF/print always showed KES and USD boxes (empty for Ugandan clients) (proven by a screen test: fails on the old screens, passes now) | Currencies held |
| W32 | The portal profile showed KES and USD boxes first for every client, a Ugandan client's UGX under "Other" (proven by a screen test: fails on the old screens, passes now) | Currencies held |
| W33 | Settings client table had KES and USD columns only (proven by a screen test: fails on the old screens, passes now) | One Balances column |
| W34 | Super-admin subscription days rounded milliseconds ("Expired 1 day ago" on the expiry day) (proven by a screen test: fails on the old screens, passes now) | Local calendar days |
| W35 | Cash-flow holdings always showed KES (even at zero) instead of the home currency (proven by a screen test: fails on the old screens, passes now) | Home currency |
| W36 | The client password dialog showed KES and USD balances only (proven by a screen test: fails on the old screens, passes now) | Every currency held |

Read in full: lib/api/core.ts, providers/AuthProvider.tsx (sign-in, refresh, idle timer, device id), components/office/StatementModal.tsx, office/reconciliation/helpers.tsx and hooks/useReconciliationState.tsx (upload and matching), exchange/parts/NewExchangeModal.tsx and hooks/useExchangeSectionState.tsx (submit and share). Every web amount input checked: all are type="number", so a browser never hands over "1,500" (M12 does not apply to the web). Query strings in every lib/api file checked: searches are encoded. Not yet read: the rest.

## Backend found from the apps (13 Nov, later round)

| Id | Bug | Fix |
|---|---|---|
| CL8 | The client portal carried no bureau name: the web statement PDF/print was headed with the CLIENT's own name (a client's sign-in stores it as companyName); phone statements and receipts said "Sarif" (proven failing first, a40a5b9) | Profile and statement carry CompanyName; both apps use it |
| I2 | An invoice's own date (web form "Invoice Date *") was dropped: every invoice was dated now (proven failing first, accfdb9) | Optional InvoiceDate (not future, not after the due date), stored at noon that local day |
| SB1 | A subscription set to expire on a date counted as expired from 03:00 that morning in Nairobi (proven failing first, 100e3ab) | Runs to the end of that local day |

## Coverage at the end of 13 Nov

- Phone (14.8k lines): every file read for logic, including services/api, hooks, utils, components (UI kit by logic lines), navigation, types, and every screen. Style blocks not audited.
- Web (49k lines): read in full: lib/api/*, lib/dates, lib/useBaseCurrency, lib/statement, lib/superadmin-api request helper, providers/AuthProvider, app/login, StatementModal, TransactionDialogs, transaction-form (hook and view), reconciliation (helpers, state, actions, effects, adjustment panel), reports hooks (state/data/effects export parts), invoices hook, expenses state hook, clients state hook, cash data hook, office-shell dashboard hook, settings hook, super-admin state hook, exchange section state and NewExchangeModal, client-portal state/data hooks. Searched by pattern only (not line by line): the remaining section/markup components (about 150 files of JSX), shadcn ui/*.
- Every API path and query parameter used by both apps cross-checked against the controllers by script (scratchpad routes.py): only unused helpers were wrong (M18).

## Web sections read line by line (13 Nov, final round)

Every file under components/*/sections and exchange/parts read in full (portal 7, banks 4, cash 6, clients 5, mpesa 5, expenses 5, exchange 13, invoices 6, reconciliation 15, reports 11, settings 7, transaction-form 3, super-admin 13), checking each label, figure, currency, sign and date against what the server does.

| Id | Bug | Fix |
|---|---|---|
| CL9 | Portal balance chart showed today's balance for all six months, other currencies from today too (proven failing first, d7b18df/33e3657) | Each month's closing balance per currency |
| W37 | Office notes field did not say the client sees the notes (web and phone) (proven by a screen test: fails on the old screens, passes now) | Says so |
| W38 | Portal "Print statement" downloads a PDF (proven by a screen test: fails on the old screens, passes now) | "Download statement" |
| W39 | Portal transaction copy said "Copied" when the clipboard refused (proven by a screen test: fails on the old screens, passes now) | Success or error |
| W40 | Portal analytics growth was green when negative (proven by a screen test: fails on the old screens, passes now) | Red |
| W41 | Bank delete: "permanently remove the account and all associated data"; the server soft-deletes only an account with no transactions (proven by a screen test: fails on the old screens, passes now) | True wording, Inactive for accounts with history |
| W42 | Mobile money agent delete: same promise (proven by a screen test: fails on the old screens, passes now) | Same |
| W43 | Client delete: "permanent", "removes transaction history"; the server refuses non-zero balances, recent or exchange history and keeps postings. Fixed KES/USD boxes in a UGX bureau (proven by a screen test: fails on the old screens, passes now) | Lists the real rules; every currency held |
| W44 | Mobile money net movement card said "Debit - Credit"; it includes the opening balance (proven by a screen test: fails on the old screens, passes now) | "Opening + money in − money out" |
| W45 | Edit agent: networks without wallet currency, networks the bureau can't hold; opening balance without currency (proven by a screen test: fails on the old screens, passes now) | Same list as Add, with currency |
| W46 | Record expense: (the currency list part was not a defect, see W57); changing currency dropped Mobile money even for an MTN UGX wallet; choosing Mobile money silently changed the currency. Expense delete promised a permanent delete (a reversal is posted) (proven by a screen test: fails on the old screens, passes now) | Allowed currencies; wallet-aware; true wording |
| W47 | Quick calculator showed the literal "{baseCode} amount" (proven by a screen test: fails on the old screens, passes now) | Template |
| W48 | New exchange and calculator promised spread x amount profit on purchases (none booked) and the wrong figure on sales (average cost) (proven by a screen test: fails on the old screens, passes now) | Server's own calculation; "None on a purchase" |
| W49 | Set rate started from the USD rate (or 130/140) whatever currency was picked: saving EUR stored USD figures; a EUR save also landed on the USD card (proven by a screen test: fails on the old screens, passes now) | Each currency's live rate, empty if none |
| W50 | Rate history mixed currencies with no currency column (proven by a screen test: fails on the old screens, passes now) | Currency column |
| W51 | Rates under 1 (UGX in a KES bureau) shown as 0.03 in the trade table, detail and history (proven by a screen test: fails on the old screens, passes now) | formatRate (4 decimals) |
| W52 | Current rate card and exchange report did not say which currency the rate quotes (proven by a screen test: fails on the old screens, passes now) | "per USD" |
| W53 | Exchange detail copy said "Copied" when the clipboard refused (proven by a screen test: fails on the old screens, passes now) | Success or error |
| W54 | Invoice duplicate turned UGX/EUR invoices into USD and dropped the tax (proven by a screen test: fails on the old screens, passes now) | Same currency and tax rate |
| W55 | Reconciliation formatCurrency printed Math.abs: a short statement showed a positive variance, an overdrawn balance as money held (proven by a screen test: fails on the old screens, passes now) | Keeps the minus |
| W56 | Reconciliation comparison bar width NaN/negative for a zero or overdrawn balance (proven by a screen test: fails on the old screens, passes now) | Guarded |
| RP1 | Reports P&L: exchange profit always 0 (trades carry "date", the filter read transactionDate/createdAt); the 7-day trend was six placeholder zeros (proven failing first, 7222582) | lib/exchangeProfit.ts, real daily figures |
| SA9 | Bureaus country filter applied to the 10 loaded rows only (proven failing first, 6f37c32: 13, want 1) | Server-side baseCurrency filter |
| W57 | Reports currency filter listed KES and EUR without asking what the bureau may hold. NOT A DEFECT today: a Kenyan bureau holds KES/USD/EUR and a Ugandan one all four, so the list was already right; found when the proof test could not be made to fail | Kept as a guard for a future home currency |
| W58 | Reports mobile money header claimed the home currency for every wallet (proven by a screen test: fails on the old screens, passes now) | "Balance" (each row shows its currency) |
| W59 | Exchange report "USD bought" counted what the bureau SOLD (and the reverse) (proven by a screen test: fails on the old screens, passes now) | "sold to clients" / "bought from clients" |
| W60 | Exchange report profit column showed "KES 0" on purchases (proven by a screen test: fails on the old screens, passes now) | Dash |
| W61 | Profit chart axis printed 0k for amounts under 1,000 (proven by a screen test: fails on the old screens, passes now) | Plain number |
| W62 | Office settings: name editable and saved though every other screen says the administrator sets it; phone editable but never saved (proven by a screen test: fails on the old screens, passes now) | Both read-only |
| W63 | Expense category delete promised a permanent wipe; the server refuses a category with expenses (proven by a screen test: fails on the old screens, passes now) | True wording |
| W64 | Super admin "Money held": a KES M-Pesa wallet at a Ugandan bureau hidden behind a dash, yet counted in Total held (proven by a screen test: fails on the old screens, passes now) | Shown |
| W65 | Super admin overview volume table dropped a currency with no trades this month (proven by a screen test: fails on the old screens, passes now) | Every currency |
| W66 | Subscription fee label hard-coded KES. NOT A DEFECT: the platform currency is KES, the screen reads the same before and after | Uses the constant |

Open, not changed: PUT /api/dashboard/settings still accepts a company Name from an office user (the web no longer sends it). Whether office users may rename their bureau is a product decision.

Coverage now: every web section/part file read line by line in addition to the hooks and lib listed above; shadcn ui/* not audited (library code).


## Proof of the fixes first made by reading (14 Nov)

Every fix that was recorded "by reading" now has a test that draws the real screen (or calls the real hook or API client) with data that shows the defect. Each test was run twice in CI: on the app as it was before the fix, where it must fail on the defect itself, and on the app as it is now, where it must pass.

| Suite | What it runs | Tests | Fail on the old app | Pass now |
|---|---|---|---|---|
| tests/screens/screens.test.js | Web screens, this round (W37-W65, SA9 web part), old app = 963935c | 35 | 35 | 35 |
| tests/screens/earlier.test.js | Web screens and hooks, earlier rounds (W2-W36, SM1-SM4), old app = 65a7e0e | 35 | 35 | 35 |
| tests/screens/phone.test.js | Phone screens, hooks and API client (M13-M35, AU5), old app = 65a7e0e | 26 | 26 | 26 |

How: tests/screens/kit.js compiles the app's own .tsx files on the fly and calls each screen section with a view-model; it reads the element tree as a user would read the page and presses buttons by calling their handlers. Components with state run on a small hook runtime. For the phone, React Native and Expo are replaced by stand-ins (phone-kit.js); the screens, hooks and API client are the app's files, unchanged. The suites run in the CI job "screens" on every push; the proof steps stay in that job.

What proving turned up:

| Id | Finding |
|---|---|
| W64b | NEW DEFECT. The W64 fix was incomplete: a bureau's currency held only as mobile money (a Ugandan bureau's KES M-Pesa wallet) had its whole row dropped from "Money held". The proof test failed on the fixed code. Fixed in holdingsRows |
| W57, W66, W46 (currency list) | Not defects: the test could not be made to fail on the old code, because the old screen was already right for both home currencies |
| AU5 | Was "[Likely], not proven on a device". Proven: without crypto.getRandomValues the old phone secret was 48 identical digits from Math.random plus the time |

Limits, stated plainly: these tests run the screens' logic and text in Node, not pixels in a browser or on a handset. Layout, fonts, colours on a real device, the SMS autofill prompt and biometric prompts are outside them.

## 18 Nov: reported by the owner

Each proven in tests/screens/latest-web.test.js and latest-phone.test.js: CI runs them on the app before the change (4556a36), where each fails on the defect, and on the app now.

| Id | Defect | Fix |
|---|---|---|
| M37 | Phone dashboard showed few transactions: it used the dashboard's 10 latest postings and drew at most 8, so on a busy day most of today's were missing (the web asks for 200 and lists all of today's) | Loads the latest 100 (the server's cap; the web asked for 200 and got 100 too), lists every one of today's, 20 at a time, heading with the count |
| M38 | Phone transactions: reaching the list's end twice while page 2 loaded fetched and showed page 2 twice | One page load at a time; no row added twice |
| W68 | Balance alerts had no web screen (the API and the phone had them) | Balance alerts tab in Edit client: list, pause, remove, add (below or above, any allowed currency); bureau-wide rules shown apart |
| W67 / M36 | Edit client could not remove an email or ID: an emptied box was sent as "no change" (web and phone) | Sent as empty, which the server clears |
| W69 | No screen could set a client inactive, though the server supports it (and signs the client out) | Active switch in Edit client, with what it does |
| W70 | Edit client: Save pressable with nothing changed; an empty name or number was sent and refused by the server with no hint on the form | Save off until something changes; required fields marked; warning that a new number unlinks the phone login |

Known limit (corrected 19 Nov: the server caps "recent" at 100, not 200 as written here first): the dashboard lists today's postings among the 100 latest, on the web and the phone. A bureau with more than 100 postings in a day sees the newest 100 there; the Transactions screen has them all.


## 19 Nov: office dashboard slow to open after the SMS code

Each proven in tests/screens/nov19-*.test.js, run in CI on the app before (108c9b0), where each fails, and now.

| Id | Cause | Fix |
|---|---|---|
| W71 | Web: the dashboard load depended on the home currency, which is reset at every sign-in. It loaded with KES, then the home currency arrived and the whole dashboard (figures, 100 postings, rates) was thrown away and loaded again. Every sign-in at a Ugandan bureau paid for two loads | The figures do not depend on it; only the extra foreign rates wait for it, in their own request |
| W72 | Web: the figures waited for the slowest of three requests (the latest postings, each with account names) | Each part is shown as it arrives |
| W73 | ~~Web: fetch the dashboard's code while the SMS code is typed~~ **Withdrawn 19 Nov.** It broke sign-in: before sign-in the middleware answers a prefetch of /office/dashboard with a redirect to /login, Next caches that, and after the code the browser stayed on "Loading your dashboard…". Caught by Full tests (browser sign-in, documents, busy-bureau sign-in); green on 108c9b0, red on fa80a93. Reverted | Reverted; no prefetch before sign-in |
| M39 | Phone: my 18 Nov change (M37) made the dashboard wait for the latest postings as well as the figures, and the sections faded in only after every request. A regression I introduced | Figures show and fade in as soon as they arrive; today's list fills in after |
| W74 | Web: "Use today's rate" after typing a rate: found while changing the load; the reload now reads the reset flag correctly | Reset before the reload |

Not changed, and probably part of what you feel on Render: each request crosses from East Africa to the server and back. The server answers the dashboard in about 25 ms in the CI measurement; the rest of the wait is the network and the device.

## 19 Nov: mobile money commission, withholding tax and float (owner's question)

Owner: "how will mobile money commission be treated in terms of debit and credit? How about floats? What else did I forget?"
Finding before the change: the word "commission" appeared nowhere in the backend, and there was no income account type (Cash, Bank, Mpesa, Client, Expense only). Commission could only be booked as a negative expense.

A new feature, not a defect fix, so there is no "before" to prove against. Its tests are acceptance tests on the current code.

| Item | What it does | Tests |
|---|---|---|
| Income and withholding-tax account types (5, 6) | Fixed accounts (`IncomeAccounts`: commission, fees, other; withholding tax). They keep no stored balance, like Expense, so **no table and no migration**. Old rows and old apps are unaffected | xUnit CommissionTests |
| Record commission (`POST /api/income/commission`) | Gross G, tax W into a wallet, bank or till: Dr destination G−W / Cr commission income G−W, and Dr withholding tax W / Cr commission income W. Income is recorded gross. Both postings commit or neither. Transaction PIN is enforced when switched on | xUnit; web I1, I2; phone I4, I5 |
| Income and float summary (`GET /api/income/summary`) | Per currency, never added across: commission gross/tax/net and fees for the period (this month by default); tax still to claim (all time); e-float (active wallets) and cash on hand now | xUnit; web I3 |
| Fee charged to a client | Generic posting: source Income (Fees), destination client → Dr client, Cr fee income | xUnit |
| Customer cash-in / cash-out | Unchanged: swaps cash for e-float, earns nothing; the total float is unchanged | xUnit |
| Reversal | Reversing the net posting and the tax posting takes the commission out of income and the wallet | xUnit |
| Labels | Web and phone show "Income" and "Withholding tax" instead of "Unknown" | — |

Known limits, stated plainly:
- Cash basis: commission is recorded when the network pays it. Accruing it at month end (a commission receivable) is not built.
- Reversing the net posting does not reverse the tax posting automatically; both must be reversed.
- Claiming the tax back (offsetting it against income tax) has no screen yet; the amount to claim is shown.
- Withholding-tax rates are not coded in; staff enter the amount from the network's statement.
- The phone records commission (long-press a wallet) but does not show the summary table yet; the web does.

**Checked on the real database (19 Nov, "are you sure?").** The xUnit tests use an in-memory database, so commission had never run on PostgreSQL. The accuracy run (Full tests) now records commission into MTN (UGX) and M-Pesa (KES), refuses an impossible tax, reverses a tax posting, and checks the MTN statement still chains: 188 passed, 0 failed. It also exposed an older defect: on a phone-width office dashboard, the "Reversed" badge sat inside the truncated account line and was cut off when the account names were long. The badge is now outside the truncated text (the design gate's cut-off check covers it).

## 20 Nov: any income, not only commission (owner: "I just wanted a way to treat other incomes")

I had built for mobile money commission; the owner wanted a general way to book other income. Corrected:

| Item | What it does | Tests |
|---|---|---|
| Income kinds | Commission, Fee income, Interest received, Rent received, Other income (fixed ids, no migration). `GET /api/income/accounts` lists them | xUnit; accuracy |
| `POST /api/income` | Any kind, into a till, bank or wallet (or charged to a client, for a fee). Gross recorded; tax withheld goes to "withholding tax recoverable"; both postings or neither; PIN when on. A client fee can't carry tax | xUnit; accuracy; web I6; phone I4, I5, I9 |
| Summary by kind | Per currency: each kind's earned / tax withheld / received, totals, tax to claim (all time). Tax is attributed to the income it was withheld from | xUnit; accuracy; web I7 |
| Transaction list filter | `GET /api/transaction?accountType=5` lists income postings only. The filter field existed but was ignored | xUnit; accuracy |
| Web **Income** page | Menu item after Expenses: date range, a card per currency, the postings with Reverse, and "Record income" with the debits and credits shown before saving | web I6–I8; design review |
| Phone | Long-press a till, bank or wallet → "Record income", choose the kind (a wallet starts on Commission) | phone I4, I5, I9 |

Known limits: the kinds are fixed (adding your own names needs a table, so a migration you'd run); the web form can't charge a fee to a client (the server can; the transaction form or the API does it); reversing an income with tax needs its tax line reversed too.

## 20 Nov (later): income accounts the bureau creates, statements, tax removed

Owner: "Leave about tax please. I want to create type of income account. There should be statements of particular income."

- **Tax removed everywhere**: no withholding-tax account type, field, posting or column (web, phone, API, tests). The fixed list of income kinds is gone too.
- **Income accounts are now the bureau's own**: new table `IncomeAccounts` (name unique per bureau ignoring case, description, switched on/off). Migration `20261120120000_IncomeAccounts` was **written by hand** (no `dotnet ef` here); CI's `has-pending-model-changes` step confirms it matches the model exactly, and the upgrade job applies it to an existing database. The owner may delete it and regenerate it himself; the result is the same table.
- An account with postings can't be deleted (switch it off; its statement stays). A switched-off account takes no new income, from the Income page or the general transaction form, but its postings can still be reversed.
- **Statement per income account** (`GET /api/income/accounts/{id}/statement`): per currency, earned before the start date, each posting (date, code, description, where it was received) with a running total, reversals in minus with the original marked, earned to the end date. Web: Income → an account → Statement (print, reverse a line).
- Mobile money page: the commission panel is now just **Float** (e-float, cash, total per currency).
- Phone: long-press a till, bank or wallet → Record income → the bureau's switched-on accounts. No statement on the phone yet.

Tests: xUnit IncomeTests (11); accuracy run on PostgreSQL (accounts, recording, refusals, reversal, statements, switch-off, delete refused, filter); web I1–I6; phone I7–I9; design review includes Income.

## 20 Nov (last): the two gaps left open, built

| Item | What it does | Tests |
|---|---|---|
| Phone **Income** screen (More → Income) | The bureau's income accounts with their totals and postings; New creates one by name; long-press switches one off/on. Tap an account for its **statement**: This month / Last month / All time, earned before, each line (date, code, where it was received) with a running total, reversals in minus and the original marked, earned to the end. **Record** from the statement: choose the till, bank or wallet, the amount; Dr that account, Cr the income account; the transaction PIN is asked when the bureau has one | phone I11–I14 |
| Web: **charge a fee to a client** | Record income → "Charge a client (a fee)": search by name/code/phone, pick the client and the currency; Dr the client (their balance goes down), Cr the income account | web I10; accuracy (charged to client B and reversed on PostgreSQL) |

## 21 Nov: remaining tests and the last two phone gaps

| Item | What it does | Tests |
|---|---|---|
| Income with the transaction PIN on (server, real PostgreSQL) | PIN off at start; super admin sets it; income without the PIN refused; a wrong PIN accepted by nothing; nothing reaches the till; right PIN → recorded once; the next income asks again; a form error hands the approval back; PIN switched back off for the later suites | requirements.mjs |
| Web Record income with the PIN on | Nothing sent until the PIN box confirms; then sent once | web I16 |
| Phone Record income with the PIN on | The PIN is asked; a wrong PIN sends nothing; the right one sends once | phone I17 |
| Phone statement: **Reverse** | On each line that isn't a reversal or already reversed: reason (and PIN when set); a till/bank/wallet line by the general reversal, a client fee through the client's statement | phone I18 |
| Phone: **charge a fee to a client** | Statement → Record → "Charge a client (a fee)": search, pick, currency; Dr client (balance down), Cr the income account | phone I19 |
| Requirements list | Income accounts and income summary added to the features that must answer with real data | requirements.mjs |

## 29 Nov: cashiers — each person their own login (backend)

Owner: "Most of the time the manager is not there … instead of sharing login credentials let each have their own credentials, so the manager will have audit to see who did that." "Super admin should see the number of cashiers … I want to charge cashier users."

Finding before the change: a bureau had exactly one office login, and that login *was* the bureau ("UserId = CompanyId"). Every posting, reversal and audit line carried the bureau's id, never a person's.

| Item | What it does | Tests |
|---|---|---|
| Cashier logins | Bureau code + the cashier's own phone + password + their own SMS code (or a device they trust). The bureau's own login is the manager, unchanged | xUnit CashierTests; Postgres code step; requirements.mjs |
| Who did it | Every posting, change and sign-in carries the cashier's id; transactions now return `createdByName`; audit names the person | xUnit; requirements.mjs |
| Manager only | Cashiers can't see/manage cashiers, open the audit, change bureau settings, delete a client or an account, or lock the rate (403) | requirements.mjs |
| Rate | A cashier may set it (the manager is often away); a move of more than 2% texts the manager; the manager can lock it | xUnit; requirements.mjs |
| Reversals and voids by a cashier | Allowed (reason, PIN when on); the manager gets an SMS with the code, amount and reason | xUnit |
| Switch off / new password | Ends the cashier's sessions at once, forgets their trusted devices and PIN approvals | xUnit; requirements.mjs |
| Seats and billing | Super admin sets the seats per bureau; the manager can't switch on more; billing figure = the most cashiers on at once in the month (seat history), so switching off before billing saves nothing | xUnit; requirements.mjs |
| Sessions | The live-session check and sign-out now match the person's own session (they matched the bureau, which would have signed every cashier out on every request) | xUnit |

Migration `20261129120000_Cashiers` written by hand (CashierSeats, IsRateLocked on Companies; StaffMembers; StaffSeatEvents); CI checks it matches the model; the upgrade job applies it (history = 5; existing bureaus start with 0 seats, rate unlocked).

### 29 Nov: cashiers — web and phone
- Web, manager: Office → "Cashiers & audit" (`components/office/staff/StaffAccount.tsx`). Shows seats in use, the month's peak (what is billed), and the rate lock. Cashiers can be added, edited, switched off/on or removed. The audit filters by person, kind and dates. Settings and Cashiers & audit are hidden from cashiers (`managerOnly` in NAV), and the sidebar says "Cashier: name". Proofs C1–C8 (`cashier-web.test.js`).
- Web, super admin: "Cashier seats" tab (`CashierSeatsView.tsx`). Per bureau: seats paid, on now, all, the peak this month and last month. Seats are set per bureau. Proof C9.
- Transaction details show "Posted by". Statement lines (`StatementLineDto.CreatedByName`) now carry it, loaded in bulk with the counterparties (xUnit `A_bank_statement_line_says_who_posted_it`). Decision: a client's own statement also shows which cashier served them, as on a receipt.
- Phone: `staffRole` is stored from every sign-in path (3 in useAuth). Under More, "Cashiers & audit" is hidden from cashiers and their subtitle says "· Cashier". Account long-press has no Delete for a cashier, and the client sheet has no delete for a cashier; the server refuses both anyway. The manager gets `StaffScreen` (seats, switch off/on, rate lock, add/edit, and the audit with a person filter). Proofs CP1–CP5 (`cashier-phone.test.js`).

### 30 Nov: manager alerts without SMS; no staff names for clients (owner's two asks)
- **No SMS for alerts (cost).** `ManagerAlerts` no longer takes `ISmsService`; xUnit `Manager_alerts_cannot_send_sms_at_all` locks that in.
  - A cashier's big rate move, reversal or void becomes an `OfficeAlert` row (new table, hand-written migration `20261130120000_OfficeAlerts`).
  - It is also sent as a push to the manager's phones (`SendToUserAsync(companyId)`, data `type=manager_alert, screen=Staff`).
  - Endpoints, manager-only: `GET /api/staff/alerts`, `GET /api/staff/alerts/unread-count`, `POST /api/staff/alerts/{id}/read`, `POST /api/staff/alerts/read-all`.
  - Tests:
    - xUnit: the three alert tests rewritten for push; `The_alerts_list_counts_unread_marks_read_and_stays_inside_the_bureau`.
    - e2e (`requirements.mjs`): the rate move is in the alerts, no SMS in the log, a cashier gets 403, read-all brings unread to 0.
    - upgrade.sh: OfficeAlerts is created empty; history = 6.
- **Web:** an Alerts panel on Cashiers & audit (mark one or all read), plus an unread badge on the menu item (checked every 60 s and again after reading). Proof C10.
- **Phone:**
  - Alerts list on Cashiers & audit (proof CP6).
  - "· N new" on the More row; a cashier's phone never asks for alerts (proof CP7).
  - Tapping the push opens Cashiers & audit (`handlePushNavigation`).
- **Staff names never reach clients.**
  - Statement lines for a client account carry no `CreatedByName` (`StatementHelper`).
  - The web dialog hides "Posted by" when kind = client (proof C11).
  - The client portal's `ClientTransactionDto` has no field for it (reflection check in xUnit `A_clients_statement_never_names_the_staff_who_posted`).
  - This corrects the 29 Nov ledger note: client statements do not show which cashier served them.

### 30 Nov: screenshot review fixes
- **Phone bottom menu** (office and client) is now solid and sits below the page, not over it. Before, it was see-through (`position: absolute`, 92% opacity, iOS blur), so the dashboard's Money in/out cards and a "Logout" behind it showed through the tab labels (Android shots 02 and 06).
- **Web action colour:** Income, Cashiers & audit and Cashier seats used green buttons and links; they now use the office blue (`blue-600`/`700`) like the rest. Green stays for money-in amounts only.
- **Phone Cashiers & audit:** text on blue buttons and chips is the theme's dark `textInverse`, as on every other blue button. It was white on light blue (≈2.7:1 contrast).
- **Screenshot walks now include the new pages:** web office `staff` and admin "Cashier seats" (`design.mjs`); Android `37-more-cashiers` (`office-screens.yaml`), which also checks that its alerts list shows.
- **Correction to my earlier review:** the phone More menu is not multicoloured on screen, and existing phone buttons already use dark text. Both "problems" were misread from the code, not seen.
- **Audit in words** (from the new Cashiers & audit screenshot): the Details column showed column names ("IsActive · UpdatedAt", "EffectiveTo · IsActive · UpdatedAt", "IsRateLocked · UpdatedAt"). It now reads "Grace Nakato · Switched off", "Replaced by a new rate", "Locked today's rate", "Cashier seats: 3", "Password changed" and "Changed WhatsApp number". Bookkeeping fields are never named. xUnit: `An_audit_change_is_told_in_words_not_column_names` (6 cases) and `A_posting_still_shows_its_code_description_and_amount`.
- **Audit noise** (from the phone Cashiers & audit screenshot):
  - Sign-ins now say how: "With SMS code" or "On a trusted device". Before, it read "Signed in: Signed in".
  - Something newly created is no longer also said to be "Switched on" or "Rate in use"; that is only said on a change.
  - The system's phone-link step reads "Client linked their phone sign-in", not "Changed Identity linked at".
  - The phone shows record names in words (Posting, Client, Mobile money…), like the web. The web adds Mobile money, Bank accounts, Cash accounts and Income accounts to its "What" filter.
  - xUnit: `Something_new_is_not_also_said_to_be_switched_on`, plus a 7th words case. Screen proof CP5 updated.
- **Audit amounts:** "amount 100000" now reads "KES 100,000.00", the same as everywhere else in Sarif. With no currency recorded it still gets commas ("1,250.50"). An exchange reads "in USD 100.00 · out UGX 365,000.00": the client gives, the bureau takes in, the same as the web's "+" line. xUnit `A_posting_still_shows_its_code_description_and_amount` (3 cases).

### 3 Dec: dependency advisories after the merge to main
- The code passed. Full tests on main (ae8ca46) failed only at the dependency gate (`tests/deep/advisories.mjs`): four high/critical advisories published after our last green run.
  - **ws** (web 8.22.2; mobile 6.2.6, 7.5.13, 8.22.2): memory DoS through unbounded automatic pong responses. Fixed in 6.2.7, 7.5.14 and 8.23.0. Each major is forced through `overrides` (mobile: `ws@^6`/`ws@^7`/`ws@^8`; web: `ws`).
  - **cross-spawn** 7.0.6: Windows batch-file command injection. Fixed in 7.1.1 and forced in both apps. In the web it is only behind eslint.
  - **tar** 7.5.22 (mobile, only via @expo/cli): fixed only in 8.0, a new major, which Expo CLI 54 doesn't accept. Reviewed in `advisories-reviewed.json`: build machine only, Expo's own template archive, not in the app.
- Lock files are regenerated on GitHub by the repo's Fix web / Fix mobile dependencies workflows; npm is not reachable from my session.

### 4 Dec: before the first Neon / Render / Vercel / EAS deploy
- **SMS sender:** `SmsService` no longer defaults the sender to "SARIFF". Africa's Talking refuses every message from a sender ID the account hasn't had approved, so with no approved ID every login code would have failed. Unset, blank or "none" now means AT's shared short code; set `AfricasTalking__SenderId` once AT approves yours. xUnit: `SmsSenderTests.Only_a_configured_sender_is_used` (7 cases).
- **Phone test build:** `eas.json` preview profile sets `API_BASE_URL=https://sariff-api-test.onrender.com`. The preview APK talks to the Neon/Render test stack; production builds keep app.json's address. `app.config.js` is evaluated on Expo's build server, so a variable set only on the laptop would not reach the build.
- **4 Dec, DOMPurify:** after PR #5 merged, one more high advisory appeared in the web: DOMPurify 3.4.17, a SAFE_FOR_TEMPLATES bypass, fixed in 3.4.18. It comes in only through jsPDF. Sarif's own code never uses SAFE_FOR_TEMPLATES, so it is not exploitable here; it is fixed anyway by forcing `dompurify` `^3.4.18` in web `overrides`.

### 5 Dec: from the first night on the test stack
- **Bug (owner): reopening the website a day later went straight in, with no sign-in.** The idle sign-out (office 3 min, client 15 min) only ran while a tab was open. On reopening, the saved sign-in was restored and the idle clock started from zero, and the refresh token is valid for 7 days. The phone app had the same gap after being closed. The last-activity time is now kept on disk (web `localStorage`; phone `AsyncStorage`, written at most every 5 s and at once on going to the background). At start, a saved sign-in older than the role's idle limit, or with no recorded activity, is ended on the server and the sign-in page shown. Startup stays on "loading" until that sign-out finishes (5 s at most), so a new sign-in can't race it. Proofs C12 (web, `lib/session.ts`) and CP8 (phone, `utils/lastActive.ts`).
- **Pop-ups (owner): no rounded corners; depth from a shadow.** `A11yManager.boxOf` finds each pop-up's visible box and marks it `data-dialog-box` as soon as it appears, before paint, so nothing flashes round first. `globals.css` makes it square with a layered shadow; its header and footer lose their own rounding. It covers every `fixed inset-0` pop-up without editing ~40 components. Full-width layers (pages, drawers) are left alone.
- **Dashboard (owner): the navy "Everything in" card and the black Total row looked heavy.** Both are light now: a white card like the rest, a blue currency label for accent, amber notices on light amber; the Total row is light grey with a heavy top rule and bold figures (`theme.totalRow`). The Invoices page's navy summary tile is unchanged.
- **Phone sign-in for a client of two bureaus:** already built (`PhoneLogin`: SMS once, then "+ Link another bureau", then pick a bureau; fingerprint on a trusted phone). It is hidden until `Features__ClientIdentity=true` on the server.

### 6 Dec: every pop-up, one look (owner: "DO ALL 3")
- **One question pop-up** (`lib/confirm.ts` + `components/ConfirmHost.tsx`, mounted once in the layout). It replaces the browser's own grey `confirm()` box in all 6 places: invoice delete, reconciliation "mark all matched", client phone-login unlink, balance-alert remove, linked-bureau remove, and sign out everywhere. Cancel takes focus first, so Enter on an unread question deletes nothing; Escape and the backdrop answer No. Without a host (tests, pages outside the layout) it falls back to `window.confirm`, so a question is never skipped.
- **Cashier Remove and Switch off now ask first.** They used to act on one click. Proofs C13 (answering No sends nothing) and C14 (Cancel = No, the red button = Yes).
- **One header style.** `A11yManager.headerOf` marks each pop-up's coloured banner (blue, navy, green, gradient) `data-dialog-header`, and `globals.css` draws it white with a slate title, a thin rule, quiet grey close button and light-blue icon tiles; decorative patterns are hidden and coloured box borders removed. The statement's navy band, which carries the balances, opts out (`data-keep-header`).
- **The screenshot run now photographs the delete questions too** (`design.mjs` `discoverConfirms` and `destroyAndLook`). On each page, and inside each pop-up, it presses each kind of Delete / Remove / Void / Reverse / Switch off / Unlink / Suspend button, photographs the question, and answers Cancel. It reports any button answered by the browser's own box, or that sent a change without asking.
- **From the first confirm walk** (7c3c1b6): 32 delete/remove/void/reverse questions photographed, on desktop and phone; 0 browser boxes, 0 acting without asking. Two problems found and fixed:
  - **Pale text on the new white headers** (`text-blue-50` and similar, 12 places) failed contrast. Every pale text colour in a header now turns slate-600, and see-through chips get dark text.
  - **The client portal's transaction-details and alert-details pop-ups** had the backdrop and the box side by side, so the shared pop-up handling never applied: no Escape, Tab escaped, round corners. The box now sits inside its backdrop, and the alert pop-up is a labelled dialog.
  - The walk now only counts real buttons with short labels, not clickable transaction rows whose text starts with "VOID REVERSAL".
- **Second walk** (b35be13): 29 questions photographed; 0 browser boxes, 0 acting without asking; Tab and Escape now pass in all 112 pop-ups. One contrast failure was left: the see-through-chip CSS rule also caught a *solid* red badge, which a class name can't distinguish. It is replaced by `A11yManager.fixHeaderContrast`: after a header is restyled, it measures each text's real colour against the background actually behind it, and where it reads below 4.5:1 it uses slate or white, whichever is clearer.
- **Third walk** (9ec8f1f): design gate 17/17, 0 failing accessibility rules, 29 questions photographed. The screenshots still showed one bug the rules can't see: **New Transaction lost its title**, because its header fades colour over 0.3 s (`transition-all`). The contrast check measured mid-fade, saw green, set white text, and the header finished white. Fixed: restyled headers never fade (`transition: none`), and the contrast check clears its own earlier choice and measures again on every pass.
- Also from the third walk's screenshots: **Company Information and Create New Invoice kept their blue banner.** Their boxes have a 4 px border, so the banner is 8 px narrower than the box and missed the 4 px tolerance. `headerOf` now measures inside the parent's own border.

### 6 Dec: the sign-in page was styled as a pop-up (owner: "WHAT DID YOU DO WITH MY BEAUTIFUL DESIGN")
- **Cause:** the sign-in page is a full-screen `fixed inset-0` layer, like a pop-up's backdrop, so `boxOf` took its form for a pop-up box. The form got square corners, the pop-up shadow and no border: the bare card in the owner's screenshot.
- **Fix:** `isOverlay`. Only a layer that dims the page (a see-through background, a see-through backdrop child, or a blur) counts as a pop-up. The sign-in page's solid background excludes it.
- **Why no check caught it:** the design gate checked pop-ups, never that ordinary pages stayed untouched. New 18th gate check: no ordinary page (sign-in, dashboard, lists — every screen the walk visits) carries `data-dialog-box` or `data-dialog-header`.
- **The new check found more (first run):** 13 phone screens (admin and client) had the slide-out menu marked as a pop-up box. Its see-through backdrop passed the "dims the page" test even while faded out, and the dark menu's top bar was given the white pop-up header.
  - Fix: a backdrop at opacity under 0.05 doesn't count (the menu is closed).
  - Fix: a layer whose direct child is an `<aside>` is a side drawer, never a pop-up box.
  - Sign-in screens passed on that run.

### 7 Dec: one tap, one entry (owner: "when I click deposit or withdraw button multiple times it posts same transactions multiple times")
The owner's dashboard showed eleven identical USD 10,000 client deposits, all at 19:54, posted on a slow network.

**Cause.** The server already refuses a repeated `Idempotency-Key`, but two client-side gaps let the taps through:
1. Deposit/withdraw (web and phone) and exchange (web and phone) asked "is a PIN needed?" before locking the button. On a slow network every tap during that check started its own post. The lock was React state, which updates a render late, so fast taps passed it anyway.
2. Each form renewed its key the moment the first post succeeded. A tap still waiting therefore went out with a brand-new key, and the server recorded it as a new entry.

**Fix.**
- API layer (`web/lib/api/core.ts`, `sariff-mobile/src/services/api/core.ts`): a write identical to one still awaiting its answer (same method, path and body) shares that answer instead of being sent again. This covers all 49 web write calls. A real repeat only happens after the first has answered, so it is never blocked.
- The four money forms: a ref lock taken at the first tap, before the PIN check, and released when the post finishes. The key now lives until the form is opened again, so a late identical tap replays the first result. The phone exchange post is now wrapped, so a network error no longer leaves the button spinning.
- The server's PIN enforcement is unchanged (it was already enforced server-side).

**Tests.** `double-post-web.test.js` DP1–DP4 and `double-post-phone.test.js` DPP1–DPP3. Proof: every test must fail on 70f5b26.

### 7 Dec: client, bank and M-Pesa filter tabs (owner: "could you improve the design of the circle part")
The three big separate buttons wrapped onto three lines on a phone. They are replaced by one shared `FilterTabs` segmented control:
- one row on a phone; the selected tab is a white chip on a grey track;
- counts are coloured by meaning: green for credit, red for owing;
- `role=tablist` with `aria-selected`.

Used on Clients, Bank accounts and M-Pesa agents.
- **Follow-up from the first screenshot run:** on a 390 px phone the tabs read "With cr…" and "With de…". On a phone they now show short labels (Credit / Debit / Balance), and each tab sizes to its text (`flex-auto`). Wide screens keep the full labels.

### 16 Dec: profit and loss, worked out by the server (owner: "how is profit and loss calculated … how should it work?", then "Go")
**What was wrong.** The P&L was put together in the browser:
- this calendar month only;
- income was the month's exchange profit alone, so postings to the bureau's income accounts (commission, fees, rent) never reached it, and "Other income" was always 0;
- expenses were found by an `EXP-` reference prefix;
- every amount was converted at today's rate, so past months moved;
- currencies without a rate were dropped silently;
- there was no revaluation of stock held.

The per-trade profit itself (average cost, booked on sales) was already right.

**Now.** `GET /api/report/profit-loss?from&to` (bureau-local days, both included; default this month), from `ProfitLossService`.
- **Realised exchange profit** per foreign currency. A void takes the profit back on the day of the void, dated by its `VOID-` float movement.
- **Other income:** postings that credit an income account. **Expenses:** postings that debit an expense category. The direction comes from the posting rule: the source takes the posting's type and the destination takes the opposite. Reversals are their own dated rows, so they land in the period they happen.
- Every foreign amount is converted at the **mid rate in force when it was posted**, taken from the rate history (`EffectiveFrom`). Before a currency's first rate, the first rate is used, with a note. A currency that has never had a rate is left out, also with a note.
- **Operating profit** = revenue − expenses: what may be settled.
- **Revaluation** = the change in unrealised gain on the float's foreign stock over the period:
  - at the **official rate** for the day when the manager entered one (new `OfficialRates`, `PUT /api/report/official-rates`, manager only, 0 removes it), else the bureau's closing mid (buy + sell) / 2;
  - positions at any day come from the new `PositionSnapshots`: `AppDbContext.SaveChangesAsync` records the day's closing units and cost whenever `ExchangeFloat` or `ExchangeFloatBalance` changes;
  - the migration seeds today's float as yesterday's close;
  - when the opening position isn't on record, the revaluation is shown as the closing position only and is not added to profit.
- **Check:** the float's stored unsettled profit must equal profit on completed trades less settlements. A gap is a red warning not to settle (the old buy-side double count is exactly such a gap).
- **Trend:** operating profit per day, or per month for periods over 62 days, feeding the existing chart.

**Web.**
- The report's date range drives the period; "Last month" was added.
- A new `ProfitLossStatement` shows the lines, totals, revaluation table, check, notes and the manager's official-rate entry.
- The summary cards are relabelled (Total revenue, Operating profit).
- The PDF prints the full statement.
- The old browser table (`ProfitLossTable`) is removed.

**Not done (said to the owner).**
- The full net-worth reconciliation. Cross-currency client postings (USD in, KES credited at the bureau's rate) earn a spread that no part of Sarif books as profit; that needs its own line first.
- Flagging sales beyond stock on hand. Those units are costed at that day's buy rate and are not marked on the trade.
- The phone app has no P&L screen.

**Tests.**
- .NET `ProfitLossTests`: the worked example (profit 1,000; 1,500 USD at 130; mid 131.5; unrealised 2,250; total 3,250), official rate, income, expenses and reversal, client money excluded, period filter, void, the check, month trend, Uganda.
- Screens `profit-loss-web.test.js` PL1–PL5, proven to fail on 0e4dd53.
- **Found by the design walk on the first P&L screenshot:** `svg-img-alt` (serious). The "Profit by Category" pie slices are unlabelled `role=img` paths. The drawing is now `aria-hidden`, and the same figures are given to screen readers as a hidden list. The upgrade test also needed updating for the 7th migration, and now checks that the existing float's USD 1,500 / UGX 5,400,000 is recorded as yesterday's closing position.
- **Seen on the phone screenshot:**
  - The statement's amounts were cut off: its 320 px minimum width is more than a 390 px phone leaves inside the page and card padding. The table now has no minimum width, amounts never wrap, and labels indent less on a phone.
  - "5 entrys" now reads "5 entries".
  - PL3 checks both.

### 16 Dec (second step): the spread on cross-currency postings, and the P&L for managers only (owner: "Go")
- **Spread.** A posting with a different currency on each side (a client credited USD 100 for KES 13,300 in cash) earns, or gives away, the gap between the counter rate and mid. Nothing in Sarif booked it.
  - Now each such posting is valued side by side at the mid in force when posted: a debit adds to the bureau's worth, a credit takes away. The difference is a revenue line per currency pair ("KES/USD postings").
  - Same-currency postings cancel to zero. Exchange legs, float transfers and settlements are single-account postings, so they never appear.
  - Postings with an income or expense account are left to those lines.
  - A reversal is the opposite posting, so it takes the spread back on its own day.
- **Managers only.** `GET /api/report/profit-loss` now requires `ManagerOnly`. The web hides the Profit & Loss card from cashiers and never asks for it (it used to pop an error).
- **Bug found on the way:** the P&L card read "+{baseCode} 355,308.2" (a missing `$` in the template). Visible in the owner's own screenshots.
- **Older server:** the web treats a missing spread as none, so the page survives the minutes between the Vercel and Render deploys.
- **Tests.**
  - .NET: the spread (KES 13,300 for USD 100 at mid 131 = 200; same-currency 0; reversal back to 0); exchange and settlement never counted as spread; the controller policy.
  - Screens PL6–PL8, proven to fail on cefe8b9.
- **Net-worth reconciliation: still not built, and why.** Foreign money held outside the exchange float (USD in tills and banks, client USD balances) has no cost basis, and moving USD from the float to a till takes it out of cost tracking. A reconciliation needs one valuation rule for all foreign balances first. The owner is asked to choose.

### 16 Dec (third step): every foreign balance revalued at mid, and the net-worth check (owner: "choose the appropriate one")
- **Choice:** revalue every foreign balance at mid, the same as the float. It is the only choice under which a net-worth check can close, and it shows the bureau's real exposure (client USD balances offset till USD).
- **Net worth** at a day's end = float home money + float stock + cash, bank and mobile-money balances − what clients are owed, each foreign amount at that day's valuation rate (official, else closing mid). Balances at a past day = today's balance less every later posting, which handles back-dated entries. An account exists from its creation or its earliest entry, whichever is first.
- **What must explain its change:**
  - operating profit;
  - float revaluation, now including the gain carried in or out with stock moved other than by trading;
  - the new "other foreign balances" revaluation (drift since each amount was posted);
  - opening balances of accounts, clients and the float set up in the period.
- **Not explained** above KES 1 is a red warning. It names client-account exchanges when the period has any, since they move both the client's balances and the float.
- **Ledger note:** a cash, bank or mobile-money balance that differs from its last posting is reported as changed without a posting.
- **Needs** the float's opening position, so like revaluation it is available from the day after daily positions began.
- **Tests.**
  - .NET: the worked example (closing 1,003,250 = 1,000,000 opening + 1,000 + 2,250); a day of income, expenses and client money (closing 222,000); a cross-currency posting and its reversal; a USD withdrawal from the float (carried gain 750); and a client-account exchange (checks whether the books double-count it).
  - Screens: PL9.
- **Defect found by the check (first CI run): client-account exchanges count the bureau's currency twice.** Example: Amina deposits USD 100 (USD till), then converts it to KES 12,900 in her account at 129 (mid 130). The real gain is the KES 100 spread. But the exchange also puts USD 100 into the float's stock and takes KES 12,900 out of the float, with no money moving there. The USD is then on the books in the till and in the float, and net worth rises by 200. The check flags exactly 100. The test `Net_worth_check_flags_the_double_count_in_client_account_exchanges` pins this until the owner chooses a fix. All other net-worth cases close to 0.

### 16 Dec (fourth step): client-account exchanges no longer touch the float (owner: "Ok" to option A)
- **Rule now:** an exchange inside a client's account converts what the bureau owes them, with no money crossing the counter. The float does not move, and the profit is the spread against mid at that moment: what the client gives up, less what they get, both at (buy + sell) / 2. Cash exchanges are unchanged.
- **Voids** reverse the float only for an exchange that moved it: a cash exchange, or an uncorrected one from before the fix. Client legs are always reversed.
- **Correction** `POST /api/admin/maintenance/account-exchanges` (preview; `?apply=true` writes), plus a super-admin System page card with Preview, then Apply behind the confirm pop-up. For every completed client-account exchange that moved its float and has no `FIX-` movement:
  - undo the float movement as a void would, recorded as two `FIX-<code>` Adjustment movements;
  - re-book the profit as the spread against the mid in force on the trade day, with the stored unsettled profit adjusted by the difference;
  - warn when a float balance would go below zero.
  The client's balances and statement are untouched.
- **Net-worth check:**
  - float cost from trades counts only trades that moved the float;
  - `FIX-` movements are a "Corrections to earlier records" line;
  - the red message names uncorrected client-account exchanges and points to the correction.
- **Tests updated with the reason written in.**
  - Selling beyond stock from an account: profit 50, the spread against mid 129, was 100 against the float.
  - The profit report round trip: the walk-in's dollars now come from funded float stock; total 150.
  - The accuracy suite: client A's conversion and its void leave the float unchanged.
- **New tests.**
  - .NET: conversion and void with the net-worth check clean; an old-style exchange flagged (difference 100), previewed (nothing written), corrected (check clean, nothing left), then voided without touching the float.
  - Screens: X1–X3, proven to fail on 553eeb8.
- **Found by the first CI run:** a void of a client-account exchange no longer writes `VOID-` float movements, so the P&L, which dated voids by those movements, missed it and kept its profit. Voids are now also dated by the client reversal lines (`REV-EXC-<code>`), taking the earlier date when both exist. One older test still expected the float to move on a client conversion; it is updated with the reason.

### 17 Dec: money guards (audit of 16 Dec at 0915d3d; owner: "your decision on 1 is right", "Yes" to credit clients)
- **Owner's decisions.** Settling profit and changing the large-transaction limit are the manager's. A cashier may still withdraw from the float, and the manager gets an alert for every withdrawal. A client may go below zero only if the manager has marked them as allowed credit (new `Users.AllowCredit`, off for everyone).
- **Migration `MoneyGuards`** (8th):
  - `Users.AllowCredit`, default false.
  - `ExchangeTransactions.ProfitInFloat`, default true for existing rows, because that is how they were booked.
  - The upgrade test checks both defaults and 8 history entries.
- **Fixed**, with the audit's number for each:
  - **H1:** a till's opening balance is manager-only, with the PIN. A cashier can't open a till, bank account, wallet or client with a balance.
  - **H2:** a client-account void is refused when the client no longer holds what they received, unless they are a credit client.
  - **H3:** a two-currency posting must be within 10% of the bureau's mid rates. A rate is skipped when no rate is set.
  - **H4:** a cashier's custom rate on a trade is refused while the rate is locked.
  - **H5:** a custom buy rate can't be above the bureau's sell rate, nor a sell rate below its buy rate.
  - **H6:** bank and wallet debit/credit totals count a single-account posting once.
  - **M1:** setting a client's password, or changing their phone, is manager-only.
  - **M2:** a client-account exchange's profit no longer enters the float's settleable profit, and its void takes nothing out of it. The super admin's correction now also removes that profit from floats that took it between 16 Dec and this fix. It does this once, and reports it in a new "Unsettled profit removed" column. The P&L profit check counts only profit that went into the float.
  - **M3:** settling profit and changing alert thresholds are manager-only.
  - **M4:** a float purchase rate is refused to a cashier while the rate is locked.
  - **M5:** deleting an expense needs a reason (`?reason=`) and the PIN, and alerts the manager.
  - **M8:** balance-alert rules (create, toggle, delete) are manager-only.
  - **M13:** the daily float sheet counts cash trades only, so opening + in − out = closing.
  - **M14:** a deleted expense's posting is marked Matched, with the reversal stamped as TransactionService does.
  - **M15:** the general posting screen refuses expense and income accounts. The Income and Expense services pass `ledgerAccounts: true`.
  - **M16:** postings and reversals refuse to take a client below zero unless they are allowed credit.
- **New manager alerts** for a cashier's actions:
  - a float withdrawal;
  - a custom trade rate, a float purchase rate or a two-currency posting more than 2% off the board or mid;
  - an expense deletion.
- **Screens:**
  - Cashiers aren't offered Settle Profit, till Edit/Delete, opening balances, a client's password reset, alert rules, or credit. A client's phone is read-only for them.
  - The manager gets an "Allow credit" switch on the web and on the phone.
  - Expense deletion asks for a reason, then the PIN, on the web and on the phone.
- **Tests.**
  - .NET MG1–MG11. Each reproduces the audit's case and fails at 0915d3d.
  - e2e requirements: a cashier is refused (403) for the till balance, settle profit, thresholds, client password, phone and credit, alert rules, and a bank account opened with a balance; nothing changed afterwards. Also: the manager toggles credit; a float withdrawal by a cashier alerts the manager; a custom rate while locked is refused; an expense deletion without a reason is refused.
  - Screens MGW1–MGW6 and MGP1, proven to fail on 0915d3d.
- **Older tests updated, with the reason written in.**
  - Expense postings in posting-logic tests now pass `ledgerAccounts: true`, as the Expenses service does.
  - Payouts to clients in four tests now come from a balance the client holds.
  - The two P&L tests expect the float's unsettled profit to stay 0 on client-account exchanges.
- **Not done in this step** (audit groups 2–4): speed (H7–H9, M17–M22), design (H10, H11, M0, M23–M27), and security hardening (M9 except opening balances, M10–M12, the lows). M6 (cashiers see the exchange profit figures) is only partly done: the Settle Profit buttons are hidden.

### 18 Dec: speed (audit group 2: H7–H9, M17–M22; owner: "Go")
- **H7 (till statement):**
  - The web till page opens on this month and asks the server for those dates, newest 1,000 lines per till. A note says how many older lines the period holds.
  - The phone's till, bank and wallet statements open on this month, newest 300 lines, with a This month / All time switch.
  - Statements take `?take=N` and return `TotalLines`. Opening, totals and closing still cover the whole period.
  - New index: (CompanyId, SourceAccountType, Currency, TransactionDate).
  - The perf test proved "this month" alone wasn't enough: a busy month was 6,000 lines and 882 KB. That's why `take` exists.
- **H8 (reconciliation):** counts per account come from two grouped queries. A float transfer is counted once.
- **H9 (web reports):** transactions and exchanges are fetched for the picked dates, filtered by the server, 500 a page. Before, they were fetched all-time, 200 a page, and filtered in the browser. The cards now total the picked period, not all time.
- **M17 (P&L):** loads only postings and float movements from the period's start. Everything before is summed per account and currency by the database (change and first date). The last-posting check is one indexed lookup per till, bank or wallet.
- **M18 (codes):** posting, exchange and expense codes skip the "highest code this year" sort once their counter row exists.
- **M19 (client portal):**
  - The ledger is built from a start date, with earlier postings summed by the database.
  - The list builds only down to its page's oldest line, and the dashboard only its last 10.
  - The receipt, statement, CSV and analytics are built from their own dates.
  - Profile totals are summed by the database.
- **M20 (dashboard):** the currencies in use come from one indexed "is there any?" per currency, not two DISTINCTs over the ledger. New indexes: (CompanyId, Currency), and (CompanyId, CounterCurrency) where it is not null.
- **M21 (super admin):** new indexes on Transactions.TransactionDate and AuditLogs.CreatedAt.
- **M22 (client pickers):** the web and phone posting forms load the first 50 clients. Typing at least 2 characters asks the server, and matches join the list already loaded.
- **Migration `SpeedIndexes` (9th):** indexes only. The upgrade test checks all 5 indexes and 9 history entries.
- **Tests:**
  - .NET SP1–SP5 compare every number with the whole-history result, worked out by hand.
  - Screens SPW1–SPW3 and SPP1 are proven to fail on 16bb9c1.
  - The perf test times the new requests: this-month till statement (newest 1,000), report page of 500, monthly P&L, currencies, portal page 20, and client search.

### 18 Dec: trial balance (owner: "In and out must be equal when everything is posted correctly. The difference must be zero." then "ok do that")
- **Endpoint:** `GET /api/report/trial-balance`, managers only. Built by `TrialBalanceService`. Everything is summed by the database in grouped queries; nothing is loaded posting by posting.
- **Per currency:** each account's debits and credits. Accounts are the tills, banks, mobile money, the exchange float, clients (one line), income, expenses, opening balances, and currency conversion.
  - Total debits − total credits = difference, which must be 0.
  - Each kept balance is compared with its opening plus its postings. "Not explained" must be 0.
- **Where the books keep only one side:**
  - A `FLOAT-TXN` posting's other side is "Float fundings and withdrawals". The float movement of the same funding, withdrawal or settlement meets it there. It may be in another currency: the first e2e run showed USD 10 bought for UGX 36,400, which the first version of this check wrongly called a float mismatch.
  - An `EXC-` posting inside a client account balances through currency conversion.
  - A two-currency posting balances each currency through currency conversion.
  - The float's own lines come from all of its movements. The float's opening is what it held before its first movement.
  - A one-sided posting with any other reference has no other side, so it shows as a difference.
- **Web:** a Trial balance section under the P&L, with a green "Balanced" line or a red list of problems. Each currency gets a table with a "Not explained" column and a Difference total.
- **Tests:**
  - .NET TB1: every kind of entry, posted correctly, gives difference 0 in KES and USD, and every account matches. The entries are deposits and withdrawals, a transfer, a two-currency conversion, an expense and its deletion, a float funding, cash trades both ways, a client-account exchange, a profit settlement, and a reversal.
  - .NET TB2: a till changed without a posting is named, with "not explained" −700.
  - .NET TB3: a one-sided posting gives a KES difference of 2,500.
  - .NET TB4: two sides that disagree give a difference of 100.
  - e2e accuracy: the trial balance over everything the suite posts has difference 0 in every currency and no problems.
  - e2e requirements: a cashier is refused (403).
  - Screens TBW1–TBW2, proven to fail on c457a3c.

### 18 Dec: phone P&L and trial balance (owner: "Profit and loss, trial balance should be implemented for mobile app also")
- **Calls:** `getProfitLossStatement(from, to)` → `/api/report/profit-loss`, and `getTrialBalance()` → `/api/report/trial-balance`. The same server figures the web shows; the phone works nothing out itself. The old `getProfitLoss` (exchange-only report) is left for its existing callers.
- **Screen `ProfitLossScreen`:** More → Profit & loss, managers only (cashiers don't see it, and the server refuses them anyway).
  - Ranges: Today, This month (default), Last month, This year, in bureau-local dates. Only the latest request may fill the screen.
  - Statement: exchange profit, currency spread, other income, total revenue, expenses, operating profit, revaluation, profit including revaluation.
  - Net worth check with "Not explained", the profit check, notes.
  - Trial balance (all time): green "Balanced" or red "Not balanced" with the problems; each currency shows debits, credits and Difference, and opens to its accounts with any "Not explained" amount highlighted.
  - 44 px touch targets, header role, alert role on red status.
- **Tests:** screens PLP1–PLP4 (URLs, menu for manager vs cashier, statement and red trial balance rendered, Today asks one day, last month's first and last day), proven to fail on dec2257.

### 18 Dec: audit group 3, design (owner: "Go")
- **H10 (web invoices):** Create Invoice is disabled with a spinner while it saves, and a second press before the screen re-renders is ignored. The network already merged identical writes, but the second press still showed a second "created" message.
- **H11 (phone lists):** Transactions, Invoices, Clients, Expenses, and the client's Statement and Alerts now say "Couldn't load …" with Try again when the first page fails. Before, they said "No transactions". Shared `LoadFailed` in the UI kit.
- **M23 (web):** Delete on banks, mobile money and the client pop-up is shown to managers only, as the phone does. The server already refused cashiers (403). The till was already done.
- **M24 (web):** a shared `AmountInput` takes digits and one point only, with no decimals for UGX and 2 for the others. It is a text box, so the mouse wheel does nothing. Used in the posting form and the exchange, fund, withdraw, settle, calculator and day-close boxes. The remaining number boxes (rates, opening balances, counts) ignore "e" and "+", and lose focus on the wheel instead of changing. A minus is still allowed, since some balances are negative.
- **M25 (phone):** day-close variances and history use `formatSigned`, for example "+KES 1,500.00" and "-UGX 1,500,000". Before, they showed "-1500000.00".
- **M26:**
  - Web crash screens say "This page hit a problem…" with a reference, and no longer show the exception.
  - The phone's 15 caught-error toasts say "Something went wrong. Please try again." and log the detail (`utils/errors.ts`).
  - A network failure reads "Couldn't reach Sarif…". For a write it adds: check the list before trying again.
- **M27 (phone):**
  - `textMuted` changed from #4B5468 (2.3:1) to #8A94AB (5.7:1).
  - Dark-on-dark text colours on 18 screens were moved to the theme's light equivalents. Every text colour on the screens is now at least 4.5:1.
  - The invoice PDF's colours stay as they are, because they print on a white page.
- **M0 (both apps):** one money format, `formatMoney`: the code first, then the number, with cents for every currency except UGX. Examples: "KES 1,500.00", "UGX 2,400,000", "USD 7,750.00", "-KES 300.00".
  - The web's `formatCurrency` ("Ksh", "US$", "USh") and the portal's copy now use it.
  - The phone's "$", "USh" and "€" became the codes.
  - KES now shows cents everywhere. Before, some web screens rounded KES to whole shillings, so a KES 0.40 difference read as "KES 0".
- **Tests:** screens DW1–DW5 and DP1–DP6, proven to fail on dec2257.

### 19 Dec: trial balance rebuilt (fix list of 18 Dec, TB1–TB7, plus N10, L14, L23, L24)
The first version could say Balanced over a wrong float, a funding with one side, or an exchange missing a leg. Its "opening balances" and "currency conversion" lines absorbed them.
- **TB1:** the float starts at 0. A float whose balance its movements don't make is "not explained". Before, its opening was worked out from today's balance, so a wrong float always fitted.
- **TB2:** every funding, withdrawal and settlement is matched to its bank or till posting.
  - New ones are matched by id: the new `FloatMovements.TransactionId` column. The purchase rate is kept in `FloatMovements.Rate`, so the bank side must equal Amount × Rate.
  - Ones from before 19 Dec are matched by account, side and time (within 10 s). Their rate can't be checked, and the check says so.
  - Missing, deleted or different sides are listed, and so are float postings with no movement.
- **TB3:** `GET /api/report/trial-balance?asOf=YYYY-MM-DD` gives the balances at the end of that day, Nairobi time.
  - Postings are filtered by TransactionDate, float movements by MovementDate, and openings by when the account was opened.
  - A future day is refused.
  - The checks against what accounts hold run on today's trial balance only.
- **TB4:** a home-currency trial balance at the valuation rate. Net assets are set against opening balances, exchange profit, currency spread, other income, expenses, revaluation and corrections. These come from the P&L for the books' whole life, with "Not explained" as the balancing line.
  - **N10:** the P&L's net-worth check now treats a float opened inside the period as opening at 0, so it is no longer "Not available" for a bureau's first month.
- **TB5:** every completed or voided exchange's float legs are summed by the database, including VOID- and FIX- movements, and set against its own amounts.
  - A cash exchange must take in what was given and pay out what was received.
  - A void, or a client-account exchange, must net to 0.
  - Client-account exchanges from before 16 Dec that still move the float are named together, with "run the correction".
- **TB6:** each line is one closing balance, debit or credit. Clients are split into "in credit" and "overdrawn", with counts.
- **TB7:** everything is read in one repeatable-read transaction.
- **L14:** index (CompanyId, Reference) on FloatMovements, plus one on TransactionId. This is migration 10, `TrialBalanceLinks`: nullable columns and indexes only.
- **L23:** two tills of one currency are told apart by their code.
- **L24:** a posting to a client id that isn't this bureau's shows as an unknown account.
- **Web:**
  - A day picker, the checks (passed, failed, not run), the home-currency table, and a CSV download (part of TB8; it isn't its own tab yet).
  - Clients in credit and overdrawn shown with counts.
- **Phone:** the checks and the home-currency total are shown. The trial balance is at the end of the picked range, so Last month shows the end of last month.
- **Tests:**
  - Backend: TB5–TB11, covering the float tamper, a funding short and then deleted, a purchase-rate funding with old-style pairing, as-of, a missing exchange leg, the client split, and the home total tying to the P&L's exchange profit.
  - e2e on Postgres: every check passes on the seeded books; three database tampers (float +5,000, a funding's bank side −10,000, an exchange's pay-out leg lost) each turn it Not balanced, and it is balanced again once they are put back.
  - Screens: TBW3–TBW6 and PTB1–PTB3, proven to fail on 88867c9. The upgrade test expects 10 migrations.

### 19 Dec: rate guards (stress test S1; fix list N5, N1, N2, M6, M7, M9)
- **S1:** a board-rate change of more than 10% from the current rate is refused to a cashier ("needs the manager"). The manager gets it back with `confirmRequired`, and it goes through once they confirm (`confirmLargeMove`). A first rate has nothing to compare with.
  - Both rate endpoints are covered (`/api/exchange/rate` and `/api/exchangerate`).
  - Web and phone: pressing Set again with the same rate confirms.
  - With the board protected, the ±10% custom-rate check on trades is measured against a sane rate again.
- **N5:** a float purchase rate must be within 10% of the board's mid for that currency, and there must be a board rate to check against.
- **N1:** a two-currency posting with no rate for one of its currencies is refused ("Set today's rate for EUR first"). Before, the check was skipped.
- **N2:** while the manager has locked the rate, a cashier's two-currency posting may be at most 2% off. Otherwise the 10% typo guard applies.
- **M6:** `/api/exchange/reports/profit` is manager-only. The float's profit figures on the exchange screens are left alone: hiding profit from cashiers everywhere is a separate decision.
- **M7:** a cashier's first rate for a currency now alerts the manager.
- **M9:** recording an expense, or changing an expense's amount, takes the transaction PIN when the bureau has one, on the server, the web and the phone.
- **Tests:**
  - Backend: RG1–RG4.
  - e2e (requirements.mjs): a cashier's typo is refused, the manager confirms, a purchase rate 99% off is refused, a cashier gets 403 on the profit report, and an expense needs the PIN.
  - Screens: RGW1, RGW2 and RGP1, proven to fail on bf12e0b.

### 19 Dec: day close and openings (stress test S3–S6)
- **S4:** a closed day is closed (`DayLock`). Trades, voids, float fundings, withdrawals and settlements, postings, posting deletes and expenses dated into a closed day are refused: "Today was closed at 17:42: its float was counted… The manager can reopen the day."
  - New `POST /api/exchange/daily/reopen` (manager only). It clears the closing counts and variances and keeps a note of when the day was closed, when it was reopened and what had been counted.
  - Web and phone: a manager sees "Reopen day" on a closed day; a cashier doesn't.
- **S5:** the day sheet carries `transfers`: per currency, what went into or out of the float other than by trades (fundings, withdrawals, settlements, corrections; a void and its trade cancel out). Opening + trades in − trades out + transfers in − transfers out = closing. Shown on web and phone.
- **S6:** a recorded opening count is compared with the float as the day began (`openingKesVariance`, `openingUsdVariance`). A mismatch is in the response message, shown on the sheet, and sent to the manager when a cashier counted it.
- **S3:** a till's opening balance can't change once the till has postings, because the change rewrote every balance since it opened and the P&L took it as unposted profit or loss. The difference must be posted. Before the first posting it can still be set.
- **Tests:**
  - Backend: DC1–DC4.
  - e2e (accuracy.mjs): a trade after the close is refused, the manager reopens, the sheet adds up, and trades go through again.
  - Screens: DCW1, DCW2 and DCP1–DCP3, proven to fail on bf12e0b.
- **Not covered:** other-currency rows (UGX, EUR…) have no opening variance yet, and editing a bank's or wallet's opening was already refused.

### 19 Dec: stress test S7–S9
- **S7:** a posting, exchange, void, float funding, withdrawal or settlement refused by a balance clash ("Balance was modified by another operation. Please retry.") is retried by the server, up to 4 times with a short random pause (`ConflictRetry`). Each refused attempt had already rolled back and cleared what it tracked, so a retry starts clean. Inside a caller's own database transaction there is no retry. After 4 clashes the message is plain: "The account was busy with other postings at the same moment; tried 4 times. Please try again."
- **S8:** the idempotency record keeps a hash of the request (body and query) after a `#` in its Path, so no schema change was needed. The same key with a different body is refused (422 "used with different details… send it as a new request") instead of replaying the first answer. Records from before have no hash and keep the old behaviour until they expire after a day.
- **S9:** with no Idempotency-Key, an identical posting by the same person within 10 seconds is refused (409) with the first one's code. The apps always send a key, so they never meet this.
- **Tests:**
  - Backend: the S7 retry and its limit, the S9 repeat check, and S8 on Postgres.
  - e2e (requirements.mjs): 21 deposits into one till at once all go through and the till rises by exactly 21,000; S8's 422; S9's 409.

### 20 Dec: sign-in tokens (audit L4, L5, L6, L8)
- **L4:** every access token carries its session (`session_id`). A request needs that session alive, so signing out one device ends that device's token at once while the person's other devices stay signed in. Tokens from before carry no session id and keep the old check (any live session of the person) until they expire. The per-session answers are cached 30 s like before. Every place that signs a person out (switching a cashier off, a password change) clears that person's per-session answers too, so the refusal still comes on the next request.
- **L5:** a refresh keeps its sign-in's family (`FamilyId`, `FamilyStartedAt`). A session ends after 7 idle days, and the family ends 30 days after the sign-in however often it was refreshed ("You signed in 30 days ago…").
  - A refresh token that was already swapped (`RotatedAt`) and is sent again more than 30 seconds later is treated as a stolen copy. Every live session of its family is ended, and the user is told why.
  - Within the 30 seconds (two tabs refreshing at once) it is just refused. A signed-out token is just refused. Sessions from before get a family starting at their own CreatedAt on their first refresh.
- **L6:** a lock from wrong passwords is waived for the account's own trusted device (super admin, manager, cashier); the password is still checked. Someone who knows the code and phone can no longer lock the manager out of their counter PC. They still lock themselves out, and a stored hash doesn't count as the device.
- **L8:** "Sign out everywhere" on the phone login records `ClientIdentities.SignedOutAt`. A phone-login token issued before it (every token now carries `issued_ms`) is refused at once instead of living out its 15 minutes.
- **Migration:** `20261220120000_SessionFamilies` (hand-written): three nullable columns and an index on UserSessions, one nullable column on ClientIdentities. Nothing is rewritten. upgrade.sh expects 12 entries.
- **Tests:**
  - Backend: TokenLifecycleTests (L4 ×2, L5 ×5, L6 ×2, L8 ×3).
  - e2e (security.mjs): one device's sign-out ends only its token; reuse after the grace moment ends the family.
  - e2e (e2e.mjs): Sign out everywhere stops the phone-login token and its bureau session.
- **Not done: L7.** The web keeps tokens in localStorage and a readable cookie. The real fix is an httpOnly cookie set by the API, but the web (vercel.app) and the API (onrender.com) are different sites, and browsers drop such cookies across sites. It needs the web and the API on one domain first (see the vercel.app DNS gap). The content policy still limits what a script could do.

### 20 Dec: back-dated postings (audit L9)
- A back-dated posting or expense that takes money out of a till, bank account or wallet is checked against the balance on every day since its date, not only today's (`BackdatedBalance`). Example: a withdrawal dated 10 Dec when the money arrived on 15 Dec used to pass, because the cash was there today, and the statement then read negative from 10 to 15 Dec. It is now refused with the day and the amount held then: "Dated 10 Dec 2026, this takes the till below zero: on 10 Dec 2026 it held only KES 0.00…". Exactly zero is allowed.
- Dates are days, so the posting counts at the end of its bureau-local day: money that came in later that same day counts for it. A posting dated today gets today's check only. Money coming in and client accounts are not affected (clients keep their credit-limit rule).
- Opening-balance edits, the other half of L9, were already closed by S3 (a till's opening is fixed once it has postings). Bank and wallet openings can't be edited.
- Reversals are dated today, so they are covered by the ordinary check.
- **Tests:** BackdatedBalanceTests (6): a refusal before the money arrived; fine when the money was there; a later dip refused though today has enough; money in and today's postings not held up; back-dated expenses; the lowest-point walk.

### 20 Dec: rate precision (audit L10)
- Rates are stored to 6 decimals. A negotiated (custom) rate typed with more was used in full to work out the amount and saved rounded, so rate × amount on the receipt missed the amount paid. Example: USD 100,000 at 128.1234567 paid KES 12,812,345.67, while the receipt said 128.123457, which gives 12,812,345.70. Every rate (custom, and today's buy/sell rates when set) is now rounded to the 6 stored decimals before it is used (`RatePrecision`).
- The screens also cut rates to 2 decimals (4 under 1), so 128.123457 showed as 128.12: off by KES 345 on that trade. Web (`formatRate`, the Exchange report) and phone (`fmtRate`) now show every stored decimal a rate has, never fewer than before (129.50, 0.0346 unchanged).
- **Tests:**
  - Backend: RatePrecisionTests (custom buy, custom sell, today's rate, the rounding rule).
  - Screens: rate-display RD1–RD2 on web and on phone, proven to fail on bdda33b.

### 21 Dec: query speed (audit L11, L12, L13)
- **L11:** the bank, wallet and till lists worked out totals one account at a time: two queries per account, and for wallets a home-currency read each. Now:
  - Bank and wallet lists use one grouped totals query for the whole list.
  - Tills use `CashTotalsByCurrencyAsync`: two grouped queries for every currency at once, the same rules as `CashTotalsAsync`. The cash summary uses it too.
  - Each row still equals the single-account view.
- **L12:** expense stats, the profit report, the large-exchange (CBK) report and a client's exchange history no longer load the whole history:
  - Expense totals and this month's totals are summed per currency in the database.
  - The profit report reads only date, profit and its currency.
  - The large-exchange threshold is applied in the database.
  - Client history sums its totals in the database and loads only the 20 latest rows.
- **L13:** searches ran `lower(col)` through `strpos`, which no index can serve, so every search read the whole table. Now:
  - Transactions, exchanges and clients search with `lower(col) LIKE '%term%'` (`SearchText`): the term is trimmed, lower-cased, capped at 100 characters, and %, _ and \ are taken literally.
  - Migration `20261221120000_SearchIndexes` adds pg_trgm and 8 trigram GIN indexes (transaction code, reference and description; exchange code and client name; client name, code and phone). If the database user can't create the extension, the migration still completes and search works without the index. No model change.
  - upgrade.sh expects 13 migrations and the 8 indexes, and checks that Postgres can use the description index for a search.
- **Tests:** QuerySpeedPostgresTests, run against real Postgres with a command counter:
  - The bank list costs the same number of queries for 8 accounts as for 2.
  - The wallet and till lists run in a fixed number of queries.
  - Expense stats don't load whole rows; large exchanges are picked and client totals summed in SQL.
  - Search is a LIKE (never strpos), finds any case, and treats % literally.
  - The pattern rules have their own cases.

### 22 Dec: phone pop-ups and colours (audit L14, L15 part, L17)
- **L14:** already closed on 17 Dec. The TrialBalanceLinks migration added the (CompanyId, Reference) index on FloatMovements that a void's lookups use. Nothing new was needed. (L18 was closed on 19 Dec.)
- **L17:** the bureau-PIN pop-up was built three times (Clients, Transactions, Exchange). Now:
  - One shared `components/PinSheet` is used by all three. Android back, a tap outside and Cancel all close it.
  - The Transactions copy keeps its "don't know the PIN" reset link.
  - The accent is the theme's azure (`colors.primary`). Two of the copies used an indigo (#4F46E5 / #A5B4FC) that isn't in the theme.
  - The balance-alerts and float-history pop-ups now close with Android back too. Every pop-up on the phone now does.
- **L15 (part):** 159 colours written by hand that are exactly a theme colour now use the theme token (e.g. '#FF6B81' → `colors.danger`). Nothing looks different; a theme change now reaches them. A guard test fails if a screen writes one of the theme's colours by hand again.
  - **Not done:** about 450 hand-written colours that are not theme colours (e.g. #059669, #DC2626, #3B82F6, white text) and the 22 font sizes. Moving those changes how screens look, so it waits for the owner's call.
- **Tests:** screens pin-sheet-phone PS1–PS4, proven to fail on b72fbbe:
  - PS1: every pop-up closes with Android back.
  - PS2: one PIN pop-up.
  - PS3: back, Cancel, the message and the error.
  - PS4: no theme colour written by hand.
- **Package advisory (22 Dec):** plist (CVE-2026-124078, CVE-2026-148718, published Nov–Dec 2026) started failing the dependency check. It comes in only through Expo's build tools (@expo/config-plugins → xcode → simple-plist), which edit the app's own iOS project files on the build machine; it isn't in the installed app. The fix exists only in plist 5.x, and simple-plist requires ^3.0.5. It is recorded as reviewed in advisories-reviewed.json, like tar and image-size. Revisit when Expo moves off simple-plist.

### 22 Dec: dead web parts and very large files (audit L16 part, L19)
- **L16 (part):** the 45 UI components under web/components/ui that no page reached (shadcn leftovers: button, dialog, sheet, sidebar…) are deleted. Nothing on screen changes; the app never used them.
  - **Not done:** merging the 51 hand-built pop-ups and the 39 blue buttons. The buttons come in 29 different size and weight variants, and even the two shared ModalWrapper copies differ in width, so merging them changes how screens look. It waits for the owner's design call.
  - **Not done:** the ~40 packages only those parts imported (Radix, cmdk, embla…) stay in package.json for now. Removing them needs a fresh lockfile, which this workspace can't fetch. Do it with `npm uninstall` on a machine with network.
- **L19:** no source file is over 800 lines now. Every split is a pure move:
  - AuthService.cs (1,027) → AuthService.cs plus AuthService.Sessions.cs (refresh, sign-out, devices, codes, tokens).
  - ExchangeService.Trades.cs (816) → Trades plus ExchangeService.Corrections.cs (the two super-admin corrections).
  - OfficeDashboardScreen.tsx (822) → the screen plus OfficeDashboardScreen.styles.ts.
  - useReportsEffects.tsx (825) → the hook plus reportExport.tsx (the PDF/CSV export).
  - superadmin-api.ts (808) → the calls plus superadmin-types.ts, re-exported so imports don't change.
- **Tests:** screens unused-web, proven to fail on 48149bd:
  - UW1: every file under components/ is reached from a page.
  - UW2: no .ts, .tsx or .cs file over 800 lines in web, phone or backend.
  - The existing report-export and dashboard screen tests cover the moved code.

### 22 Dec: stress test, high findings (F1, F2)
- **F1:** a cashier could date a posting or an expense 40 days back or 20 hours ahead; both saved with no alert, so a closed month's P&L and float sheet could change afterwards. Now (`EntryDate`):
  - Nobody dates an entry after today (bureau time). The old 24-hour margin let tomorrow in.
  - A cashier enters today only: "Cashiers enter today's money only. Ask the manager to enter one dated 10 Nov 2026."
  - The manager may still back-date, as before.
  - A closed day stays refused for everyone (DayLock). The stress test's 40-days-back case got through because that day had never been closed.
  - Applies to postings and expenses. A cashier is a StaffMember of the bureau; the manager is the bureau's own login.
- **F2:** wrong transaction PINs were counted on the bureau's row, so one cashier's six wrong PINs locked the other cashiers and the manager out of money for 15 minutes. Mombasa lost most of the stress run to it (916 refused checks). Now:
  - Each cashier counts on their own row (`StaffMembers.PinFailedAttempts`, `PinFailuresSince`; migration `20261222120000_CashierPinCounts`). The manager keeps the bureau's counter.
  - A correct PIN resets only that person's count. The try is still taken in one statement before the PIN is compared.
  - When a cashier is locked, the manager gets an alert ("Grace Nakato is locked out of the PIN… you and the other cashiers can keep working").
- **Tests:** StressDec22Tests (F1 ×3, F2 ×3), plus StressDec22PostgresTests: 20 parallel guesses by one cashier get exactly 5 tries, and the bureau's count stays 0. upgrade.sh expects 14 migrations.

### 22 Dec: stress test, medium findings (F3–F7) and the owner's decisions
- **F3:** a trade keyed while the manager closed the day could save after the close: the sheet said 0 trades and the books held 1. Now every float-moving action (trade, void, funding, withdrawal, settlement) and the close take the ExchangeFloats row (`FOR UPDATE`) inside their transaction, and the trades then re-check whether today is closed. A trade either lands before the close and is counted, or waits and is refused. The opening count takes the float first too, in the same order as the close (float, then the day's sheet). The deep audit's API fuzzing caught the opening and the close deadlocking under the first version (a 503).
- **F4:** the float-sheet history (`/api/exchange/daily/summaries`) now carries each day's transfers (fundings, banking, settlements), read in one query for the range. A closed day counts what moved before its close. Before, 21 of 30 Nairobi days showed money appearing or vanishing.
- **F5:** a bank account, wallet or till that still holds money can't be deleted. The message names the balance. Before, an opening balance with no postings let it go, and it vanished from every list while the trial balance kept it.
- **F6:** three silent cashier actions now reach the manager:
  - A large trade (over the CBK limit).
  - A close whose count doesn't match ("KES short by 5,000.00").
  - Rate steps that add up: each change is compared with the rate the day began on, and the manager is told once, on the step that crosses 2% (three 1.9% steps used to send nothing).
- **F7:** marking an invoice Paid records no money in SARIFF. The web and the phone now say so before and after marking ("It doesn't record any money: record it under Income too"). Posting a receipt from the invoice would need a choice of how invoice income is booked (Income or the client's account), so it waits for the owner.
- **Decision 1 (owner):** any credit a cashier gives reaches the manager, under the limit too ("Amina now owes the bureau… KES 3,000.00 (limit KES 100,000.00)"). `ITransactionService.LastCreditGiven` holds it for the request. Past the limit, the existing approval alert stands.
- **Decision 2 (owner):** deleting an expense is manager-only (`ManagerOnly` on `DELETE /api/expense/{id}`). The delete buttons are hidden from cashiers on web and phone.
- **Decision 3:** a third home country waits (cost); not started.
- **Decision 4:** sign-in codes stay at 10 an hour, which keeps SMS cost down.
- **Tests:**
  - StressDec22MediumTests: F4, F5, F6 ×3, decisions 1–2.
  - StressDec22RacePostgresTests: 16 trades keyed during the close all count on the sheet or are refused; opening, close and trades together (18 at once) never deadlock.
  - requirements.mjs: a cashier's expense delete is refused (403); the manager's still needs a reason.

### 22 Dec: stress test, server findings (F8, F9)
- **F8, statements:** a statement pop-up on the web asked for every line the account ever had (7.9 MB for a till at four years of data). Now:
  - It asks for the newest 500 and says "Showing the newest 500 of N lines" with **Show all**. The totals, the opening and closing balance and the arithmetic check still cover the whole period. The money-in and money-out tiles say "Whole period" instead of counting the loaded lines.
  - The PDF and print fetch every line first, so a printed statement is complete.
  - The client statement endpoint takes `take` like the till, bank and wallet ones. The phone's client sheet asks for the 30 lines it shows.
- **F8, trial balance:** it already sums postings in the database. The API log now says where its time goes, and the performance run times it alone and 20 at once. At 6,000 postings: 99 ms median (balances 16 ms, fundings 2, exchange legs 3, home currency 39); 20 at once all back in 0.6 s. The home-currency check (a P&L over the books' whole life) is the part that grows with the years. Making it flat needs month-end snapshots, a separate job left for the owner's call.
- **F9, memory:** the image (Dockerfile) and docker-compose set `DOTNET_GCHeapHardLimit=0x18000000` (a 384 MB heap) and `DOTNET_gcServer=0`. The stress test measured 333 MB, 125 calls a second, 0 errors. Either can be overridden in the host's environment.
- **Tests:**
  - statement-paging.test.js (SP1–SP4: newest 500, Show all, the PDF holds every line, the phone sheet asks for 30), failing on the app before (8e02636).
  - StressDec22SpeedTests: a client statement's newest 2 lines with whole-period totals; the endpoint takes `take`.
  - The performance run now starts the API under the memory cap and fails if it peaks over 512 MB (measured: 347 MB peak through the whole run, browser screens included). It also checks that the image and compose ship the cap.

### 22 Dec: stress test, low findings (F10–F18)
- **F10:** voiding a buy took the units out at today's average cost, not what that buy paid: UGX 5,000 of cost vanished on a USD 100 void. Now `RemoveForeignAtCost` takes out exactly that buy's cost (the void and the client-account correction).
- **F11:** UGX is kept in whole shillings. An amount with cents is refused with the whole number to use ("Enter 10,000, not 10,000.37"). A trade's paid-out side is rounded to its currency (UGX 36,537, not 36,536.50). `CurrencyInfo.Decimals` and `Round`; `ValidationHelper.ValidateAmount(amount, currency, …)` on postings, expenses, income, trades, float moves, and the opening balances of tills, banks and clients.
- **F12:** one entry's limit is per currency: UGX 99,999,999,999 (about USD 27 million); others stay at 999,999,999.99.
- **F13:** when the code counter fell behind the codes in use, the next postings failed with "Failed to create transaction". Now a clash on the code brings the counter up to the highest code in use, and the posting is tried again.
- **F14:** a busy account is tried 5 times (was 4), with a slightly longer random wait.
- **F15:** invoice address 500 characters, notes and terms 2,000, item descriptions 500. Reconciliation notes 2,000. A balance-alert threshold can be at most the currency's limit either way, in its decimals. The float's alert thresholds (low balance, large trade) can be at most one entry's limit. A threshold of 0 stays allowed ("below 0" = owes anything). The stress test's "reconciliation dated 1900" has no date field to check; nothing changed there.
- **F16:** names may hold brackets and commas ("Kamau (Jnr)", "Okello, Peter"). Digits and symbols are still refused.
- **F17:** the PIN switch says on or off (`?enabled=true|false`), so a double press can't flip it back. Setting a PIN already switched it on; the test checks that too. Without `enabled` it still flips, for an older screen.
- **F18:** a balance alert that doesn't exist answers 404 on toggle and delete; marking a manager alert read that isn't the bureau's answers 404.
- **Tests:** StressDec22LowTests (F10, F11 ×2, F12, F14, F15, F16, F17, F18).

### 23 Dec: stress test of main 452dbc2 (findings only, nothing fixed here)
- New suite `SARIFF-Backend/tests/stress` with its own workflow ("Stress test": runs when those scripts change, or by hand). Five parts: a 30-day month in three bureaus against an independent ledger; the 22 Dec findings again plus new attacks and races; roles, isolation and hostile input over all 215 routes; 45 sessions then four years of data under the memory cap; New Year's Eve with the API's clock faked through midnight. It reports findings and does not fail the build.
- Open findings, worst first:
  - **S1 (critical, a regression from F3 in #27):** a void reads the trade's status before it waits for the float lock, so two voids at once both go through (17 of 20 tries).
  - **S2 (high):** the web and phone send a two-currency amount unrounded (`convertAmount`), and the server refuses it.
  - **S3:** two expenses from one till at once: one fails (no lock, no retry).
  - **S4:** a void of an earlier day's trade leaves that day's float sheet not adding up (`TransfersOf` drops every `VOID-` move).
  - **S5:** trade and expense codes don't heal when their counter falls behind (F13 covered postings only).
  - **S6, S7:** UGX rule gaps (old cap still run on trades, float purchase, wallet opening, calculator, invoice totals), and balances with old cents can't be emptied.
  - **S8–S11 (low):** heavy four-year reports 20 at once run out of memory; cost lost when a buy is voided after its stock was sold; same-phone clients and several active rates under simultaneous requests; two 400s that should be 404, and a 50,000-character device token stored.

### 23 Dec: S1 to S11 fixed (same branch, PR #30)
- **S1** a void reads the trade again once it holds the float lock. **S3** expenses lock the paying account and retry; a double delete refunds once. **S5** trade, expense and posting codes heal when a counter falls behind. **S10** the same client, bank, wallet or rate sent at once exists once (`OnlyOne`, no migration). Tests: `StressDec23PostgresTests`.
- **S2** web and phone round a converted amount to the currency's decimals (`two-currency-amount.test.js`, which fails on 452dbc2).
- **S4** a void of an earlier day's trade shows on that day's float sheet. **S6** the UGX rule and cap also cover trades, float purchases, wallet opening, calculator and invoice totals. **S7** old cents may be paid out only when that empties the account. **S9** what stays after a voided buy keeps the average cost if the buy's own cost would put it more than 25% off.
- **S8** the database matches trades to their float legs in one pass; the P&L no longer loads trades' legs; statements load only the lines asked for; three heavy reports run at a time, the rest wait up to 50 s, then get a 503. `S8_The_trial_balance_still_catches_every_kind_of_wrong_float_leg` tampers with six trades six ways and expects all six listed.
- **S11** 404 for a missing reversal or void; device tokens have a length limit.
- Stress run 51378707500 on e7318b8: month 25 hold, attack 48, walls 18, New Year 11, load 10; one finding left. Four years of data: trial balance 2.9 s → 1.0 s, nothing fails with 20 at once, memory peak 580 MB.
- **Still open (S8, low):** 20 at once of the four-year trial balance took 10.4 s, and of a till statement with every line (34 MB each) 11.1 s, against the suite's 10 s mark. Month-end snapshots would fix the first; not built.

## 24 Dec: the API moved from .NET 8 to .NET 10
.NET 8 stopped getting security fixes on 10 Nov 2026. .NET 10.0.16 is supported until Nov 2028. No migration.
- **Packages:** EF Core 10.0.16, PostgreSQL provider 10.0.4, IdentityModel 8.22.0, Swashbuckle 10.0.1. Two pulled-in packages with High advisories are pinned to patched versions (`Microsoft.Bcl.Cryptography` 10.0.16, `Microsoft.OpenApi` 2.13.0). Old pins that .NET 10 makes needless are gone.
- **Balance guard:** the PostgreSQL package removed `UseXminAsConcurrencyToken`. `RowGuard` maps the same column the same way on the same 7 tables. `RowGuardTests` checks all 7 and that a save over somebody else's balance is refused; `has-pending-model-changes` finds none.
- **Long replies:** .NET 10 writes JSON in 4 KB pieces and the fast compression levels finish a block per piece. The four-year till statement took 1.3 s (0.6 to 1.0 s on .NET 8) and 10 MB with Brotli. `WholeReplyMiddleware` gathers 64 KB blocks: 0.7 s and 4 MB. (A first try that only skipped flushes changed nothing and was replaced.) The deep audit then caught it logging an error when the reader leaves mid-reply; fixed, with a test.
- **Database connections:** Npgsql 10 tries Kerberos on each new connection and the image has no Kerberos library. Turned off.
- **CI now starts the production image** (it only built it before): Production mode, empty database, /health, not root, time zone data, memory cap, clean log.
- Stress run 51599534742 on e5f1a12: month 25 hold, New Year 11, attack 48, walls 18, no findings there. Load: 0 server errors.
- **Still open (low):** 20 at once of the four-year trial balance (12.6 s) and full till statement (16.3 s) pass the 10 s mark, as on .NET 8 (15.0 s and 14.9 s on 9b166d9). Memory peaked at 632 MB in the four-year test, about 45 MB more than on .NET 8; 357 MB under normal load.

## 1 Jan 2027: new phone icon
- One mark everywhere on the phone: an S made of two exchange arrows (`assets/source/icon.svg`). Icon, Android adaptive icon (picture background and a themed version), splash and favicon.
- The notification icon was the full-colour app icon, which Android draws as a plain white square. It is now a white mark on clear.
- `node-forge` 1.7.0 (GHSA-w73w-hhm4-q25p, fixed from 1.4.4). Build tool only; it turned the Full tests red on main after #31.
- `ws` (6.2.8, 7.5.15, 8.23.4) and `js-yaml` (3.15.3, 4.3.3) moved to patched versions: GHSA-rx28-c24h-x234, GHSA-w7p6-25gg-jppr, GHSA-2xrw-5p2q-h55j, published 30 Dec. Same major versions.
