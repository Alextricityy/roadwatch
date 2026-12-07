# 12. The live feed: an SNS endpoint in the API, checked before anything is done

- Status: accepted
- Date: 2026-12-07

## Context

DfT publishes Street Manager events as they happen through Amazon SNS: each of its three topics (permits,
activities, section 58s) posts every event to the HTTPS endpoints registered with it, seconds after the event
(`docs/street-manager.md`). Milestone 4 takes the permit events live instead of waiting for the monthly archive.

Facts that shape the endpoint:

- Anyone can post to a public URL. SNS signs each message with a key whose certificate it publishes at
  `SigningCertURL`; the URL is inside the message, so it proves nothing unless it is SNS's own.
- DfT subscribes an endpoint to all three topics, and says to ignore what you don't want. Its example subscriber
  checks the signature but never checks which topic a message came from.
- A new subscription is only live once someone sends a GET to the `SubscribeURL` in SNS's first message, within 3
  days. After that DfT has to be asked again.
- SNS retries a delivery that fails with a 5xx or times out; a 2xx is delivered, and a 4xx isn't retried.
- The feed is all of England: about 34,000 permit events a day, under one a second on average.
- The monthly archive carries every event the feed sent (ADR 0004 made ingest idempotent so the two can overlap).

## Decision

We will take the feed in the existing API at `POST /api/feed/street-manager`, and do nothing with a message until it
passes, in order:

1. It parses as an SNS message, and its `x-amz-sns-message-type` header (if sent) agrees with its `Type`.
2. Its `SigningCertURL` is HTTPS, on the default port, on a host `sns.<region>.amazonaws.com`, and ends in `.pem`;
   only then is the certificate fetched (over TLS, which is what vouches for it) and kept. Its signature verifies
   with that certificate (version 1, SHA-1, as DfT's topics use; version 2, SHA-256, too). Otherwise: 403.
3. Its `TopicArn` is the configured topic (`LiveFeed:TopicArn`, DfT's production permit topic by default).
   Otherwise: 200 and dropped, so the activity and section 58 topics are never confirmed or stored.

Then a subscription confirmation is confirmed straight away, by a GET to its `SubscribeURL` after the same host
check. A notification's `Message` is parsed as a Street Manager event and goes through `EventIngestor`, the same
ingest as the archive, with `source = 'live'`. Works outside `LiveFeed:Authorities` (SWA codes, comma-separated;
production `2114`, as the monthly import) are dropped. An event that can't be read is logged and acknowledged:
sending it again can't help, and the next archive has it. A database error is a 500, so SNS sends it again.

## Alternatives considered

- **A message-validator package.** AWS publishes validators for some languages; for .NET the check is a page of code
  with tests, which keeps the rules visible and adds no dependency.
- **Confirming the subscription by hand** (logging the link). Safer against a wrong topic, but the topic check does
  that job, and a missed 3-day window means asking DfT again.
- **A separate receiver service, or a queue in front of ingest.** ADR 0003 already rejects a broker; at under one
  event a second, writing each event in its own transaction is far within one PostgreSQL's reach. One process on one
  VPS (ADR 0009) stays one process.
- **Checking the certificate chain to Amazon's root.** HTTPS from SNS's own host already establishes it; a chain
  check adds failure modes (intermediate rotation) without stopping anything the host check doesn't.
- **Rejecting old timestamps against replays.** A replayed genuine message only repeats an event, and ingest ignores
  repeats.

## Consequences

- Works update within seconds of DfT, not on the 2nd of the next month. The monthly import still runs: it fills
  anything missed while the API was down or SNS gave up retrying.
- The endpoint is public. Its rate limit (600 a minute per address) only stops one sender making the API fetch
  certificates over and over; genuine SNS traffic comes from many addresses.
- Ingesting one event per request uses the batch ingest with a batch of one: a few milliseconds each. If the feed is
  ever widened to all of England, roads for the new areas still come from the importer (`--roads` loads squares
  near loaded works).
- DfT's documentation shows event types in two casings (`WORK_START` and `work-start`); the archive uses the first.
  Check the first live events, and normalise in `StreetManagerEvent` if the feed differs.
- Registering with DfT and the 3-day confirmation window are steps for a person, after the endpoint is deployed
  (README, "Deploying").
