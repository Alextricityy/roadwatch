---
name: close-milestone
description: Finish a roadwatch milestone - full checks, the places a new table or endpoint has to be registered, README roadmap and status, then the PR. Use for "close milestone 5", "is this milestone done", or before calling a roadmap item finished.
---

# Close a milestone

Read the milestone's line in README "Roadmap" and list what it promises. If something isn't built, say so and stop, or
agree with Alex to move it. Don't strike through a part-done milestone.

## Things that are easy to miss

- **New table:** it has a migration, and it's in the `TRUNCATE` in `tests/Roadwatch.Data.Tests/PostGis.cs`. Leaving it out
  lets rows leak between tests.
- **New endpoint:** it's in the README's API list and has a contract test in `tests/Roadwatch.Api.Tests`.
- **New route data:** it keeps ADR 0008's privacy rules (hashed token, `no-store`, rate limits, token only in the header)
  and is deleted along with the route.
- **New setting:** it has a default, and `compose.yaml` handles it being **blank** as well as missing (`${NAME:-default}`),
  because Coolify passes blanks.
- **Design choice:** it has an ADR (the `adr` skill).

## Checks

Docker must be running. These two groups don't depend on each other:

```bash
dotnet build -c Release && dotnet test --no-build -c Release
cd web && npm ci && npm run check && npm test && npm run build
```

Then run the AppHost, and try the milestone's feature in the browser on the demo route, at desktop and phone width.

## Docs

In `README.md`: strike the milestone through in "Roadmap" (`~~**Name:** …~~`), and update the "Status: milestone N of 6"
line near the top, including what's next. Update the parts of `CLAUDE.md` that describe what changed.

## Finish

1. Branch, commit as `Milestone N: <what it does>`, open a PR and wait for CI.
2. Merging doesn't deploy: Alex presses Deploy in Coolify. Migrations run when the API starts, so say if one is slow or
   can't be undone, and suggest a dump of `routes` first (it's the only data that can't be re-imported).
3. A milestone is finished once it works on the live site. Check `/health` and the feature there before saying so.
