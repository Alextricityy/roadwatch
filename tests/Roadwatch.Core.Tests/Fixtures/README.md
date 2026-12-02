# Fixtures

Real events from DfT's Street Manager open data archive (`permit/2026/11.zip`), Open Government Licence v3.0.
They hold works data only: no personal data fields.

- `lifecycle-*.json`: every November event for one piece of works, `RF102BT0501000034598`. It's a major council
  road closure on High Street, Godshill, from 2 Nov 2026 to 2 Feb 2027. The permit alteration moves the works point.
  The "current traffic management" updates show the road reopening on Friday afternoons
  (`no_carriageway_incursion`) and closing again on Monday mornings (`road_closure`).
- `polygon-169389567.json`: a road closure on Roud Road, Godshill, whose location is a polygon. It has a start time
  and an end date with no end time.

To add more, copy members out of an archive zip unchanged (`unzip -p permit/2026/11.zip '<member>' > file.json`).
