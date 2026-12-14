# Street Manager open data: what it actually sends

Every permit for street and road works in England goes through DfT's Street Manager, and DfT publishes a subset as
open data under the Open Government Licence v3.0. This page records what Roadwatch relies on, with what was observed
in the real data (the November 2026 permit archive) where it differs from the documentation.

## Two ways in

| | Live feed | Monthly archive |
| --- | --- | --- |
| How | Amazon SNS pushes each event to an HTTPS endpoint you register ([docs](https://department-for-transport-streetmanager.github.io/street-manager-docs/open-data/), [registration](https://www.gov.uk/guidance/find-and-use-roadworks-data)) | `https://opendata.manage-roadworks.service.gov.uk/{permit\|activity\|section_58}/{yyyy}/{mm}.zip` |
| Sign-up | Yes: accept the terms, confirm the subscription within 3 days | None |
| Format | SNS envelope; its `Message` is the event JSON | One JSON event per zip member, the same event shape |
| Must do | Verify the SNS signature; check the `TopicArn` | Nothing |
| When | Seconds after the event | Each month appears on the 1st of the next, around 08:00–10:00 UTC |

Roadwatch builds on the archive first (milestone 1) and adds the live feed in milestone 4. Both go through the same
ingest, which is idempotent and order-independent (ADR 0004), so they can overlap.

## The live feed, as documented

These are DfT's [open data](https://department-for-transport-streetmanager.github.io/street-manager-docs/open-data/)
page and its example subscriber, as of 2026-12-07. Roadwatch registered on 2026-12-09 and live events have arrived
since (`/api/summary`'s `latestEvent` minutes old); the points below that haven't been checked against real
messages yet are still marked as documented.

- Three topics, all in `eu-west-2`: `arn:aws:sns:eu-west-2:287813576808:prod-permit-topic`, `…:prod-activity-topic`
  and `…:prod-section-58-topic`. There is no test topic: every subscription gets production events. The
  registration form lets you choose topics (observed 2026-12-09): Roadwatch registered for the permit topic only,
  and takes only that topic anyway (ADR 0012).
- The first message on each topic is a `SubscriptionConfirmation`; its `SubscribeURL` must be called within 3 days.
- `SignatureVersion` is `1` (RSA with SHA-1); certificates come from `https://sns.eu-west-2.amazonaws.com/…pem`.
- A notification's `Message` is the event JSON as a string, the same shape as an archive member. Its
  `MessageAttributes` (`area`, `ha_org`, `activity_type`, `promoter_org`, `usrn`) are for SNS filter policies;
  Roadwatch filters on the event's own `highway_authority_swa_code` instead.
- The documentation's examples spell event types two ways (`WORK_START` and `work-start`). The archive uses capitals.

## Volume (permit topic, November 2026)

- **1,028,446 events** in a 993 MB zip (ZIP64; every member deflated with a data descriptor). About 34,000 a day.
- 158 highway authorities. The biggest are Essex (30,649), Kent (30,419) and Hampshire (26,150).
  **Isle of Wight Council is SWA code `2114`** with 2,385 events.
- Event types: permit submitted 268,799; granted 208,592; work stop 184,373; work start 183,773; alteration granted
  96,213; cancelled 50,511; refused 31,041; start/stop reverted 3,163; revoked 1,297; current traffic management
  updated 684.
- Reading and parsing the whole month with `ZipArchive` takes about 20 s on a laptop.

## The event

```json
{ "event_reference": 168382421, "event_type": "WORK_START", "object_type": "PERMIT",
  "object_reference": "RF102BT0501000034598-02", "event_time": "2026-11-04T08:02:27.345Z", "version": 1,
  "object_data": { "work_reference_number": "...", "works_location_coordinates": "POINT(453094 81672)", ... } }
```

- **Every permit event carries the whole permit**, so a work's current state is its latest snapshot (ADR 0004).
- `event_reference` is unique; it's the event log's key.
- A work can have several permits (`-01`, `-02` …). Roadwatch keys works by `work_reference_number` and keeps the
  latest snapshot, whichever permit it came from.
- There are no personal data fields, so real events can be committed as test fixtures.
- DfT says the format may change without notice, so Roadwatch reads only the properties it needs and stores the
  original JSON.

## Where the documentation and the data disagree

**Locations are WKT, not GeoJSON.** The [JSON schema](https://department-for-transport-streetmanager.github.io/street-manager-docs/api-documentation/json/event-notifier-message.json)
describes `works_location_coordinates` as GeoJSON in British National Grid. The data sends WKT:
`POINT(453094 81672)`, `LINESTRING(...)`, `POLYGON((...))`, in British National Grid (EPSG:27700) metres. On the
island in November: 1,887 points, 458 lines and 40 polygons.

**Every timestamp is a real UTC instant.** In summer a date arrives as `2026-08-14T23:00:00Z`, which is 00:00 BST
on 15 August, and a time as `2026-08-15T06:00:00Z`, which is 07:00 BST (checked against the July 2026 activity
archive). So:

- A date alone means that UK day. An **end** date with no time means "until the end of that UK day", so the planned
  window ends at the next UK midnight. That day can be 23 or 25 hours long.
- A time, when given, is the moment itself and wins over its date.
- `00:00:00` is explicitly midnight; a null time is "not given" (per DfT).
- About half the island's permits put a time inside the "date" field and leave the time null. That value is used as
  the instant it is.

This is `PlannedWindow` in `Roadwatch.Core`, covered by `PlannedWindowTests`.

## Planned isn't the whole story

`current_traffic_management_type` changes during the works. The High Street, Godshill closure (the test fixtures) is
planned as a road closure from 2 November to 2 February. Its updates show the road reopening on Friday afternoons
(`no_carriageway_incursion`) and closing again on Monday mornings (`road_closure`). Roadwatch rates impact from the
current type when there is one, else the planned one.
