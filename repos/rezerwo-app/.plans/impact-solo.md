# REZ-101: Impact analysis (solo)

Date: 2026-12-15. Basis: `.plans/REZ-101-with-lsp.md`, checked against the code of all three projects.
Not used, to keep this analysis independent: `.plans/impact-parallel.md`, `REZ-101-impact.md`, `backup/`.

## Summary

- The production change is small: two files in the API. One new test file and one e2e contract test follow from it.
- `web/` and `rezerwo-reports` need no change in REZ-101.
- **The plan has one gap that can produce wrong counts**: the count query is not limited to the rooms of the office whose week it uses (see [Gap in the plan](#gap-in-the-plan)).
- Two decisions are still open: field name and access. Both change the e2e contract test.
- CI runs neither the .NET tests nor the API contract test, so a green CI would not prove that REZ-101 works.

## Impact by project

| Project | Impact | Change in REZ-101 |
| --- | --- | --- |
| `rezerwo-app/api` | Direct: `GET /rooms` response and query | Yes |
| `rezerwo-app/web` | None at runtime: the client drops unknown fields | No |
| `rezerwo-e2e` | Direct: exact key list of `GET /rooms` | Yes |
| `rezerwo-reports` | Indirect: same metric, different week definition | No |

## Dependencies

```text
offices.time_zone ─┐
TimeProvider ──────┼─> RoomsController.List ─> Room (JSON) ─┬─> web api-client getRooms() ─> BookingPage, AdminPage
FinanceWeek (DLL) ─┤                                        └─> e2e api-rooms.spec.ts (exact keys)
bookings ──────────┘
    └─────────────────> raport_tygodniowy.py ─> bookings_in_week (Monday 00:00 week)
```

### API

- `Room` is built only in `Rooms/RoomsController.cs:35`. `RoomRow` is file-local. Extending them does not affect other routes.
- `TimeProvider` is registered in `Program.cs:10`, and `ApiFactory` replaces it with a fake clock. No DI change is needed.
- Booking create, update and cancel (`Bookings/BookingService.cs`) change the count. There is no cache, so the one-minute freshness requirement in REZ-100 is met.
- Timestamps are written as UTC `DateTime` parameters. The count query must use the same parameter type, as the plan says.
- The index `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` suits a query limited by room. No migration is needed.

### Web

- `getRooms()` (`web/packages/api-client/src/index.ts:76`) is used by both the employee app and the admin panel. Blocking the whole route would break the employee app.
- `mapRoom` (`index.ts:51`) copies selected fields, so the new field does not reach either UI.

### E2E

- `tests/api-rooms.spec.ts:14` compares the exact key list as user 1 (employee).
- The `booking` and `admin` projects use mock data and are not affected.

### Reports

- The report reads the SQLite tables directly, not the API. The schema does not change, so the report keeps working.
- `definicje.md` says other systems showing this metric should give the same results and name the field `bookings_in_week`.

## Places to change

| File | Change | Depends on a decision |
| --- | --- | --- |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3` | New field in `Room` | Name; type and serialization in variant B |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `TimeProvider`, join with `offices`, week bounds, counts | Access |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | New HTTP tests | Access |
| `../rezerwo-e2e/tests/api-rooms.spec.ts` | New key (A), or an extra manager case (B) | Name, access |
| `README.md:109` | Describe who gets the field (B only) | Access |

## Gap in the plan

Step 5 runs one query per office, but its conditions cover only status and time. Each query therefore returns counts for **all** rooms, including rooms of the other office.

If the results are merged into one dictionary, one office's count can overwrite the other's, calculated with the wrong week. At `2026-11-23T05:30:00Z` Warsaw and Lisbon are in different weeks, so the error would be visible.

Fix: limit each query to the office, for example `room_id IN (SELECT id FROM rooms WHERE office_id=@officeId)`.

## Open decisions

### 1. Field name

`bookings_in_week` is required by `definicje.md`, and already used by the report's JSON export and the e2e fixture `occupancy-response.ts`. `weekly_booking_count` appears only in the plans.

Recommendation: `bookings_in_week`. Changing it after release would break consumers.

### 2. Access

REZ-100 rule 9 allows only the manager of the room's office and administrators to see counts, also through the API. `GET /rooms` is public.

Facts that matter for the decision:

- Variant B does not need `[Authorize]`. `UseAuthentication` fills `User` from a valid `X-User-Id` header on public routes too.
- In variant B, a manager who calls `/rooms` without `officeId` gets rooms with and without the field in one response.
- Variant B needs a nullable field, omitted only when it is null. Set this on that one property: a global setting would also remove `equipment: null`, which the contract requires.
- Any signed-in user can already derive the count: `GET /bookings` returns `room_id`, start and status for all bookings (`BookingsController.cs:62`). Variant B follows rule 9, but does not fully hide the information.

Recommendation: variant B, as in the plan. The plan's steps and tests describe variant A, so they must be extended first.

### Source check

OpenWiki (MCP), wiki `workshop`, page `openwiki/week-policy.md`, section `Finance week`, confirms Monday 06:00 local time. A search for the field name and access returned no pages.

## Conflicting week definitions

| Source | Week start | Used by |
| --- | --- | --- |
| OpenWiki, `FinanceWeek.Bounds` | Monday 06:00 | REZ-101 |
| `definicje.md`, `raport_tygodniowy.py` | Monday 00:00 | Weekly report |
| `OccupancyWindow`, `OccupancyCacheKey` | Monday 00:00 | Tests only / nothing |
| e2e `fixtures/occupancy-response.ts` | Monday 00:00 | Nothing |

- The API rejects starts before 08:00 local time, so counts for the **same** week agree. The current week differs only on Monday from 00:00 to 06:00.
- Data inserted outside the API with a Monday start between 00:00 and 06:00 would give different counts.
- The e2e fixture expects 1 booking at `2026-12-13T23:00:00Z`. The 06:00 rule gives 2. Do not use it as the expected result for REZ-101.
- Do not reuse `OccupancyWindow` or `OccupancyCacheKey`, despite their matching names.

Aligning the report is a later part of REZ-100 and needs a decision by the metric's owner.

## Test gaps

### Missing from the plan

| Priority | Gap | Suggested test |
| --- | --- | --- |
| High | Counts mixed between offices | At `2026-11-23T05:30:00Z`, call `/rooms` without `officeId`. Give a Warsaw and a Lisbon room bookings that fall in only one of the two weeks. Check both counts |
| High | Access (variant B) | No header, employee, manager of this office, manager of the other office, administrator |
| High | Field contract for a manager (variant B) | In e2e, add a case for user 7 with `officeId=1`. Otherwise no contract test covers the field |
| Medium | Weeks with a clock change | Use the bounds below |
| Medium | Data written by the API itself | Create a booking with `POST`, check +1, cancel with `DELETE`, check -1. Direct inserts alone would not detect a different date format |
| Medium | Moving from one week to the next | The same room just before and exactly at Monday 06:00 |
| Low | Rescheduling | `PUT` moves a booking to another week and the count drops |

Bounds for weeks with a clock change, in UTC:

| Office | Week from 2026-03-23 | Week from 2026-10-19 |
| --- | --- | --- |
| Warsaw | `03-23T05:00Z` to `03-30T04:00Z` | `10-19T04:00Z` to `10-26T05:00Z` |
| Lisbon | `03-23T06:00Z` to `03-30T05:00Z` | `10-19T05:00Z` to `10-26T06:00Z` |

### Existing gaps

- API tests check only the status of `/rooms` and one room name. Filters, inactive rooms and the field set have no API test.
- The e2e contract test checks keys, not values or types.
- No test compares the API count with the report for the same data.

### CI

`.github/workflows/rooms-ci.yml` runs only the web unit tests and the e2e tests:

- It does not run `dotnet test`, so `WeeklyRoomCountTests` would run only locally.
- It does not set `REZERWO_API_URL`, so `api-rooms.spec.ts` is skipped without a failure.
- It does not run the report tests.

Until this changes, run `./check.sh api` and the contract test against a running API, and record both results in the PR.

## Baseline before the change

| Check | Result |
| --- | --- |
| `dotnet test api/Rezerwo.sln` | 23 of 23 passed |
| `npm run check` in `web/` | Fails: `api-client/src/index.test.ts`, "maps rooms and uses the seeded employee as the default user" |
| `rezerwo-reports` tests | Not verified: `pytest` and `tzdata` are not installed locally |
| `rezerwo-e2e` tests | Not run: packages are not installed |

The web failure exists before REZ-101. It will fail the `Unit` CI job and block `E2E`, regardless of the API change. It was not diagnosed here, because the root `AGENTS.md` defers frontend faults to W5.

## Suggested order

1. Decide the field name and access.
2. Update the plan: the office filter in step 5, the chosen access variant and the missing tests.
3. Implement the API change with its tests.
4. Update the e2e contract test in the same PR and run it against a running API.
5. Leave the admin panel and report alignment to their own tasks in REZ-100.
