# 11. Search place names in our own database, from OS Open Names and OpenStreetMap

- Status: accepted
- Date: 2026-12-07

## Context

ADR 0010 let people type a postcode for each end of a route. People also know places by name: a town, a street,
"Red Funnel" for the ferry, "McDonald's" for the one by the retail park. They expect a search box that suggests
places as they type, nearest first.

Whatever is typed has the same exposure as a postcode, and with the map's position alongside it says even more about
where someone is. ADR 0008 and ADR 0010 keep that out of third parties' hands, so search has to run in our own
database too.

## Decision

**Place names come from two open datasets, loaded into one `places` table and searched with PostgreSQL trigrams.**

- **OS Open Names** (Open Government Licence, quarterly, ~100 MB): every named place in Great Britain: cities, towns,
  villages, suburbs, streets, stations, schools, hospitals, ferry terminals, hills, woods. We keep everything but its
  1.7 million postcodes, which Code-Point Open already gives us with better positions: 1.3 million places.
  Places with an English and a Welsh or Gaelic name show the English one and are found by both.
- **OpenStreetMap** (Open Database Licence), from Geofabrik's England extract (~1.7 GB, updated daily): named shops,
  cafés, pubs, fast food, offices, attractions, stations and the like (`OsmPlaces`), found by their brand, operator and
  other names as well as their name, so "red funnel" finds the cafés Red Funnel runs and "mcdonalds" finds a
  McDonald's tagged only with its brand. Nodes, ways and multipolygons (St Mary's Hospital, Osborne House) are read;
  a way or multipolygon is placed at the average of its outline's points. England only, because the works are:
  707,000 places.
- The importer's `--places` step loads both and replaces the table in one transaction. It reads the OSM extract with
  OsmSharp in three passes (nodes, then the ways' nodes, then the multipolygons' ways' nodes), holding only the ids and
  positions it needs.
- Search text is lower-case words with accents, apostrophes and punctuation gone (`PlaceText.Key`), the same in C#
  for what's stored and what's typed. A place matches when every typed word starts one of its words
  (`search LIKE '% word%'`, served by a GIN trigram index). Results are names that start with what's typed, then names
  with all the words, then places found by another name; within each, nearest the map's centre first, with
  settlements reaching further (a divisor: city 100, town 30, village 8), the exact name a little further and car parks
  less far, so a city 30 km away comes before a street 3 km away. A road OS lists in sections shows once, and a shop
  beats the car park OSM names after it ("IKEA"). Searches take 5 to 40 ms; a common three-letter start ("the") up
  to 260 ms.
- Each result says what it is and where: "Fast food in Newport". OS gives the town or county; for an OSM place without
  an address, the search names the nearest settlement.
- `POST /api/places {"query": "red funnel", "near": [lon, lat]}` returns up to eight places. A full postcode returns
  that postcode. POST and `no-store` like `/api/postcodes`, with its own rate limit (180 a minute) because it runs as
  people type. The web app's start and destination fields are comboboxes over it.

## Alternatives considered

- **A hosted geocoder** (Nominatim's public server, Google, Mapbox, OS Places). Easy and good, but every keystroke and
  the map position would go to a third party, undoing ADR 0008. Nominatim's public server also forbids autocomplete.
- **Self-hosted Nominatim or Photon** for GB. Better matching and addresses, but tens of GB of disk and several GB of
  memory: more than the whole VPS (ADR 0002).
- **Overpass API** for the OSM places. No 1.7 GB download, but the public servers were unreliable (502 and 504 from
  three of them while this was built), and an import shouldn't depend on a shared service's mood.
- **Full-text search (tsvector)** instead of trigrams. It handles stemming we don't want for names and doesn't do
  prefixes as you type without extra work; trigrams do both and tolerate apostrophes and spacing once keys are
  normalised.
- **Postgres's `unaccent` and SQL normalisation.** One less place to normalise, but C# already has to normalise for
  OS and OSM, and one implementation is easier to keep in step than two.

## Consequences

- One more import step after deploying (`--places`), repeated when it's worth picking up new shops and renames (OS
  every quarter; OSM changes daily). It downloads 1.8 GB into the cache and takes under three minutes (2,013,744
  places in 162 s, 1.07 GiB peak in the API's container); searches wait while it runs.
- The table and its index take 400 MB.
- The footer and README credit OpenStreetMap contributors (ODbL) alongside OS. Storing and searching the data is a
  "Produced Work" use; the table itself isn't published.
- No addresses: England's address data isn't open. A house is found by its postcode and dragged on the map.
- Matching is by word prefix. Added 2026-12-22: when nothing matches and five or more characters are typed, trigram
  word similarity (`<%`, 0.6 or more) finds the nearest spelling, most alike first ("macdonalds" finds McDonald's).
