# TradingPropPnL

.NET 8 WPF / MVVM proprietary trading simulation and financial systems reference implementation. **Simulation only. Not a certified or production trading, accounting or regulatory system.** The source is supplied as-is; compilation and tests were not run in the authoring environment (no .NET SDK or Windows). No live credentials or order routes are supplied.

<img width="1416" height="912" alt="image" src="https://github.com/user-attachments/assets/b64b9188-858b-4439-80b9-935024c992c8" />

## Quick start (Windows 10/11)

Install the .NET 8 SDK and optionally Visual Studio 2022 with the .NET desktop development workload. Extract the entire archive and open `TradingPropPnL.sln`, select the WPF project and press F5. Or in PowerShell from the solution folder:

```powershell
dotnet restore TradingPropPnL.sln
dotnet test TradingPropPnL.Tests/TradingPropPnL.Tests.csproj
dotnet run --project TradingPropPnL/TradingPropPnL.csproj
```

`run.ps1` performs these steps. No Docker or external feed is required by default. Local SQLite journal: `%LOCALAPPDATA%\TradingPropPnL\journal.db`. Use a new isolated demo database for each independent run if desired; don't delete an accounting record in a real environment. Five loopback TCP listeners choose free ports. The simulator starts immediately and produces executions about every second. Simulation price marks continue for halted strategies. Four strategy IDs are displayed, with Euronext split into Paris and Amsterdam. The Eurex contract identifier is deliberately fictional; multiplier is 10 EUR/point. CHF is fixed at 1.06 EUR/CHF for reproducibility, not a live quote.

## UI language / Sprache

Use the Deutsch (DE) / English (EN) selector in the top-right corner of the dashboard. The interface updates immediately, without restarting the application or its execution feeds. German is the default for a new installation. The chosen language is stored in `%LOCALAPPDATA%\TradingPropPnL\language.txt` (plain text `de` or `en`); if the file cannot be saved, the current session still works.

The window title, metrics, column headers, command labels, risk-state display and journal-type display are localized via `TradingPropPnL/Localization/LocalizationService.cs`. Raw execution identifiers, diagnostic messages, journal descriptions and the DATEV export retain their original text. Currency/date formatting remains `de-DE` in both modes. The selection is display-only; it does not change any financial, accounting, or risk logic.

Manual WPF verification: start the app, switch DE → EN → DE while simulated fills arrive, check all labels and risk/journal status cells, then restart and verify the saved language. Verify that journal numbering continues and numeric values remain German-formatted. These runtime checks require Windows and have not been executed in the authoring environment.

## Projects

- `TradingPropPnL.Core/Models`: executions, lots, positions, journal events and accounts.
- `TradingPropPnL.Core/Services`: FIFO, FX, accounting rules, risk state, FIX simulator/feeds, export.
- `TradingPropPnL.Data/Data`: EF Core model, journal persistence, trigger creation.
- `TradingPropPnL/ViewModels`: CommunityToolkit.Mvvm source-generated properties/commands.
- `TradingPropPnL/Services`: single-writer runtime, bounded channel, risk evaluation and cancellation broadcasts.
- `TradingPropPnL.Tests`: xUnit tests, including SQLite trigger tests.

## Database options

Local SQLite is default. PostgreSQL and SQL Server use EF Core 8 with the same journal model. Start only the database you need. These are local development credentials; do not expose ports or use these passwords in production.

```powershell
docker compose up -d postgres
$env:TRADING_DB_PROVIDER = 'postgres'
$env:TRADING_DB_CONNECTION = 'Host=localhost;Port=5432;Database=tradingprop;Username=tradingapp;Password=LocalDemoOnly_123!'
dotnet run --project TradingPropPnL/TradingPropPnL.csproj
```

```powershell
docker compose up -d sqlserver
# Wait for SQL Server to be ready (check docker compose logs sqlserver).
$env:TRADING_DB_PROVIDER = 'sqlserver'
$env:TRADING_DB_CONNECTION = 'Server=localhost,1433;Database=TradingProp;User Id=sa;Password=LocalDemoOnly_123!;TrustServerCertificate=True;Encrypt=True'
dotnet run --project TradingPropPnL/TradingPropPnL.csproj
```

Return to SQLite: `Remove-Item Env:TRADING_DB_PROVIDER, Env:TRADING_DB_CONNECTION -ErrorAction SilentlyContinue`.

Schema and triggers are bootstrapped using `EnsureCreated` and provider-specific SQL. PostgreSQL uses BEFORE UPDATE/DELETE/TRUNCATE triggers, SQL Server INSTEAD OF UPDATE/DELETE (no BEFORE triggers in T-SQL) and AFTER INSERT sequence check; SQLite uses BEFORE triggers. For actual deployment, use versioned migrations, separate provisioning and application identities, prohibit DDL/TRUNCATE for writers, and validate backup/recovery. Run one application writer per database; conflicting concurrent writes fail rather than retry silently. Journal stores whole immutable source events and paired transfers as JSON; no normalized account line table or database-level JSON balancing constraint. A single transaction assigns document number and inserts event. Risk and zero-value events receive numbers but produce no DATEV rows. Original execution timestamps are retained; number order is ingestion order, not exchange event-time order. Late and conflicting executions require external reconciliation. Do not change chart mappings in an existing journal without a formal migration.

## Financial model

All money, rates, quantities and multipliers use decimal. FIFO is per strategy + instrument and in arrival order. Equity acquisition and disposal use rounded EUR cash amounts with proportional cent allocation and residual relief. Execution fees/rebates are expensed separately in the demo; an advisor may require acquisition-related costs capitalized. A short records a separate illustrative liability, not negative long inventory. FX conversion includes equity acquisition FX in historical cost and exit FX in proceeds; no separate FX cash subledger or settlement-account revaluation. Futures use price difference × contracts × multiplier × exit/current FX; opening futures does not book full notional. Daily variation margin, initial margin, exchange-specific settlement, corporate actions, taxes, accruals and settlement reconciliation are not implemented. A future opening with no fees has a source document but no nonzero accounting transfer. Desk PnL excludes valuation postings to avoid double counting. PnL and inventory are cumulative over the database history; intraday risk uses a session baseline. Independent simulated marks are in memory, not persisted; fill price is fallback at replay.

### Accounting policy and HGB

`DeskNet = Realized + Unrealized - NetFees`. `Prudent = Realized + min(0, Unrealized) - NetFees`, calculated per strategy/instrument, then summed. This is a conservative desk metric, not statutory profit. For one-click long equity valuation, target write-down = max(0, historical FIFO cost minus current EUR market value). Post only the difference to previous write-down; recovery is capped by historical cost. On subsequent fills, previous valuation is unwound before the trade; this is a simplified demo policy, not period-close accounting. Short liabilities and futures are not booked by HGB valuation button; their loss treatment requires separate policy. No period locks, closing-price snapshots, financial statement or tax reconciliation. Multi-position valuation is sequential, not all-or-nothing. The simulator uses live marks, not verified period-end market prices.

`TradingPropPnL/accounts.json` is a configurable **illustrative** chart with the requested 1500/6895 numbers. These are not verified standard SKR04 designations; in standard charts 1500 may denote holdings in affiliated companies and 1510 other securities. Ask your Steuerberater to approve a chart and replace the mappings before any accounting import. HGB §253(4) applies to eligible current assets; §340e and applicable institute-specific rules may override the generic policy. FIFO for internal PnL is not automatically tax inventory methodology. The clearing account is a demo EUR cash/settlement proxy.

| Event | Debit | Credit |
|---|---|---|
| Long purchase | Inventory | Clearing |
| Long sale (cost) | Clearing | Inventory |
| Realized gain | Clearing | Gain |
| Realized loss | Loss | Clearing |
| Open short | Clearing | Short liability |
| Cover short (basis) | Short liability | Clearing |
| Fee | Fee expense | Clearing |
| Rebate | Clearing | Rebate income |
| Long write-down | Write-down expense | Inventory |
| Recovery | Inventory | Recovery income |

A transfer is a positive EUR debit/credit pair. A journal contains multiple pairs. Storno swaps each debit and credit and links the original document. Click **Test booking + STORNO** for a zero-net demonstration. Reversal of execution journals is deliberately blocked: real trade busts/corrections require a matched economic reversal and reprocessing of downstream lots; generic GL reversal alone would corrupt inventory. No automatic fill correction workflow is supplied.

## Risk and connectivity

Demo limits are €1,500 peak-to-trough drawdown or €250,000 gross exposure per strategy. Utilization = max(drawdown/limit, exposure/limit). Gross exposure uses absolute open notional, with multipliers, not margin or VaR. 80% warning, 100% latch. A risk breach blocks new simulated fills for that strategy and issues FIX 35=q / 530=7 across all five sockets. Existing in-flight fills must still be recorded. Simulated 35=r is visible in the log; it is not a live order confirmation. A real type 7 cancel can affect unrelated strategies sharing a session; isolation or firm-wide halt and full reconciliation are needed before production reset. Other simulated strategies continue after a strategy halt. Select a risk row and click **Risk officer reset (demo)** only after utilization falls below 100%. There is no authentication or independent approval. Kill/reset events survive restart; HWM/session baseline do not (baseline resets to current reconstructed PnL at restart and Berlin midnight). Alerts not all persisted. There is no real pre-trade order gateway, order-state reconciliation, cancel timeout/ack tracking, venue session authentication, sequence recovery or production failover. The runtime flags unexpected feed/persistence errors and blocks new simulated fills; unprocessed channel data is not a durable queue. WPF is a monitoring interface, not a latency-critical trading path.

The Xetra, Euronext, SIX and Eurex adapters are implemented against the **local simulator**, not their native production protocols. `FixWire` implements SOH fields, body length and checksum, with newline delimitation for the lab. Actual exchange connectivity must use certified interfaces and a session engine, e.g. venue-specific FIX/ETI/drop-copy, not this transport. IBKR, cTrader and MT5 adapter classes are inbound newline-delimited JSON sidecar boundaries; TWS API, cTrader Open API authentication/protobuf and ZeroMQ bridge sidecars are **not implemented**. They are intentionally not started or capable of real cancellations. The sidecar contract is a serialized `PropFill`; use a trusted loopback service. There are no live connectors or order entry functions in this solution.

## DATEV export

Enter real adviser/client IDs and fiscal year/period dates and select a save location for `EXTF_Buchungsstapel.csv`. Demo export uses EXTF 700/21/13, semicolon separator, Windows-1252, decimal comma, debit account and credit counteraccount with S, DDMM and document reference. Each transfer exports one row, not two. Amounts are EUR; original execution and FX data remain in journal JSON. The export header/optional column profile has not been validated against DATEV's import checker; **do not import directly into production**. Confirm account mapping, version-specific field list, coding, tax keys, reversal semantics, document date, text limits and period selection with your advisor. Export does not claim DATEV certification. No export locking, import acknowledgement or prevention of repeated import.

## Tests and verification

Run `dotnet test TradingPropPnL.Tests/TradingPropPnL.Tests.csproj`. Tests cover FIFO partial matching, position flips, CHF conversion, rebates, prudent metric and write-down/recovery, futures multiplier, risk thresholds/latching/reset, FIX framing, SQLite database-level immutability, document numbering, linked Storno and replay/deduplication. No test execution results are claimed. PostgreSQL/SQL Server triggers, DATEV imports, TCP integration and WPF rendering require local integration testing. Verify these before relying on the application.

## References and production requirements

- HGB §253: https://www.gesetze-im-internet.de/hgb/__253.html
- HGB §340e: https://www.gesetze-im-internet.de/hgb/__340e.html
- RTS 6 Art. 12: https://eur-lex.europa.eu/eli/reg_del/2017/589/oj/eng
- GoBD amendment 14 July 2025: https://www.bundesfinanzministerium.de/Content/DE/Downloads/BMF_Schreiben/Weitere_Steuerthemen/Abgabenordnung/2025-07-14-GoBD-2-aenderung.html
- DATEV format: https://developer.datev.de/de/file-formats/details/datev-format
- FIX Mass Cancel: https://fix.dev/organizations/fix-standards/specs/1000001/messages/q

For a regulated firm, obtain legal classification and accounting policy; implement immutable source archive, access control, procedural documentation, retention and audit extraction, independently approved limits, pre-trade checks, complete execution/order reconciliation, real kill acknowledgements and recovery, durable event ingestion and replay, monitoring, stress testing and documented change management. WpIG/MaRisk applicability depends on the firm. No compliance certification is asserted.


### Corporate theme variant
The WPF dashboard uses an approximate FINOVESTA-inspired charcoal and blue palette, without using company logos or claiming affiliation. Only MainWindow.xaml was changed; the runtime and tests remain unchanged. The exact website CSS was not available for verification.
