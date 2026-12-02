# 5. Store locations in British National Grid

- Status: accepted
- Date: 2026-12-01

## Context

Street Manager sends locations in British National Grid (EPSG:27700), in metres. Web maps work in WGS84 longitude and
latitude (EPSG:4326). Roadwatch's core question is "which works are within N metres of this route?", which needs
distances in metres.

## Decision

Geometry is stored as `geometry(Geometry, 27700)`, exactly as received, with a GiST index. Routes and corridors
(milestone 3) are transformed into 27700 once, when saved. Results are transformed to 4326 only on the way out to the
map (`ST_Transform(..., 4326)` in the query).

## Alternatives considered

- **Store WGS84 `geography`.** Distances in metres work too, but every incoming event would need reprojecting, and
  geography operations are slower than planar ones.
- **Store WGS84 `geometry`.** Buffers and distances would be in degrees, which are wrong (and differently wrong at
  different latitudes).

## Consequences

- Corridor buffers are a plain `ST_Buffer(route, 50)` in metres, and indexed intersection tests are planar and fast.
- No precision is lost reprojecting incoming data.
- Roadwatch is limited to Great Britain, which is where the data comes from anyway.
