# Fixtures

Real events from DfT's Street Manager open data archive (`permit/2026/11.zip`), Open Government Licence v3.0.
They hold works data only: no personal data fields.

- `lifecycle-*.json`: every November event for one piece of works, `RF102BT0501000034598`. It's a major council
  road closure on High Street, Godshill, from 2 Nov 2026 to 2 Feb 2027. The permit alteration moves the works point.
  The "current traffic management" updates show the road reopening on Friday afternoons
  (`no_carriageway_incursion`) and closing again on Monday mornings (`road_closure`).
- `polygon-169389567.json`: a road closure on Roud Road, Godshill, whose location is a polygon. It has a start time
  and an end date with no end time.

- `roads-godshill.geojson`: the 406 OS Open Roads links in a 5.5 by 4.5 km box around Godshill (British National
  Grid, coordinates to 0.1 m), from the October 2026 release. Contains OS data © Crown copyright and database right
  2026, Open Government Licence v3.0. Used to test routing along the A3020 through the village.

- `codepoint-sample.csv`: six lines copied unchanged from OS Code-Point Open (October 2026 release, `Data/CSV/po.csv`,
  `b.csv` and `ab.csv`). Three Godshill-area postcodes inside the roads box (`PO38 3HN` in the village, `PO38 3LR`
  towards Rookley, `PO38 3AA` towards Shanklin), `PO30 1AE` in Newport outside it, `B1 1AY` for a short outward code,
  and `AB43 1AJ`, which has no location (quality 90). Contains OS data © Crown copyright and database right 2026;
  Contains Royal Mail data © Royal Mail copyright and database right 2026; Contains National Statistics data © Crown
  copyright and database right 2026.

- `opennames-sample.csv`: eleven lines copied unchanged from OS Open Names (October 2026 release, `Data/SZ48.csv`,
  `SU40.csv` and `ST28.csv`). Newport on the Isle of Wight (a town) and Newport in Wales (a city, listed as
  "Casnewydd" with "Newport" as its English name), Southampton, Cowes, East Cowes and Godshill; Newport Road in Cowes
  twice (the whole road and a section of it); East Cowes Ferry Terminal; Medina College, whose type is a quoted list
  ("Further Education,Secondary Education"); and the postcode `PO30 1AE`, which is skipped. Contains OS data ©
  Crown copyright and database right 2026.
- `osm-sample.json`: eleven OpenStreetMap elements from Geofabrik's Isle of Wight and Hampshire extracts (December
  2026), tags copied unchanged, positions to OSM's 7 decimal places, written out with OsmSharp. Three Red Funnel ferry terminals
  (`Red Funnel`, `Red Funnel Terminal 1` in Southampton, and `Cowes Red Jet Terminal`, a building, operator Red
  Funnel), a café run by Red Funnel (`Steam`), McDonald's in Newport (two nodes) and Ryde (a building), and two that
  aren't places: a bus stop called "Red Funnel Terminal" and the terminal's marshalling yard (land use). From
  Hampshire, IKEA Southampton (a building, shop=furniture) and its multi-storey car park, a multipolygon also named
  "IKEA". Ways carry their nodes' positions, and the multipolygon its outer ways' positions in turn. © OpenStreetMap contributors, Open Database Licence.

To add more, copy members out of an archive zip unchanged (`unzip -p permit/2026/11.zip '<member>' > file.json`).
