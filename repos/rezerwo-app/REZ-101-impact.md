# REZ-101: Impact of the week start change

Checked on 2026-12-15 against commit `7a288a0`. No code was changed.

**The change:** the week starts on Monday at 06:00 office time instead of Monday at 00:00.
Before 06:00 on Monday, the previous week is still running.

## Summary

- REZ-101 as planned changes only `GET /rooms`. It breaks one existing test, and the cause is the new field, not the week start: `rezerwo-e2e/tests/api-rooms.spec.ts`.
- If the 06:00 rule is also applied to existing week code, three more tests fail: one in the API and two in the reports.
- CI catches none of these failures. It runs only web unit tests and Playwright without the API.
- Counts for the same week differ only for bookings that start on Monday between 00:00 and 06:00. The API rejects such bookings.
- The "current week" differs every Monday between 00:00 and 06:00, whatever the bookings are.

## Conflicting sources

| Source | Week start |
|---|---|
| OpenWiki, `workshop`, `openwiki/week-policy.md`, section `finance-week` | Monday 06:00, office time |
| `rezerwo-reports/definicje.md`, sections `Week` and `Bookings in a week` | Monday 00:00, office time |

`.plans/REZ-101.md` uses OpenWiki. REZ-100 also requires the counter and the weekly report to show the same number, so the conflict has to be resolved there.

## How to read the tables

- **Direct**: changes as part of REZ-101.
- **If aligned**: stays on 00:00 after REZ-101. Changes only if someone applies the 06:00 rule there too.
- **None**: looks week-related, but does not depend on the week start.

# Findings

Confirmed by reading the code or by running it. Paths are relative to each repository.

## 1. rezerwo-app

| File | Symbol | Impact | Effect |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14` | `RoomsController.List` | Direct | Gets the new count. Today it has no week logic, no `TimeProvider` and no office time zone. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3` | `Room` | Direct | Gets the new field. Only `List` uses this type. |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds` | Direct | Already returns Monday 06:00 as local time (`Kind=Unspecified`). It takes only a date, so before 06:00 on Monday it returns the week that has not started yet. The caller must step back 7 days. |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5` | `OccupancyWindow.ForOffice` | If aligned | Returns Monday 00:00. Only its test calls it. Using it in REZ-101 would give the wrong week. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10` | `Office_local_midnight_rotates_the_bucket` | If aligned | **Fails.** It expects the week to change at local midnight. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:7` | `OccupancyCacheKey.ForOffice` | If aligned | The key changes on Monday by date. Between 00:00 and 06:00 it would name the new week while the count is for the old one. No callers, no tests. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7` | `BookingExportKey.Build` | If aligned | Uses the ISO week of the local date. A Monday 00:00-06:00 booking gets the new week's key. No callers, no tests. |
| `web/apps/admin/components/occupancy-caption.ts:7` | `occupancyCaption` | If aligned | Shows Monday-Sunday based on a date only. Before 06:00 on Monday it would describe the new week. No callers, no tests. |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:47` | `Availability` | None | Uses `FinanceWeek.LocalDay` and `FollowingMidnightUtc`, which are about days. Must stay on midnight. |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs:41,119` | `Create`, `Update` | None | Reject starts before `opens_at` (08:00 in the seed). This is why bookings made through the API never fall between 00:00 and 06:00. |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:8` | `SeedAsync` | None | Seeds bookings at 09:00-15:00 UTC, so none fall between the two boundaries. |
| `api/src/Rezerwo.Api/Billing/BillingService.cs:72,102` | `FindCenters`, `LoadBookings` | None | Group by UTC month. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | None | Adds 7 days to a date. |
| `api/src/Rezerwo.Api/Maintenance/AuditRetention.cs:7` | `CanDelete` | None | Rolling 28 days. |
| `web/packages/api-client/src/index.ts` | `mapRoom` | None | Ignores unknown fields, so the new field does not reach the UI. |

## 2. rezerwo-e2e

| File | Symbol | Impact | Effect |
|---|---|---|---|
| `tests/api-rooms.spec.ts:3` | `GET /rooms zwraca uzgodniony zestaw pól sali` | Direct | **Fails** until the new field is added to the exact key list. The week start itself does not matter. Runs only when `REZERWO_API_URL` is set. |
| `tests/fixtures/occupancy-response.ts:1` | `occupancyAt`, `occupancyResponse` | If aligned | Time is Monday 00:00 in Warsaw and the expected count is 1. Under the 06:00 rule both bookings fall in the week still running, so the count is 2. No spec imports it. |
| `tests/fixtures/admin-kpi.json:7` | `nextGroupAt` | If aligned | `2027-01-04T00:00:00+01:00` would become `06:00`. No spec imports it. |
| `tests/support/booking-summary.ts:1` | `ledgerBucket` | If aligned | Returns the Monday of a date, with no time. It cannot express the 06:00 boundary. No spec imports it. |
| `tests/fixtures/finance-csv.ts:7` | `financeCsv` | None | The example asks for a Thursday, which is in the same week under both rules. No spec imports it. |
| `tests/fixtures/dashboard-calendar.ts:3` | `firstDayOfWeek` | None | The first day is still Monday. |
| `tests/fixtures/recurring-booking.ts:1` | `weeklySeries` | None | Repeats every 7 days. |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | all tests | None | Run on sample data and do not show a weekly count. |

## 3. rezerwo-reports

| File | Symbol | Impact | Effect |
|---|---|---|---|
| `raport_tygodniowy.py:20` | `_week_bounds` | If aligned | Uses Monday 00:00. This is the main place to change in the report. |
| `raport_tygodniowy.py:63` | `rows_for_report` | If aligned | Picks the current week from the local date. Changing only `_week_bounds` is not enough: before 06:00 on Monday it would pick the week that has not started. |
| `tests/test_raport.py:65` | `test_boundary_and_dst_week_end_are_local_boundaries` | If aligned | **Fails** at line 70. It expects the week to end at midnight. |
| `tests/test_raport.py:43` | `test_report_shows_new_week_at_0030_on_monday_office_time` | If aligned | **Fails** at line 54 under the full rule. **It still passes if only `_week_bounds` is changed**, so it does not reveal an incomplete fix. |
| `definicje.md:5,9` | `Week`, `Bookings in a week` | If aligned | The definition says 00:00 and contradicts OpenWiki. |
| `sql/office_utilization.sql:3` | `date_trunc('week', ...)` | If aligned | Groups from Monday 00:00. Monday 00:00-06:00 bookings land in the new week. |
| `sql/manager_digest.sql:2` | `cutoff.date_from` | If aligned | Works on daily totals, so it cannot split Monday at 06:00. Needs different input data. |
| `sql/room_history.sql:3` | `strftime('%Y-P%W', ...)` | If aligned | Same limit: daily totals only. |
| `exports/finance_partition.py:7` | `partition_key` | If aligned | Takes a date with no time. The caller would have to pass the correct business day. No callers except its test. |
| `tests/test_export_contract.py:6` | `test_first_batch_after_holiday_rotates_partition` | If aligned | Passes as long as `partition_key` keeps working on dates. It does not check the hour. |
| `exports/rolling_activity.py:4` | `last_week_activity` | None | Rolling 7 days. |
| `sql/data_freshness.sql:3` | `seen_last_week` | None | Rolling 7 days. |

## 4. CI

`.github/workflows/rooms-ci.yml` (workshop root) runs `vitest` and Playwright. It does not run `dotnet test` or `pytest`, and does not set `REZERWO_API_URL`. All four failing tests above are therefore invisible in CI.

## What was run

On a temporary copy of the tracked files, outside the repository:

| Check | Midnight (today) | 06:00 |
|---|---|---|
| API tests, `OccupancyWindow` changed | 23 of 23 pass | 22 pass, 1 fails |
| Report tests, only `_week_bounds` changed | 7 of 7 pass | 6 pass, 1 fails |
| Report tests, full rule | 7 of 7 pass | 5 pass, 2 fail |
| `FinanceWeek.Bounds` for Warsaw and Lisbon | - | Returns Monday 06:00 local time |

Report tests were called by a small script instead of `pytest`. Web and Playwright tests were not run; their rows come from reading the code.

# Assumptions

Not confirmed. Check before relying on them.

1. **Bookings between 00:00 and 06:00 may exist.** Data imported directly into the database, or an office with earlier opening hours, would make the API and report counts differ. Local databases were not read.
2. **Code without callers may be used elsewhere.** "No callers" covers only these three repositories.
3. **The SQL files probably run outside this application.** `room_occupancy_day`, `booking_fact` and `room_source` are not defined in any of the three repositories, and `office_utilization.sql` uses PostgreSQL syntax. Their owner and data source are unknown.
4. **Unused fixtures may be meant for future tests.** If so, `occupancy-response.ts` and `admin-kpi.json` would carry the old rule into them.
5. **Finance keys may need to stay as they are.** Changing `BookingExportKey` or `partition_key` could move already exported data to another period. No source says whether the 06:00 rule applies to them.

# Open questions

1. Should the weekly report move to 06:00 together with REZ-101 or later? Until then, the API and the report show different current weeks on Monday between 00:00 and 06:00.
2. Does the 06:00 rule also apply to export keys, SQL reports and the cache key?
3. What does `--tydzien` mean for a Monday date: the week starting that day at 06:00?
4. Field name: the plan uses `weekly_booking_count`, `definicje.md` requires `bookings_in_week`. Already listed in the plan; it decides the expected key in `api-rooms.spec.ts`.
