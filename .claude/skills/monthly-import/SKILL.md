---
name: monthly-import
description: Load a month of DfT's Street Manager archive into roadwatch, locally or on the live site, and check it worked. Use for "import December", "the works are out of date", a missed or failed monthly import, moving the default month, or refreshing roads, postcodes or places.
---

# Monthly import

Each month's archive (about 1 GB) appears on the 1st of the next month, around 08:00-10:00 UTC. Before then the
download fails: that's timing, not a bug. Every step is safe to repeat. The switches are listed at the top of
`src/Roadwatch.Importer/Program.cs`.

## Locally

With the AppHost: set `Import:Month` in `src/Roadwatch.AppHost/appsettings.json`, run it and press Start on `importer`.

Without it, set `ConnectionStrings__roadwatch` first. The API must have started once against that database, because it
applies the migrations.

```bash
dotnet run --project src/Roadwatch.Importer -- --month 2026-12 --authority 2114
```

- `--authority` is an SWA code; `2114` is the Isle of Wight. **Leaving it out loads all of England**, about a million
  events. `--list-authorities` with `--month` prints every code and needs no database.
- Add `--roads` after loading a new area. Squares already loaded are skipped.

To move the default month for everyone, change `appsettings.json`, the fallback in `src/Roadwatch.AppHost/AppHost.cs`, and
the month and example dates in `README.md` and `CLAUDE.md` together. Tests use fixtures, so they don't depend on it.

## On the live site

The VPS's crontab should run it at 04:00 on the 2nd (README, "Deploying"). Check before running anything by hand: is the
line in root's crontab, and what do the last lines of `/var/log/roadwatch-import.log` say?

Running the importer there writes to the live database, so give Alex the command or get their OK first:

```bash
docker exec <api> dotnet /importer/Roadwatch.Importer.dll --month previous --authority 2114 --cache /data/cache --delete-archive
```

`previous` is the month before the current UK month. For an older gap, name the month. Run `--places` on its own: it needs
about 1 GB of memory, and it reuses `/data/cache/places` until that folder is deleted.

## Check

- The log ends with an `Imported` line. A repeat run shows 0 new events, which is correct. Look into any skipped events:
  each one logs its reference and the reason.
- `GET /api/summary`: `events` has gone up and `latestEvent` is in the new month or later (the live feed moves it too).
- On the live site, `select source, count(*), max(event_time) from events group by 1` shows `archive` reaching the end of
  the month.

If many events are skipped or fields come out empty, DfT may have changed the feed. Compare a raw member with
`docs/street-manager.md`, fix the parser with a new real fixture, and update that page.
