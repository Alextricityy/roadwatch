# Roadwatch

Draw your commute, and Roadwatch tells you about roadworks on it: what's planned, what starts tomorrow, and what's
running late.

It's built on the Department for Transport's [Street Manager](https://department-for-transport-streetmanager.github.io/street-manager-docs/open-data/)
open data: every permit for street and road works in England, about a million events a month.

> **Status: milestone 2 of 6.** A map of works for any day, from the archive. Routes, the live feed and alerts are
> next. See the [roadmap](#roadmap).

![The map on Saturday 14 November: the High Street closure in Godshill is selected, showing it open for the weekend
and its timeline of Friday reopenings and Monday closures](docs/img/works-map.png)

## How it works

```mermaid
flowchart LR
  archive[(DfT monthly archive<br/>~1 GB zip / month)] -->|importer| ingest
  live[DfT live feed<br/>SNS push] -.->|milestone 4| ingest
  subgraph PostgreSQL + PostGIS
    events[(events<br/>every event, verbatim)]
    works[(works<br/>latest snapshot per work)]
  end
  ingest[EventIngestor<br/>COPY + upsert] --> events
  ingest --> works
  ingest --> states[(work_states<br/>every change, for any day)]
  works --> api[ASP.NET Core API]
  states --> api
  api --> web[React + MapLibre]
```

- **Every event is kept**, keyed by DfT's reference, and **each work is its latest snapshot**. Ingest is idempotent
  and order-independent, so the live feed and archive backfills can overlap freely ([ADR 0004](docs/adr/0004-event-log-and-latest-snapshot.md)).
- **Each day's impact comes from the work's history**, not its latest state: a closure that reopens for the weekend
  shows as open on Saturday, and a job still going after its planned end is flagged as overrunning
  ([ADR 0006](docs/adr/0006-impact-per-day-from-state-history.md)).
- **No message broker:** the database is the log and the queue ([ADR 0003](docs/adr/0003-no-message-broker.md)).
- **Locations stay in British National Grid** (metres), so corridor buffers and distances are exact; results are
  turned into longitude/latitude only for the map ([ADR 0005](docs/adr/0005-british-national-grid.md)).
- **It runs on one small VPS**, not a cloud platform ([ADR 0002](docs/adr/0002-host-on-a-vps-not-azure.md)).
- The feed differs from its documentation in ways that matter: locations are WKT, not GeoJSON, and every timestamp
  is a real UTC instant. See [what the data actually sends](docs/street-manager.md).

## Stack

.NET 10 · ASP.NET Core minimal APIs · EF Core (schema and migrations) · Npgsql binary COPY (bulk ingest) ·
PostgreSQL 17 + PostGIS 3.6 · NetTopologySuite · .NET Aspire (local orchestration and telemetry) · xUnit v3 ·
Testcontainers · React 19 · TypeScript · Vite · MapLibre GL on [OpenFreeMap](https://openfreemap.org) tiles ·
Vitest · GitHub Actions.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), Docker (Docker Desktop on Windows/macOS) and
Node.js 22 or later.

```bash
dotnet run --project src/Roadwatch.AppHost
```

The Aspire dashboard opens with PostGIS, the API and the web app. Press **Start** on `importer` to load November 2026
for the Isle of Wight (the first run downloads the month's archive, about 1 GB, into `.data/`, which git ignores).
Then open the `web` URL from the dashboard. Try `?day=2026-11-14&work=RF102BT0501000034598` for the Godshill
closure on a weekend.

The API:

```
GET /api/summary                                              what's loaded, and where
GET /api/works?bbox=-1.6,50.57,-1.06,50.77&date=2026-11-16    works on the road that day, as GeoJSON, worst first
GET /api/days?bbox=-1.6,50.57,-1.06,50.77&from=2026-11-09     works per day for two weeks, by impact
GET /api/works/RF102BT0501000034598                           one work with its timeline
```

Change the month or authority in `src/Roadwatch.AppHost/appsettings.json` (`Import:Month`, `Import:Authority`). To
see every authority's SWA code without a database:

```bash
dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --list-authorities
```

## Tests

```bash
dotnet test
```

- `Roadwatch.Core.Tests`: parsing, planned time windows (including clock changes) and impact, against real events
  from the archive (`tests/Roadwatch.Core.Tests/Fixtures`).
- `Roadwatch.Data.Tests`: ingest, spatial queries and per-day impact against real PostGIS in a container (needs
  Docker).
- `web`: `npm test` (Vitest) for dates, URL state and wording; `npm run check` type-checks.

## Roadmap

1. ~~**Base:** solution, Aspire, PostGIS, CI, decision records; import a month of the archive.~~
2. ~~**Works map:** React + MapLibre map of works in view, by day.~~
3. **Your route:** draw a route, buffer it into a corridor, see works on it by date. A public demo route.
4. **Live feed:** the SNS endpoint with signature checks; deploy to the VPS; register with DfT.
5. **Alerts:** new works on your route, works starting tomorrow, and **overruns** (planned end passed, no "work stop").
6. **Ship:** end-to-end tests, OpenAPI docs, write-up.

Routes reveal where people live and work, so there will be no accounts: a route is a secret link with an optional
email for alerts, deleted in one click.

## Decisions

[Architecture decision records](docs/adr/) explain the choices and what was rejected.

## Data licence

Contains public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/),
from the Department for Transport's Street Manager.

## Licence

[MIT](LICENSE)
