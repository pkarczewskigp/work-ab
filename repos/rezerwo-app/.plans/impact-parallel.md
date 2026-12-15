# REZ-101: Impact map across three projects

Date: 2026-12-15. Analysed plan: `.plans/REZ-101-with-lsp.md`.

Method: three parallel read-only agents, one per project. The key findings were then checked against the source. The earlier analysis in `REZ-101-impact.md` was not read.

Evidence labels:

- **Code**: read in the source.
- **Run**: confirmed by running something.
- **Inference**: follows from the code, but was not run.

## Summary

| Project | Must change | Main risk |
| --- | --- | --- |
| `rezerwo-app` | 2 production files, 1 new test file | Access rule 9 is not met by variant A, and variant B needs steps the plan does not describe |
| `rezerwo-e2e` | 1 file under variant A, none strictly required under variant B | The contract test is not run by CI |
| `rezerwo-reports` | Nothing | Its definitions promise the same week and field name as the API |

Three things to settle before implementation:

1. The two open decisions: field name and access.
2. `./check.sh` and CI baseline: one web unit test already fails without REZ-101.
3. Who runs the `GET /rooms` contract test, because CI does not.

## Dependency map

```text
bookings, rooms, offices (SQLite)
  |
  +-- RoomsController.List --> GET /rooms   <== REZ-101 adds the field here
  |     +-- web/packages/api-client (mapRoom drops unknown fields)
  |     |     +-- booking app
  |     |     +-- admin app
  |     +-- rezerwo-e2e/tests/api-rooms.spec.ts (exact key list)
  |
  +-- raport_tygodniowy.py (reads the DB directly, no API call)
        +-- bookings_in_week in the JSON export

definicje.md -- documented contract, not enforced by any test --> GET /rooms
```

## Open decisions and their effect

### Field name

| Name | `rezerwo-app` | `rezerwo-e2e` (variant A) | `rezerwo-reports` |
| --- | --- | --- | --- |
| `bookings_in_week` | Property, mapping, new tests | First key in the sorted list, before `capacity` | Matches `definicje.md:23` |
| `weekly_booking_count` | Same | Last key, after `office_id` | Contradicts `definicje.md:23`; amend it or record an exception |

Recommendation: `bookings_in_week`. It costs the same and keeps the documented contract.

### Access

| | Variant A: everyone | Variant B: manager of the room's office and admin |
| --- | --- | --- |
| REZ-100 rule 9 | Not met | Met for this field |
| Response model | `int` | `int?`, omitted when null |
| Controller | Clock, time zone, bounds, counts | Same, plus a check for each room |
| Employee contract test | Must change | Stays the same, but only proves the field is hidden |
| Extra tests | None | Access matrix |

Recommendation: variant B, as in the plan. The plan's steps and tests describe variant A, so B needs these additions:

- **Omit the field, do not return `null`.** The API has no custom JSON options (`Program.cs:17`), so a plain nullable property would appear as `null` and break the employee contract test. (Inference)
- **Do not ignore nulls globally.** That would also remove `equipment: null`, which the contract requires. Use a setting on this property only. (Inference)
- **Expect mixed responses.** A Warsaw manager who calls `/rooms` without a filter gets the field only for Warsaw rooms. (Inference)
- **Keep the route open.** The employee app uses it. Identity is available when the header is valid, even without `[Authorize]`. (Code)
- **Reuse the existing rule.** `AdminRoomsController.cs:64` has the same office check in the private method `AllowedOffice`. Its route limits access by role; here the manager role must be checked as well. (Code)
- **Know the limit.** `GET /bookings` gives every signed-in user the room, times and status of all bookings (`BookingsController.cs:61-71`). An employee can still work out the count. (Code)

## `rezerwo-app`

### Must change

| File | Change |
| --- | --- |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | New field in `Room` |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `TimeProvider`, `time_zone` in `RoomRow`, week bounds, counts |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | New tests |

### Corrections to the plan's steps

- **Step 5 has no room or office filter.** A query run for one office would count every office's rooms with that office's bounds. If the results are merged, counts can be wrong. Add `room_id IN (...)` or join `rooms`. This also lets SQLite use the existing index `ix_bookings_room_time`. (Code; index use checked by an agent in a separate probe)
- **Step 3:** the order of `RoomRow` parameters must match the `SELECT` columns, otherwise Dapper throws. (Agent probe)

### No change needed

- **Migrations and `.csproj`:** the data and the DLL reference already exist.
- **`web/`:** `mapRoom` copies selected fields only. The UI is a separate ticket.
- **Other routes:** `Room` is built only in `RoomsController.List`.

### Similar code that must not be reused

| Code | Why not |
| --- | --- |
| `Rooms/OccupancyWindow.cs` | Week starts Monday 00:00; used only by tests |
| `Maintenance/OccupancyCacheKey.cs` | Key by Monday date, wrong before 06:00; no callers |
| `Billing/BookingExportKey.cs` | ISO week; no callers |
| `web/apps/admin/components/AdminPage.tsx:28` | Counts all confirmed bookings with no week limit, so it will differ from the new field |

## `rezerwo-e2e`

### Must change

- `tests/api-rooms.spec.ts:14-22`: add the field under variant A. Under variant B keep the employee list and add manager and admin cases.

### No change needed

- `admin-rooms.spec.ts` and `booking.spec.ts` use mock data by default and never call `GET /rooms`. The later UI ticket will affect the column check at `admin-rooms.spec.ts:11`.
- Nothing imports the files in `tests/fixtures/` and `tests/support/`.

### Watch out

- `tests/fixtures/occupancy-response.ts` contains `bookings_in_week: 1`, but uses the Monday 00:00 rule. Under the 06:00 rule the same data gives 2. Do not use it as expected data.
- The `api` test project exists only when `REZERWO_API_URL` is set (`playwright.config.ts:23`).

### Merge order

| First merged | Variant A | Variant B |
| --- | --- | --- |
| API | Contract test fails: extra key | Employee test passes |
| E2E | Contract test fails: missing key | New manager test fails until the API is merged |

Put both changes in one pull request.

## `rezerwo-reports`

Nothing has to change for either decision. The report reads the database directly and the schema stays the same.

### Week definitions

| Source | Week start | Other differences from REZ-101 |
| --- | --- | --- |
| Plan, citing OpenWiki | Monday 06:00, office time | Reference |
| `raport_tygodniowy.py`, `definicje.md` | Monday 00:00, office time | None |
| `sql/office_utilization.sql` | Monday 00:00, office time | All weeks; no zero rows |
| `sql/manager_digest.sql` | Monday, date passed in | No status filter in the query |
| `sql/room_history.sql` | Monday, splits at New Year | No status filter in the query |
| `sql/data_freshness.sql`, `exports/rolling_activity.py` | Rolling 7 days | Do not count bookings |

The OpenWiki source was not re-read for this map.

### When the report and the API disagree

- **Current week:** on Monday from 00:00 to 06:00 office time they show different weeks. This matches the plan.
- **Same week:** only for bookings that start on Monday from 00:00 to 06:00. The API rejects such starts with the seeded opening hours (08:00). Direct database writes or an office that opens before 06:00 would break this.

The plan's reason is not exact. The API compares only the time of day of the start and the end, not whether they fall on the same day (`BookingService.cs:40-44`). A booking from 23:00 to 07:00 would pass the hours check. The conclusion still holds, because only the start is counted.

`definicje.md:3` promises that other systems give the same results. Recording the 06:00 difference there needs a decision from its owner. Full alignment is later work in REZ-100.

## Test gaps

### Missing from the plan

| Gap | Where to add it | Priority |
| --- | --- | --- |
| Variant B: employee, own manager, other manager, admin, no header; field absent, not `null` | API tests | High, if B is chosen |
| One request without a filter that checks both offices, each with its own bounds | API tests | High |
| Weeks with a clock change (167 h and 169 h) | API tests | Medium |
| `now` exactly at Monday 06:00, and on Sunday | API tests | Medium |
| Filter that matches no rooms | API tests | Low |
| Count after creating, moving and cancelling through the API | API tests | Low |
| Field is a non-negative integer | E2E contract test | Low |

Monday before 06:00 is already planned (Lisbon, 05:30).

### Already missing in existing tests

- **API:** `HttpSmokeTests.cs` checks only the status or the names and ids from `/rooms`, so a wrong count would pass. The `equipment` filter and inactive rooms have no test.
- **E2E:** only key names are checked, not values or types.
- **Reports:** only Warsaw is tested. The `sql/` files have no tests.
- **Across projects:** no test compares the report with the API, in numbers or in field name.

### Keep exact counts out of E2E

The running API uses the system clock, and seed data is created only for an empty database. Counts depend on the day the database was seeded. Use API tests with `ApiFactory` and its fake clock.

## Problems that exist before REZ-101

| Problem | Evidence | Effect |
| --- | --- | --- |
| `web/packages/api-client/src/index.ts:52` looks up the office by `officeId`, but the API sends `office_id` | Run: `vitest` gives 1 failed, 7 passed (`index.test.ts`, expected `Warszawa`, got `1`) | CI job `unit` fails, so `e2e` is skipped. In API mode the admin panel shows no rooms |
| `AdminPage.tsx:11` divides the rate by 1000, while `admin-rooms.spec.ts:23` expects `120 zł/h` for 12000 | Code, E2E not run | The admin E2E test should fail once it runs |
| `.github/workflows/rooms-ci.yml` runs no .NET tests and does not set `REZERWO_API_URL` | Code | Passing CI says nothing about REZ-101 |

These are outside REZ-101. Fix them separately so that the baseline is green.

## Suggested order

1. Decide the field name and the access variant.
2. Update the plan: the step 5 filter, and the variant B steps and tests if B is chosen.
3. Fix the existing web failures in a separate change.
4. Implement the API change, its tests and the E2E contract change in one pull request.
5. Run `./check.sh api`, then the E2E contract test by hand with `REZERWO_API_URL` set.

## Open questions

1. Field name: `bookings_in_week` or `weekly_booking_count`?
2. Access: variant A or B? If B, is it acceptable that `GET /bookings` still reveals the data?
3. Should CI run the .NET tests and the API contract test?
4. Should `definicje.md` mention the 06:00 difference now or during alignment in REZ-100?
5. Are bookings across midnight intended?
6. Who runs the `sql/` and `exports/` files, and on which database? Their tables are not in the app's migrations.

## Not verified

- The .NET tests and the E2E tests were not run.
- `FinanceWeek` results and clock-change weeks were checked by an agent in a separate probe, not in the application.
