# 7. A React + MapLibre web app, served by the API, on OpenFreeMap tiles

- Status: accepted
- Date: 2026-12-02

## Context

Milestone 2 is a map of works by day. It needs a basemap, a way to draw a few thousand works, and somewhere to
host the front end. The constraints from ADR 0002 still hold: one small VPS, no paid services, nothing that tracks
visitors.

## Decision

- **React + TypeScript + Vite** for the app, in `web/`. No state library or data-fetching library: the state is a
  day, a map view and a selected work, and it all lives in the URL so any view can be shared.
- **MapLibre GL** draws the works from the API's GeoJSON. Selection and hover are feature state, so restyling
  doesn't resend data.
- **OpenFreeMap** for the basemap: free OpenStreetMap vector tiles with no API key, no account and no tracking.
- **One origin.** In production the API serves the built app from `wwwroot` with a fallback to `index.html`, so
  there's one container and no CORS. In development Aspire runs Vite, which proxies `/api` to the API.

## Alternatives considered

- **Leaflet with raster tiles.** Lighter, but OpenStreetMap's own tile servers aren't meant for apps like this, other
  raster providers need keys, and vector tiles let the basemap stay quiet under the data.
- **Mapbox, MapTiler or Stadia.** Good tiles, but they need keys and accounts, and free tiers have limits.
- **Self-hosting tiles** (Protomaps PMTiles of Great Britain on the VPS). Fully self-contained, and still an option
  if OpenFreeMap goes away: the style URL is one constant.
- **A separate static site for the front end.** Two deployments and CORS for no benefit at this size.

## Consequences

- The map depends on a free third-party service. If it's down, the list still works and the map is blank.
- MapLibre is most of the download (about 290 KB gzipped). It's split into its own long-cached file.
- The list beside the map is the accessible way to the same information; the map is not keyboard-operable.
