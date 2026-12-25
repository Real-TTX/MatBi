# MatBi

Business intelligence on your own server: load data, combine it, analyse it and share it as dashboards. A self-hosted alternative to Microsoft Power BI, and one of the Mat apps.

![A dashboard with key figures, revenue by month against the year before, product groups and branches](docs/images/dashboard.png)

## What it does

- **Load data:** CSV, Excel, JSON from a web address, PostgreSQL, SQL Server, MySQL and MariaDB, files and folders of MatDrive, and other Mat apps that offer their data
  ([docs/DATA-CONTRACT.md](docs/DATA-CONTRACT.md)). Column types are recognised and can be corrected. Imports run on a schedule, load everything or only new rows, and send a mail when they fail.
  Tables typed by hand and a calendar with the public holidays of the German states are built in.
- **Model:** relationships between tables, calculated columns and tables, measures (sum, count, average, ratio, own formula) and comparisons with the previous period, the previous year or
  the year to date.
- **Explore:** choose a measure and a dimension, the chart and the table are there at once. What you find goes into a dashboard with one click.
- **Dashboards:** twelve kinds of tiles (key figure, bars, line, combination, ring, table, pivot, heat map, scatter, gauge, text, image) in an editor with pages, filters, undo, drafts and
  versions. A click filters or goes deeper, down to the rows. On a phone the tiles stand below each other.
- **Share:** with people and groups, or by a link with an end date and a password, also embedded in another page. Export as PDF, Excel and CSV, reports by mail on a schedule, alarms at a limit.
- **Rights:** each workspace has its own access (view, edit, manage). Rights on rows and columns hold everywhere, also in exports, reports and links.
- **AI, optional:** questions in plain words, help with formulas, a first dashboard from a sentence, a summary. It runs through MatAi or any provider with an OpenAI-compatible interface.
  MatBi does the maths itself; the AI gets names of tables and fields only, and values when the workspace allows it.
- **Accounts:** e-mail and password, optional two-factor, invitations by link or mail, optional sign-in through MatIdentity.
- German and English, light and dark, desktop, tablet and phone; can be installed as an app.

It does not open Power BI files and has no DAX.

| The editor | A second page |
| --- | --- |
| ![The editor with the tiles to choose from on the left and the settings of the chosen tile on the right](docs/images/editor.png) | ![A heat map of revenue by branch and month](docs/images/details.png) |

| Explore | The model |
| --- | --- |
| ![Gross profit by region against the year before](docs/images/explore.png) | ![Three tables and their relationships](docs/images/model.png) |

| Dark | Phone |
| --- | --- |
| ![The same dashboard in the dark](docs/images/dashboard-dark.png) | <img src="docs/images/phone.png" width="260" alt="The same dashboard on a phone"> |

The roastery in the pictures is invented; `tests/e2e/demo.js` fills an empty MatBi with it and takes the pictures again.

## Run

```
docker compose up -d
```

Open http://localhost:2442 and register: the first account is the administrator. If strangers can reach the address, set `MATBI_ADMIN_PASSWORD` before the first start: it
creates the administrator `admin@matbi.local`, and nobody can register any more. `docker-compose.yml` starts the release image with PostgreSQL 17 and lists the optional
variables. `docker-compose.dev.yml` starts the nightly image with pgAdmin on port 2443; with `--build` it builds the image from this folder.

Back up both volumes: `db-data` (the database) and `web-data` (the keys that protect the stored secrets).

## Connections to other Mat apps

All of them are optional. MatOS sets them up by itself; without it, enter the values under Administration, Connections, or as variables of the container.

| App | What for |
| --- | --- |
| MatIdentity | sign-in; it can also give the role (administrator, creator, member) |
| MatSMTP, or any SMTP server | invitations, reports, alarms, failed imports |
| MatAi | the AI, and questions to MatBi in its chat ([docs/MATAI-TOOLS.md](docs/MATAI-TOOLS.md)) |
| MatDrive | load files, put exports into a folder |
| MatOS | key figures on the home screen, alarms as notifications |
| MatBill | its invoices, items, payments and expenses as tables with a ready dashboard |

## Develop

You need the .NET SDK 10 and a PostgreSQL 17.

```
dotnet build MatBi.slnx

ConnectionStrings__Default="Host=localhost;Port=5432;Database=matbi;Username=postgres;Password=…" \
DataDirectory=./data ASPNETCORE_URLS=http://localhost:2442 dotnet run --project src/MatBi.Web --no-launch-profile

MATBI_TEST_DB="Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=…" dotnet test MatBi.slnx
```

The app creates and updates its database at start-up. Without `MATBI_TEST_DB` the tests that need a database are skipped. `tests/e2e/flow.js` walks through the whole app in
a headless browser, see the head of the file.

## Projects

| Folder | What |
| --- | --- |
| `src/MatBi.Core` | models, rules, rights; no dependencies |
| `src/MatBi.Infrastructure` | the business layer: services, database, mails, AI |
| `src/MatBi.Web` | pages, session cookie, platform interface `/api`; no database access |
| `lib/MatUi` | the toolkit of the Mat apps, a copy of the tag matui-v0.20.0 of MatDesign; never edited here, refreshed with `scripts/update-matui.sh` |
| `tests/MatBi.Tests`, `tests/e2e` | tests of rules, services, pages and structure; the browser flow |

Charts are drawn with Apache ECharts (Apache License 2.0), PDF files with PDFsharp (MIT) and the font Lato (SIL Open Font License).

Publisher: Matthias Schmoldt
