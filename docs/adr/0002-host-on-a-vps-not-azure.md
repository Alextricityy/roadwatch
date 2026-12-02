# 2. Host on a single VPS with Docker, not Azure

- Status: accepted
- Date: 2026-12-01

## Context

Roadwatch is a public portfolio project with one maintainer and, realistically, a handful of users. It needs to be
always on (the live feed pushes to it) and cheap enough to run indefinitely. The author already runs a hardened VPS
with Coolify (Traefik, automatic HTTPS, Docker) that hosts other sites.

The stack the author uses at work is Azure: Container Apps, Service Bus, Bicep. Showing that stack was tempting.

## Decision

Roadwatch runs as Docker containers (the API, PostGIS and later a worker) on the existing VPS, deployed through
Coolify. Nothing in the code depends on a cloud vendor: configuration comes from environment variables and the only
infrastructure is PostgreSQL with PostGIS.

## Alternatives considered

- **Azure Container Apps + Azure Database for PostgreSQL + Bicep.** The most "enterprise" story, but even the
  smallest always-on managed PostgreSQL server is likely to cost more a month than the whole VPS, for a demo with
  almost no traffic. Scale-to-zero doesn't help: the live feed needs an endpoint that's always up.
- **Serverless functions for the webhook.** Cheap at this volume, but splits the system across two hosting models
  and makes local development harder.

## Consequences

- About £0 extra a month.
- Local development and production are the same shape (containers plus PostGIS), orchestrated by .NET Aspire locally.
- One box is a single point of failure. Acceptable for a demo: SNS retries failed deliveries for a while, and the
  monthly archive can backfill anything missed (ADR 0004).
- Moving to a cloud later is a hosting change, not a code change.
