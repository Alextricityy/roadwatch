# 9. Deploy as one Compose stack on the VPS, with the importer in the API's image

- Status: accepted
- Date: 2026-12-06

## Context

ADR 0002 puts Roadwatch on the existing VPS under Coolify. The API and web app now build into one image
(`Dockerfile`), so three questions are left before the first deploy:

- **Where the database lives.** Roadwatch needs PostgreSQL 17 with PostGIS and pgRouting
  (`pgrouting/pgrouting:17-3.5-3.8.0`, the image the AppHost and the tests use).
- **Where the importer runs.** Each month it downloads a Street Manager archive (about 1 GB) and, once, OS Open
  Roads (about 590 MB), then loads them. The archive for a month lands on the 1st.
- **How the deploy knows the API is healthy.** Aspire's `MapDefaultEndpoints` maps `/health` and `/alive` only in
  Development, so production has no health endpoint. Coolify's health check runs `curl` or `wget` inside the
  container, and the `aspnet:10.0` image (Ubuntu 24.04) has neither.

The VPS is an OVHcloud VPS-2: 4 vCores, 8 GB RAM, 75 GB NVMe. It already runs Coolify (1-2 GB), Cal.diy with its
Postgres, Umami with its Postgres, and static sites. Cal.diy and Umami are each one Coolify "Docker Compose"
resource built from a compose file in their repo, with the database as a service inside it.

Almost everything in the database can be rebuilt from public data: works and events from the archive, roads from
OS Open Roads, the demo route from the importer. Saved routes are the exception: they exist nowhere else.

## Decision

**One Compose stack.** We will add a `compose.yaml` to this repo with two services, deployed as one Coolify Docker
Compose resource, like Cal.diy and Umami:

- `db`: `pgrouting/pgrouting:17-3.5-3.8.0` (the third place that pins it, with the AppHost and `PostGis.cs`), a
  named volume, no published port. `POSTGRES_PASSWORD` is set in Coolify's UI.
- `api`: built from `Dockerfile`. Its connection string points at `db` and includes `GSS Encryption Mode=Disable`.
  It is the only service with a domain; Traefik proxies to port 8080.

**The importer ships in the API's image.** The Dockerfile also publishes `Roadwatch.Importer` into `/importer`. The
VPS's crontab runs it inside the running API container with `docker exec`, the same way pack-sim-api's nightly
backup runs:

- Monthly, on the 2nd at 04:00, for the previous month. The importer gets `--month previous` for this, so the cron
  line never changes.
- Production loads one authority (Isle of Wight, `2114`) until the live feed's ADR (milestone 4) decides the area.
- Downloads go to a `/data/cache` volume. After a month imports, its archive is deleted: the cache keeps OS Open
  Roads and nothing older than the current month.
- Roads and the demo route are a one-off run after the first deploy (`--roads --demo-route`). Both are safe to
  repeat.

**Health endpoints in every environment.** `MapDefaultEndpoints` maps `/health` (the database answers) and `/alive`
(the process is up) outside Development too. They return only `Healthy` or `Unhealthy`, never check details. The
runtime image installs `curl` so Coolify's health check can call `/health` on port 8080. Phyrexia's Uptime Kuma
watches the public `/health` from outside.

**Back up saved routes, not the rest.** A nightly crontab line runs `pg_dump` of the `routes` table into the
server's backups folder, which goes off the server with the other backups. Everything else is re-imported if lost.

## Alternatives considered

- **Coolify's managed PostgreSQL resource.** It gives one-click backups, but it is a separate resource with its own
  lifecycle and image setting, the pin would live in Coolify's UI instead of in git, and its backups would copy
  gigabytes of rebuildable roads and events every night.
- **A database outside the VPS** (a managed PostGIS host). Costs more a month than the VPS, against ADR 0002.
- **Running the importer on the PC through an SSH tunnel.** It would push every row over the tunnel, needs the PC
  on, and is a manual step that will be forgotten.
- **A separate importer image run by a Coolify scheduled task.** Coolify's scheduled tasks run a command in a
  container that is already running, so a one-shot importer container needs its own trigger anyway. It is a second
  image to build for a job that runs once a month.
- **The importer as a background service in the API.** Ties the web process to 1 GB downloads and bulk loads, and a
  crash in either takes down both.
- **No production health endpoint** (Coolify watching only that the container runs). A container that can't reach
  the database would look fine.

## Consequences

- One resource to create in Coolify, and the database is never reachable from outside the stack.
- The image grows by the importer (a few MB) and `curl`.
- The 75 GB disk holds the database, OS Open Roads (590 MB) and at most one archive (about 1 GB). Watch the
  database's size once the live feed lands: all of England is about a million events a month (ADR 0004).
- Memory: Postgres, the API and a monthly import share the VPS with Cal.diy, Umami and Coolify. Set container
  limits after watching the first import.
- Saved routes have the same off-site gap as everything else on the VPS until the shared backup bucket is chosen.
- The deploy itself (the compose file, `--month previous`, the health endpoints, `curl`, the crontab lines, DNS)
  is milestone 4 work that follows this ADR.
