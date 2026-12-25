# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code.

## What MatBi is

A self-hosted **BI web app** of the Mat family, an alternative to Microsoft Power BI: sign-in, people, groups and invitations, workspaces with access, loading data on a schedule, a model with measures and rights on
rows, Explore, dashboards with an editor and versions, sharing and links, files, reports by mail, alarms, and the connections to the other Mat apps (MatIdentity, MatSMTP, MatAi, MatDrive, MatBill, MatOS).

Stack: ASP.NET Core on **.NET 10**, Razor Pages, EF Core, **PostgreSQL 17**, the toolkit **MatUi**, no build step for scripts and styles, no CDN. Port **2442** (pgAdmin 2443).

## Build / run / test

- **Build:** `dotnet build MatBi.slnx`. Warnings are errors.
- **Run:** set `ConnectionStrings__Default`, `DataDirectory` and `ASPNETCORE_URLS`, then `dotnet run --project src/MatBi.Web --no-launch-profile`. Migrations run at start-up.
- **Tests:** `dotnet test MatBi.slnx` with `MATBI_TEST_DB` = connection string of a PostgreSQL administrator; each test class makes and drops a database of its own. Without the
  variable those tests are skipped. No test reaches a real AI or mail server: `MailApp` brings a mail server of its own (`FakeSmtp`) and a clock that can be moved. `MATBI_PICTURES` = a folder keeps the PDF with every kind of tile.
- **Scripts:** `node --test tests/js/*.test.js` for the rules of the editor (`tests/js/layouts.json` is read by the .NET tests too: server and browser pack tiles alike).
- **Browser:** `tests/e2e/flow.js` (parts in `dashboards.js`, `sharing.js`, `reports.js`, `alarms.js`, `words.js`, `apps.js`, `drive.js`, `home.js`, `tools.js`) on an **empty** database (variables in its head). It goes the whole way with two people, then opens every page in de + en, at 1440, 820 and 390 px, light and
  dark, and reports console errors, failed requests, wide or cut-off content, wrong language and weak contrast. A new page goes into its list `all` and into the test
  `Every_page_opens_for_an_administrator`. Use Playwright's own headless shell, **never the installed Edge or Chrome**.
  With `MATBI_SMTP` (a free port the app sends its mail to) it plays the mail server too and walks through reports and alarms; `MATBI_ONLY` (a pattern) opens only some pages of the last round.
  `MATBI_API_KEY`, `MATBI_NOTIFY` and `MATBI_TOOLS_KEY` let it ask like MatOS and MatAi (heads of `home.js` and `tools.js`). `tests/e2e/demo.js` fills an empty MatBi with an invented roastery and takes the pictures of the README. `tests/e2e/together.js` checks the same numbers in real local instances of MatBill, MatDrive and MatAi, never in live ones.
- **Test account, only on test stacks:** `admin@example.com` / `Start12345`.
- **Migrations:** `dotnet tool restore`, then `dotnet ef migrations add <Name> -p src/MatBi.Infrastructure -s src/MatBi.Infrastructure`.
- **Image:** `Dockerfile` in the root (needs `lib/` and `src/`), built by `.github/workflows/docker-build.yml`: `dev` → `ghcr.io/real-ttx/matbi:nightly`, `main` → `:latest`.

## Rules

- **Layers:** models and rules in `MatBi.Core`, everything with the database in `MatBi.Infrastructure`, pages in `MatBi.Web`. **No DbContext, EF, Npgsql or SQL in MatBi.Web**; `tests/MatBi.Tests/Structure`
  checks it. A service takes the acting `Person` and checks the right itself.
- **Access:** every page needs a sign-in unless it carries `[OpenToAll]`. A workspace somebody may not see answers 404, a page their role does not allow 403.
- **Loading:** a run (`Loading/ImportRunner`) streams the rows into a new physical table `data.t{id}_…` and `TableLoader` swaps it in within one short transaction, together with the columns.
  Physical columns are `c{Number}` and never named after the source. Only `TableStore` makes, fills and drops these tables. No view may lie on them. A file is read twice: first for the
  types (`TypeRecogniser`, every value counts), then for the rows. Errors are `RuleException`s with `Load.*` keys; no driver message and no value goes into the log.
- **Sources:** `SourceOpener` is the only place that opens a secret; a view never carries it, and a changed address asks for it again. Web addresses go through `WebFile`, which checks every
  address at the moment of connecting (no loopback, no link-local). Databases are read in a read-only transaction; SQL Server has none, there the transaction is rolled back.
- **Schedule:** `ScheduleRules.Next` counts in the time zone of the import. A unique index allows one running `ImportRun` per import; `ImportWorker` marks left-over runs as failed at the
  start. With a key (`Growth.KeyBy`) a newer row replaces the older one with the same value, else new rows are only added. `Import.Version` and `DataTable.Version` are counted by the services, not `xmin`, because runs change these rows too.
- **Never edit by hand:** `lib/MatUi` (copy of the tag matui-v0.20.0, refreshed by `scripts/update-matui.sh <MatDesign folder> <tag>`) and `src/MatBi.Web/MatPlatform` (copy of the shared package).
- **UI:** MatUi components first; own classes start with `bi-` (`wwwroot/css/matbi.css`). Rows of data stand in `table.bi-data`, which scrolls sideways and never turns into cards; `Cells` writes the values.
  A form with a second button (`formaction="…?handler=Test"`) needs its own `action`, else the next save goes to that handler again. `.mat-card` has no padding of its own, the content goes into `.mat-card__body`. A list never edits in
  place, a line opens its page. A picker with several choices shows and posts its values joined by a comma. The page allows no inline style or script.
- **Texts:** `Texts/*.json`, German and English for every key; short, one sentence what to do, plus the button.
- **Numbers come only from `QueryService`** (`MatBi.Infrastructure/Model`): a `DataQuery` in, a `QueryResult` out. No page, export or alarm writes its own aggregate. It checks the acting person, the rights on rows and hidden columns.
- **Rights on rows** reach every table connected through relationships, in both directions, but not through a calendar. If a rule cannot be applied the answer is an error (`Query.Rights`), never all rows.
- **Formulas** are stored with ids (`{c12}`, `{m5}`), read and written by `Formula`, turned into SQL by `FormulaSql`. Calculated tables are refreshed by `CalculationWorker` after the imports they depend on.
- **Charts**: ECharts 5.5.1 lies pinned in `wwwroot/lib/echarts`, `charts.js` draws what `ChartPicture` puts into `data-chart`. The six series colours and the grey for "Übrige" are `--bi-1`…`--bi-6` and `--bi-rest` in `board.css`, checked for colour blindness in light and dark; never add a seventh. Every picture has its table. A colour token may be half transparent, `colour()` puts it on the ground of the card first.
- **Dashboards:** the content is one JSON document (`DashboardDocument`), a draft with a revision number and published versions. Every document, from the editor, from Explore or from the AI, goes through `DashboardRules.Normalise`; only `DashboardService` stores it. A reader never gets a draft (404).
- **Tiles:** the browser sends dashboard, version, tile id, filter values and clicks (`FilterValues`, `BoardState`), never a query. `TileService` takes the tile from the stored document and refuses a filter, click or drill the dashboard does not offer. Each tile loads by itself; a mistake stands in the tile with a retry, never as 0. Totals and subtotals are asked from the raw data, not added up from the rows. `QueryGate` limits the queries of a person.
- **Editor** (`wwwroot/js/editor`): ES modules without a framework. `grid.js`, `history.js`, `document.js` and `start.js` know no page and have node tests; `canvas.js`, `panel.js`, `store.js` and `editor.js` do. A new kind of tile needs its shape in `DashboardRules.Shapes`, a partial `_Tile…`, an icon and text, and a line in the tests for rights.
- **Who asks** stands in a `Reading`: a person, a person limited to one dashboard, or a link without an account. `DashboardAccessService` answers who may see or edit a dashboard (workspace level or an own line in `DashboardAccess`; a limited one counts only its lines). A page for people who may have nothing but a dashboard derives from `BoardPage`, never from the pages of the workspace.
- **Links** (`LinkService`, pages in `Pages/Links`): only the hash of the token is stored and no log holds the address. A link has no right on any row unless its maker released values for it, and it is asked anew on every request whether links are allowed at all. Framing is forbidden everywhere except for the sites of a link. No files, no AI, no drill to rows unless the link allows it.
- **Files** (`Web/Documents`): `TileSheet` turns a tile into a table, `CsvFile` and `ExcelFile` (written by hand) save it, `BoardBook` and `BoardPdf` take what `PrintService` has read of a whole dashboard. PDFsharp (MIT) draws, the font is Lato (OFL, embedded); no QuestPDF, its licence has a limit on revenue. A cell that looks like a formula gets a quote. A cut table says so.
- **Reports** (`Infrastructure/Reports`): `ReportWorker` finds what is due, `ReportRunner` reads the dashboard for each recipient with their rights, `IReportPainter` (web) draws it, the mail queue sends it. Whoever has no access any more is skipped, the history says why. `LocalTime`, `Plan` and `PlanPage` are shared by imports, reports and alarms.
- **Alarms** (`Infrastructure/Alarms`): one `AlarmState` per person. A mail goes out only when `Active` differs from what the person was told, outside of the quiet hours. A missing number changes nothing and is never 0. `ModelChecks.AfterChangeAsync` marks them due after new data.
- **Summary** (`ModelAi.Summary.cs`): the AI gets the numbers as they are shown (`BoardWords`), never the rows of a table behind them; `SummaryNumbers` refuses a text with a number or a currency that was not among them. Everything works without it.
- **AI** (`Ai/ModelAi`): questions, formulas, suggestions, the first draft of a dashboard (`ModelAi.Dashboard.cs`: the AI chooses tiles, the server places them). It gets a catalog of names and types the asking person may see; values only with "AI may see values", read by `QueryService` for that person. Its answer names ids of that
  catalog and is checked like the input of a stranger; no text of it is shown except names and formulas a person confirms. It never writes SQL and nothing it proposes is saved before a person presses the button. A mistake in a formula
  goes back to it once. A new use needs the same: catalog in, ids out, a test with a person limited to one region. Pages offer it only when `IsAvailableAsync` says so.
- **Mat apps** (`docs/DATA-CONTRACT.md`): one contract `data.tables` for all of them, no code for a single app. `AppContract` checks everything an app sends like the input of a stranger; `MatAppClient` asks, `AppRows` loads by pages, only what changed, and everything again once a
  week. Tables, relationships, measures and dashboards an app proposes are only created when a person confirms them (`AppSourceService`). Addresses on this very computer only with the switch "Quellen auf diesem Server erlauben" (`WebFile`), never link-local ones.
- **MatDrive:** a person connects their own drive (`DriveLink`, the token encrypted), so everything read or stored there has their rights. The files of a report in a drive hold the numbers of the drive's owner.
- **MatOS** (`Platform/MatBiPlatform`, `Dashboards/HomeService`): a number for everybody must be released explicitly and must not depend on rights on rows. A number that cannot be calculated says so and is never 0. Alarms go to `notify` through `Notices/NoticeQueue`, mail stays the way without MatOS.
- **MatAi's tools** (`docs/MATAI-TOOLS.md`): `/mcp` behind `ToolsGate`, `ToolLinkService` finds out who asks, `ToolService` answers with released measures only (`Measure.ForAi`) through `QueryService`, `AiService.ToolAsync` holds limits and log. Nobody known: no answer, not even names.
- **A handler that changes fields of a posted form** needs `ModelState.Clear()`, else MatUi shows what was sent. A picker with several choices joins its values with a comma **and a space**.

## Map

```
src/MatBi.Core             Accounts, Rights (roles, rights, levels), Workspaces, Data (sources, imports, tables, Values), Ai, Limits, TextCatalog (the texts), RuleException (what a person may read)
src/MatBi.Infrastructure   DependencyInjection (AddMatBi)
  Accounts/                accounts, sessions, two-factor, MatIdentity links
  People/ Workspaces/      people, invitations, groups; workspaces and their access lists
  Tables/                  TableService (rows, columns, names; another type of a column rewrites the rows)
                           OwnTableService (rows by hand, calendar), CalendarRows; the holidays are in Core/Data/Holidays.cs
  Imports/                 ImportService (what a person asks), ImportWorker (background runs, schedule, clearing up after a crash)
  Sources/                 DataSourceService (sources, upload, test, preview)
  Loading/                 readers of the sources (RowReader), TableLoader, TableStore, ImportRunner
  Ai/                      AiService (one call, limits, log), ModelAi (questions, formulas, suggestions), AiAdminService, ChatCompletionsClient
  Dashboards/              DashboardService (draft, versions, favourites), DashboardAccessService, LinkService, PrintService (a whole dashboard read at once), TileService (numbers of a tile, values of a filter, rows behind a value), DashboardModel, QueryGate
  Reports/ Alarms/         reports by mail, alarms: service (what a person asks), runner, worker
  Mail/ Instance/          the queue of mails; system page, clean-up
  Notices/                 the queue for the notification centre of MatOS
  Data/ Migrations/        MatBiDbContext, DatabaseStarter
src/MatBi.Web
  Program.cs               composition root, middleware, rate limits
  Infrastructure/          SessionCookie, Visitor (who asks), PageAccess, Navigation, PortalPages (base classes of the pages)
  Documents/               CSV, Excel, PDF, the mail of a report
  Platform/                MatBi for Mattiverse: MatBiPlatform, MatAiRelay, MatAiTools, MatOsNotices, MatBiIdentityUsers
  Pages/                   SignIn, Account, Admin (People, Groups, Connections, Ai, System), Workspaces (list), Links (/s/…, without an account), Workspace (/w/{id}: Dashboards, Reports, Alarms, Explore, Tables, Model, Measures, Rights, Imports, Sources, Access)
```
