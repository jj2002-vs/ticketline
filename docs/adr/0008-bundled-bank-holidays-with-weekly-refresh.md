# 0008: UK bank holidays: a bundled snapshot plus a weekly refresh

- **Status:** Accepted
- **Date:** 2026-12-16

## Context

Business-hours SLA timers must skip bank holidays, and the UK has three sets: England and Wales, Scotland, and Northern Ireland. The dates aren't purely rule-based: substitute days and one-off holidays (jubilees, a state funeral, a coronation) are announced by government. GOV.UK publishes them as a free JSON feed (`https://www.gov.uk/bank-holidays.json`) under the Open Government Licence v3.0.

The app has to work where outbound internet is blocked or unreliable, and a bad or missing download must never break due-time calculations.

## Decision

- **Store holidays in PostgreSQL**, unique per (division, date), with their source (`GovUk` or `Manual`). Calendars name the division they follow, and `CalendarProvider` builds a working calendar from the calendar's hours plus its division's holidays, cached and cleared whenever holidays or calendars change.
- **Bundle a snapshot with the app.** It was taken from the feed on 16 December 2026 and covers 2021 to 2029: 253 dates across the three divisions. It's loaded into an empty table at startup, so a fresh install has correct holidays with no network access.
- **Refresh weekly** with a hosted service (`HolidayRefreshService`, `Holidays:*` settings). The first run comes a minute after startup. The download is strict: a configured URL only, a 10-second timeout, a 1 MB response cap, no automatic decompression, and a parser that checks the feed's shape. A feed listing more than 20 holidays in one year for any division is rejected as implausible; the real maximum is 12.
- **Add and correct, never delete.** A refresh inserts new dates and updates the titles of GOV.UK-sourced rows. A failed or rejected download is logged and changes nothing. The attribution required by the licence is in the README.

## Consequences

- Correct holidays from the first start, even offline. Future announcements arrive within a week when the feed is reachable.
- A firewall that blocks `www.gov.uk` costs nothing until the bundled years run out after 2029. Operators can point `Holidays:FeedUrl` at a mirror or turn the refresh off.
- Because nothing is deleted, a holiday that GOV.UK withdrew would stay until removed by hand. That's rare, and much safer than letting a faulty download remove working days.
- GOV.UK lists only the substitute weekday when a holiday falls at a weekend, which matters only for calendars that work weekends ([0006](0006-business-time-sla-engine.md)).

## Alternatives considered

- **Download only, with no snapshot.** A fresh install behind a firewall would have no holidays and silently wrong due times.
- **Compute holidays from rules** (Easter, first and last Mondays). Misses substitute days and one-off holidays.
- **Admins enter holidays by hand.** Error-prone, and easy to forget each year.
- **A commercial holiday API.** Another account, key and dependency for data the government publishes for free.
