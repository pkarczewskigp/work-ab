# REZ-101: Lista zmian w plikach

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`

Wstrzyknij `TimeProvider` do `RoomsController`. Pobierz strefę czasową biura przez projekcję `RoomRow`. Przekaż lokalną datę `DateOnly` z `FinanceWeek.LocalDay(now, zone)` do `FinanceWeek.Bounds(day, zone)`. Przelicz zwrócone lokalne granice na UTC i dopiero wtedy porównaj je z `starts_at_utc`. W poniedziałek przed 06:00 czasu lokalnego użyj granic poprzedniego tygodnia. Zaktualizuj istniejący typ odpowiedzi `Room` zwracany przez `List`.

## Zmień `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `weekly_booking_count` do `Room`. Nie zmieniaj typów używanych przez pozostałe trasy.

## Dodaj `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Użyj stałego zegara `2026-11-23T05:30:00Z` dla Warszawy i Lizbony. Sprawdź obie granice tygodnia (poniedziałek 06:00 czasu lokalnego), anulowane rezerwacje, liczniki zerowe i oba filtry sal.

## Zmień `repos/rezerwo-e2e/tests/api-rooms.spec.ts`

Dodaj nowe pole do oczekiwanego zestawu pól `GET /rooms`. Test porównuje dokładną listę kluczy, więc bez tej zmiany nie przejdzie.
