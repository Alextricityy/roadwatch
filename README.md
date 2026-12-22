# Roadwatch

Draw your commute, and Roadwatch tells you about roadworks on it: what's planned, what starts tomorrow, and what's
running late.

It's built on the Department for Transport's [Street Manager](https://department-for-transport-streetmanager.github.io/street-manager-docs/open-data/)
open data: every permit for street and road works in England, about a million events a month.

> **Status: milestone 4 of 6.** Plan your route from place names, postcodes or the map and see the works on it, any day.
> It runs at roadwatch.alexsell.co.uk (not yet indexed by search engines) and takes DfT's live feed as well as the
> monthly archive. Alerts are next. See the [roadmap](#roadmap).

![The demo route from Newport to Ventnor on Monday 16 November: five jobs along it in journey order, with the High
Street closure in Godshill 5.7 miles in](docs/img/route.png)

## How it works

```mermaid
flowchart LR
  archive[(DfT monthly archive<br/>~1 GB zip / month)] -->|importer| ingest
  live[DfT live feed<br/>SNS push] -->|POST /api/feed| ingest
  subgraph PostgreSQL + PostGIS
    events[(events<br/>every event, verbatim)]
    works[(works<br/>latest snapshot per work)]
  end
  ingest[EventIngestor<br/>COPY + upsert] --> events
  ingest --> works
  ingest --> states[(work_states<br/>every change, for any day)]
  roads[(OS Open Roads<br/>~590 MB, GB)] -->|importer| graph[(road_nodes + road_links<br/>pgRouting graph)]
  works --> api[ASP.NET Core API]
  states --> api
  graph --> api
  routes[(routes<br/>line + corridor,<br/>hashed token)] --- api
  api --> web[React + MapLibre]
```

- **Every event is kept**, keyed by DfT's reference, and **each work is its latest snapshot**. Ingest is idempotent
  and order-independent, so the live feed and archive backfills can overlap freely ([ADR 0004](docs/adr/0004-event-log-and-latest-snapshot.md)).
- **Each day's impact comes from the work's history**, not its latest state: a closure that reopens for the weekend
  shows as open on Saturday, and a job still going after its planned end is flagged as overrunning
  ([ADR 0006](docs/adr/0006-impact-per-day-from-state-history.md)).
- **Routes are planned inside PostgreSQL** with pgRouting on the Ordnance Survey's open road network, so the points
  people draw and the places and postcodes they type (usually their home and work) never go to a third-party router or
  geocoder: postcodes come from OS Code-Point Open ([ADR 0010](docs/adr/0010-postcodes-in-the-database.md)), and place
  names from OS Open Names and OpenStreetMap ([ADR 0011](docs/adr/0011-place-names-in-the-database.md), with
  [ADR 0013](docs/adr/0013-nearest-spelling-in-place-search.md) for misspellings), all in the
  same database. A saved route is a secret link: only
  its hash is stored, and the link keeps the token after `#`, which browsers never send to a server
  ([ADR 0008](docs/adr/0008-routes-planned-in-the-database.md)).
- **No message broker:** the database is the log and the queue ([ADR 0003](docs/adr/0003-no-message-broker.md)).
- **Locations stay in British National Grid** (metres), so corridor buffers and distances are exact; results are
  turned into longitude/latitude only for the map ([ADR 0005](docs/adr/0005-british-national-grid.md)).
- **It runs on one small VPS**, not a cloud platform ([ADR 0002](docs/adr/0002-host-on-a-vps-not-azure.md)).
- The feed differs from its documentation in ways that matter: locations are WKT, not GeoJSON, and every timestamp
  is a real UTC instant. See [what the data actually sends](docs/street-manager.md).

## Stack

.NET 10 · ASP.NET Core minimal APIs · EF Core (schema and migrations) · Npgsql binary COPY (bulk ingest) ·
PostgreSQL 17 + PostGIS 3.5 + pgRouting 3.8 · NetTopologySuite · .NET Aspire (local orchestration and telemetry) · xUnit v3 ·
Testcontainers · React 19 · TypeScript · Vite · MapLibre GL on [OpenFreeMap](https://openfreemap.org) tiles ·
Vitest · GitHub Actions.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), Docker (Docker Desktop on Windows/macOS) and
Node.js 22 or later.

```bash
dotnet run --project src/Roadwatch.AppHost
```

The Aspire dashboard opens with the database, the API and the web app. Press **Start** on `importer`. It loads
November 2026 for the Isle of Wight, then the roads around it, then every postcode and named place in Great Britain
and the shops and landmarks on the Isle of Wight, then plans the demo route. The first run downloads the month's
archive (about 1 GB), OS Open Roads (about 590 MB), OS Code-Point Open (about 15 MB), OS Open Names (about 100 MB)
and OpenStreetMap's Isle of Wight extract (about 9 MB) into `.data/`, which git ignores; after that it takes about
a minute.

Then open the `web` URL from the dashboard and press the demo route, or **Plan a route** and search for two places (try `Red Funnel` to `Godshill`, or the postcodes `PO30 1AE` to `PO38 3HN`). Try
`?day=2026-11-14&work=RF102BT0501000034598` for the Godshill closure on a weekend.

The API:

```
GET /api/summary                                              what's loaded, where, and the rules for routes
GET /api/works?bbox=-1.6,50.57,-1.06,50.77&date=2026-11-16    works on the road that day, as GeoJSON, worst first
GET /api/days?bbox=-1.6,50.57,-1.06,50.77&from=2026-11-09     works per day for two weeks, by impact
GET /api/works/RF102BT0501000034598                           one work with its timeline

POST /api/places {"query": "red funnel", "near": [lon, lat]}  places named that, nearest first: {"places": [{name, kind, detail, point}]}
POST /api/postcodes {"postcode": "PO30 1AE"}                 where a postcode is: {"postcode", "point": [lon, lat]}, or 404
POST /api/plans   {"points": [[lon, lat], ...]}                plan a route along roads, without saving it
POST /api/routes  {"points": [...], "name": "Commute"}         save a route; the response's token is its secret link
GET|DELETE /api/route                     (Route-Token header)  a saved route, or delete it
GET /api/route/works?date=2026-11-16      (Route-Token header)  works on the route, each with how far along it is
GET /api/route/days?from=2026-11-09       (Route-Token header)  works on the route per day
POST /api/feed/street-manager             (SNS, signed)         DfT's live feed: permit events as they happen (ADR 0012)
```

The demo route's token is `isle-of-wight-demo`.

Change the month or authority in `src/Roadwatch.AppHost/appsettings.json` (`Import:Month`, `Import:Authority`). To
see every authority's SWA code without a database:

```bash
dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --list-authorities
```

### In a container

The `Dockerfile` builds one image: the API with the built web app in its `wwwroot`, listening on port 8080 as a
non-root user. It needs PostgreSQL with PostGIS and pgRouting (`pgrouting/pgrouting:17-3.5-3.8.0`); the API applies
the migrations when it starts. The importer is in the image too, at `/importer` (run it with `docker exec`), and
`curl` is there for health checks: `/health` (the database answers) and `/alive` (the process is up) say only
`Healthy` or `Unhealthy`, in every environment.

```bash
docker build -t roadwatch .
docker run -p 8080:8080 -e "ConnectionStrings__roadwatch=Host=<db>;Database=roadwatch;Username=<user>;Password=<password>;GSS Encryption Mode=Disable" roadwatch
```

`GSS Encryption Mode=Disable` stops Npgsql looking for a Kerberos library the image doesn't have. The image sets
`ForwardedHeaders__Enabled=true`: rate limits then go by the address in `X-Forwarded-For`, which is right only when
a reverse proxy (Coolify's Traefik on the VPS) is the only way in. Don't publish the port to the internet directly.

`compose.yaml` runs the image with its database (`POSTGRES_PASSWORD=dev docker compose up --build`).

### Deploying

One Coolify "Docker Compose" resource from `compose.yaml` (ADR 0009) at `https://roadwatch.alexsell.co.uk`:

- DNS: `A roadwatch.alexsell.co.uk` → the VPS's IP.
- Source: "Public Repository" with `https://github.com/Alextricityy/roadwatch`, branch `main`. Coolify doesn't
  redeploy on push from a public repo by itself: press Deploy, or add its deploy webhook to the repo on GitHub.
- Variables: `POSTGRES_PASSWORD` (`openssl rand -hex 24`), and `NOINDEX=true` until launch, which keeps search
  engines out (`X-Robots-Tag` on every response and a robots.txt that disallows everything). Set it to `false` and
  redeploy to launch; robots.txt then keeps crawlers out of `/api/` only.
- Domain on the `api` service: `https://roadwatch.alexsell.co.uk:8080`, health check path `/health`. The database is
  never published.

After the first deploy, load the data once (every step is safe to repeat; together about eight minutes, most of it
downloading and reading OpenStreetMap). `<api>` is the API container's name (`docker ps --filter name=api-`). Place
names get their own run so its memory isn't added to the roads':

```bash
docker exec <api> dotnet /importer/Roadwatch.Importer.dll --month previous --authority 2114 --cache /data/cache --delete-archive
docker exec <api> dotnet /importer/Roadwatch.Importer.dll --roads --postcodes --demo-route --cache /data/cache
docker exec <api> dotnet /importer/Roadwatch.Importer.dll --places --cache /data/cache
```

Run `--places` again when it's worth picking up new shops and names (OS Open Names changes quarterly, OpenStreetMap
daily). Delete `/data/cache/places` in the container first, or it reuses the downloads it has.

Then two lines in the VPS's crontab (`crontab -e` as root): the month's works on the 2nd (the archive lands on the
1st), and a nightly dump of saved routes, the only data that can't be re-imported, into `/data/backups` with the
other backups. The database container is `db-<same suffix>`.

```cron
0 4 2 * * docker exec $(docker ps -qf name=api-<suffix>) dotnet /importer/Roadwatch.Importer.dll --month previous --authority 2114 --cache /data/cache --delete-archive >> /var/log/roadwatch-import.log 2>&1
30 3 * * * mkdir -p /data/backups/roadwatch && docker exec $(docker ps -qf name=db-<suffix>) pg_dump -U roadwatch -d roadwatch -t routes -Fc > /data/backups/roadwatch/routes-$(date +\%F).dump && find /data/backups/roadwatch -name 'routes-*.dump' -mtime +14 -delete
```

Restore saved routes: `docker exec -i <db> pg_restore -U roadwatch -d roadwatch --clean --if-exists -t routes < routes-<date>.dump`.
Production loads the Isle of Wight (`2114`), in the monthly import and the live feed alike. Uptime Kuma on Phyrexia
should watch `https://roadwatch.alexsell.co.uk/health`.

#### The live feed

Once the site is deployed, register for DfT's live feed ([ADR 0012](docs/adr/0012-live-feed-endpoint.md)):

1. On DfT's [open data registration](https://www.gov.uk/guidance/find-and-use-roadworks-data) page, give the endpoint
   `https://roadwatch.alexsell.co.uk/api/feed/street-manager`, choose the **permit** topic only (the form lets you
   pick topics; "Other" for the use) and accept the terms of use. Registered this way on 2026-12-09.
2. SNS then posts a subscription confirmation. The API confirms the permit topic itself and ignores any other; this
   must happen **within 3 days**, so keep the site up. The API's log says
   `Live feed: subscription to arn:aws:sns:eu-west-2:287813576808:prod-permit-topic confirmed`.
3. Check events arrive: `/api/summary`'s `latestEvent` moves to minutes ago, and
   `docker exec <db> psql -U roadwatch -c "select source, count(*), max(received_at) from events group by 1"` shows `live`.

`LiveFeed__Authorities` (SWA codes, comma-separated; `compose.yaml` sets `LIVEFEED_AUTHORITIES`, default `2114`)
chooses the areas kept. The API itself keeps all of England when it is empty, so `compose.yaml` turns a missing or
blank variable into `2114` (Coolify leaves one blank). The monthly import stays: it fills anything missed while the
API was down. To stop the feed, ask DfT through its service desk.

Sizes, from a rehearsal of exactly these steps on 2026-12-07 (November 2026, Isle of Wight): 2,385 events and 733
works, a 202 MB database, a 777 MB download cache (OS Open Roads; the month's archive is deleted once imported). The
API uses about 100 MiB and the database about 260 MiB at rest; during the import they peaked at 1.85 GiB (the
importer runs in the API's container) and 874 MiB, so `compose.yaml` limits them to 2 GB and 1 GB. Place names
(rehearsed separately, all of GB from OS and England from OpenStreetMap) add 2,013,744 places and 400 MB to the
database in 162 s, 1.8 GB to the download cache, and peak at 1.07 GiB in the API's container.

## Tests

```bash
dotnet test
```

- `Roadwatch.Core.Tests`: parsing, planned time windows (including clock changes) and impact, against real events
  from the archive (`tests/Roadwatch.Core.Tests/Fixtures`).
- `Roadwatch.Data.Tests`: ingest, spatial queries, per-day impact, routing and saved routes against real
  PostgreSQL with PostGIS and pgRouting in a container (needs Docker). Routing runs on real OS Open Roads links
  around Godshill.
- `Roadwatch.Api.Tests`: the HTTP API end to end (status codes, content types, the `Route-Token` header,
  `no-store`, rate limits) against the same container and data (needs Docker).
- `web`: `npm test` (Vitest) for dates, units, URL state and wording; `npm run check` type-checks.

## Roadmap

1. ~~**Base:** solution, Aspire, PostGIS, CI, decision records; import a month of the archive.~~
2. ~~**Works map:** React + MapLibre map of works in view, by day.~~
3. ~~**Your route:** draw a route, buffer it into a corridor, see works on it by date. A public demo route.~~
4. ~~**Live feed:** the SNS endpoint with signature checks ([ADR 0012](docs/adr/0012-live-feed-endpoint.md)); deploy
   to the VPS; register with DfT.~~
5. **Alerts:** new works on your route, works starting tomorrow, and **overruns** (planned end passed, no "work stop").
6. **Ship:** end-to-end tests, OpenAPI docs, write-up.

Routes reveal where people live and work, so there are no accounts: a route is a secret link (with an optional
email for alerts, from milestone 5), deleted in one click. A route nobody opens for a year is deleted automatically
(`Routes:ExpireAfterDays` in the API's configuration).

## Decisions

[Architecture decision records](docs/adr/) explain the choices and what was rejected.

## Data licence

Contains public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/),
from the Department for Transport's Street Manager.

Contains OS data © Crown copyright and database right 2026 (OS Open Roads, OS Code-Point Open and OS Open Names, Open
Government Licence v3.0). Contains Royal Mail data © Royal Mail copyright and database right 2026. Contains National
Statistics data © Crown copyright and database right 2026.

Places from [© OpenStreetMap contributors](https://www.openstreetmap.org/copyright), available under the
[Open Database Licence](https://opendatacommons.org/licenses/odbl/), via Geofabrik's extracts.

## Licence

[MIT](LICENSE)
