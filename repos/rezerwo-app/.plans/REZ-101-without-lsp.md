# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana bez LSP)

Status: szkic sprawdzony z kodem, dwie decyzje otwarte

Podstawa: `.plans/REZ-101.md` i `.plans/REZ-101-changes.md`. Oba pliki pozostają bez zmian.

## Wynik weryfikacji

Główny algorytm jest poprawny. Potwierdził to prototyp zbudowany na kopii kodu poza repozytorium. Poprawki dotyczą zapytania SQL, przygotowania testów i uruchamiania testu kontraktu.

### Potwierdzone

| Założenie planu | Dowód |
|---|---|
| `LocalDay(DateTimeOffset, TimeZoneInfo)` zwraca lokalną datę `DateOnly` | dekompilacja `api/lib/Rezerwo.Finance.Weeks.dll` |
| `Bounds(DateOnly, TimeZoneInfo)` zwraca `(DateTime start, DateTime endExclusive)`: poniedziałek 06:00 czasu lokalnego, `Kind=Unspecified` | dekompilacja; strefa jest tylko sprawdzana pod kątem `null`, metoda nie przelicza na UTC |
| W poniedziałek przed 06:00 trzeba cofnąć datę o 7 dni | `Bounds` nie zna godziny; prototyp dał poprawny wynik dla Lizbony |
| `TimeProvider` można wstrzyknąć do kontrolera | `Program.cs:10` rejestruje go jako singleton, `ApiFactory` podmienia go na `Clock` |
| Rozszerzenie `Room` nie zmienia innych tras | typ jest używany tylko w `RoomsController.List` |
| Frontend nie wymaga zmian | `mapRoom` w `web/packages/api-client/src/index.ts` pomija nieznane pola |
| Reguła tygodnia | OpenWiki (MCP), wiki `workshop`, `openwiki/week-policy.md`, sekcja `finance-week`, ponowny odczyt 2026-12-15 |

### Poprawione

1. **Brak strefy w zapytaniu.** `List` czyta dziś tylko tabelę `rooms`. Strefa jest w `offices.time_zone`, więc potrzebny jest `JOIN`, a kolumny `id` i `name` wymagają aliasu tabeli.
2. **Zegar w testach.** Pierwsze `CreateClient()` uruchamia aplikację i dodaje dane początkowe według bieżącego zegara. Zegar trzeba cofnąć dopiero potem. W odwrotnej kolejności sale 1-5 mają na starcie po 4 rezerwacje zamiast 0.
3. **Format dat w testach.** Daty w SQLite są porównywane jako tekst `RRRR-MM-DD GG:MM:SS`. Wstawienie tekstu ISO z `T` i `Z` daje błędny licznik. Trzeba użyć parametru `DateTime` w UTC.
4. **Godziny rezerwacji.** Zdanie „API tworzy rezerwacje od 08:00 do 20:00” nie jest ścisłe. `BookingService` sprawdza tylko godzinę zakończenia, bez daty. Prototyp przyjął rezerwację 23:00-00:30 (status 201). Wniosek o zgodności z raportem nadal jest prawdziwy, bo start przed 08:00 jest odrzucany.
5. **Dostęp.** `GET /rooms` nie wymaga nawet logowania: kontroler nie ma `[Authorize]`, a aplikacja nie ma domyślnej polityki. Licznik zobaczyłby każdy, nie tylko pracownik.
6. **Test kontraktu.** `npm test` pomija `api-rooms.spec.ts`, jeśli nie ustawiono `REZERWO_API_URL`. Workflow `rooms-ci.yml` nie ustawia tej zmiennej i nie uruchamia testów .NET. Zielone CI nie potwierdza więc tej zmiany.

## Zakres

- Zwracaj tygodniową liczbę rezerwacji jako liczbę całkowitą dla każdej aktywnej sali z `GET /rooms`. Sala bez pasujących rezerwacji ma zero.
- Zachowaj filtr `officeId` i filtr `equipment` bez rozróżniania wielkości liter.
- Nie zmieniaj tras administracyjnych, dostępności ani innych tras.
- Interfejs użytkownika, wykresy, eksporty i raport w `rezerwo-reports` są poza zakresem.

## Reguła tygodnia

Tydzień trwa od poniedziałku 06:00 (włącznie) do następnego poniedziałku 06:00 (wyłącznie), w strefie czasowej biura. Liczą się potwierdzone rezerwacje, których początek przypada w tym przedziale.

Znana różnica: `rezerwo-reports/definicje.md` i `raport_tygodniowy.py` liczą od poniedziałku 00:00. Według `AGENTS.md` źródłem reguły jest OpenWiki. Dla rezerwacji utworzonych przez API liczby za ten sam tydzień są zgodne. Bieżący tydzień różni się tylko w poniedziałek od 00:00 do 06:00.

## Do decyzji przed implementacją

1. **Nazwa pola.** Plan roboczo używa `weekly_booking_count`. `rezerwo-reports/definicje.md` wymaga `bookings_in_week`, a ticket nie podaje nazwy. Rekomendacja: `bookings_in_week`, bo to jedyna spisana umowa między systemami.
2. **Dostęp.** Reguła 9 w REZ-100 pozwala widzieć licznik tylko managerowi biura sali i administratorowi, także przez API. REZ-101 o tym nie wspomina. Plan w obecnej formie łamie tę regułę. Trzeba wybrać: świadomy wyjątek albo ograniczenie licznika. Nie można po prostu zablokować całej trasy, bo `getRooms` korzysta z niej w aplikacji pracownika.

Decyzja 2 wpływa na test kontraktu. `api-rooms.spec.ts` odpytuje API jako pracownik (`X-User-Id: 1`). Jeśli pracownik nie ma widzieć pola, oczekiwany zestaw kluczy w tym teście pozostaje bez zmian, a pole sprawdza osobny test dla managera.

## Kroki implementacji

### 1. `api/src/Rezerwo.Api/Rooms/RoomModels.cs`

Dodaj `int weekly_booking_count` na końcu rekordu `Room`.

### 2. `api/src/Rezerwo.Api/Rooms/RoomsController.cs`

1. Wstrzyknij `TimeProvider time` obok `Db db`. Pobierz `now` raz na żądanie.
2. Rozszerz zapytanie o `JOIN offices o ON o.id=r.office_id` i `o.time_zone`. Dodaj alias do wszystkich kolumn i `ORDER BY r.id`, żeby złączenie nie zmieniło kolejności sal.
3. Dodaj `string time_zone` na końcu `RoomRow`, w tej samej kolejności co w `SELECT`.
4. Dla każdego biura obecnego w wyniku wyznacz granice:

   ```csharp
   var day = FinanceWeek.LocalDay(now, zone);
   var week = FinanceWeek.Bounds(day, zone);
   if (now < TimeZoneInfo.ConvertTimeToUtc(week.start, zone))
       week = FinanceWeek.Bounds(day.AddDays(-7), zone);
   var start = TimeZoneInfo.ConvertTimeToUtc(week.start, zone);
   var end = TimeZoneInfo.ConvertTimeToUtc(week.endExclusive, zone);
   ```

5. Policz rezerwacje jednym zapytaniem na biuro, a nie na salę. Przekaż `start` i `end` jako `DateTime` w UTC:

   ```sql
   SELECT b.room_id, COUNT(*) AS booking_count
   FROM bookings b JOIN rooms r ON r.id = b.room_id
   WHERE r.office_id = @officeId AND b.status = 'confirmed'
     AND b.starts_at_utc >= @start AND b.starts_at_utc < @end
   GROUP BY b.room_id
   ```

6. Przy mapowaniu na `Room` użyj zera dla sal, których nie ma w wyniku tego zapytania. Nie zmieniaj logiki filtra `equipment`.

Nie używaj `OccupancyWindow.ForOffice`. Ta metoda liczy tydzień od 00:00.

Migracja nie jest potrzebna. Tabela ma już wymagane kolumny i indeks `ix_bookings_room_time`.

### 3. `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy plik)

1. Utwórz `ApiFactory`, potem wywołaj `CreateClient()`, a dopiero potem `Clock.AdjustTime(...)`. Nie używaj `SetUtcNow`, bo przy cofaniu zegara rzuca wyjątek.
2. Wstaw rezerwacje przez `Db` z `app.Services`, z datami jako `DateTime` w UTC. API odrzuca początek o 06:00.
3. Czytaj odpowiedź jako `JsonElement`, bez nowego typu odpowiedzi.

### 4. `rezerwo-e2e/tests/api-rooms.spec.ts`

Dodaj nowe pole do oczekiwanej listy kluczy, jeśli decyzja 2 pozwala pracownikowi je widzieć. Lista jest posortowana: `weekly_booking_count` trafia na koniec, a `bookings_in_week` na początek.

## Kryteria akceptacji

Wspólna chwila testowa: `2026-11-23T05:30:00Z`.

| Biuro | Czas lokalny | Początek (UTC, włącznie) | Koniec (UTC, wyłącznie) |
|---|---|---|---|
| Warszawa | poniedziałek 06:30 | `2026-11-23T05:00:00Z` | `2026-11-30T05:00:00Z` |
| Lizbona | poniedziałek 05:30 | `2026-11-16T06:00:00Z` | `2026-11-23T06:00:00Z` |

- Przed dodaniem rezerwacji testowych sale 1-5 i 7-9 mają licznik 0. Nieaktywnej sali 6 nie ma na liście.
- Dla obu biur rezerwacja dokładnie na początku tygodnia jest liczona, a dokładnie na końcu nie.
- Rezerwacja, która zaczęła się przed tygodniem i na niego nachodzi, nie jest liczona.
- Rezerwacja anulowana nie jest liczona.
- Filtry `officeId` i `equipment` działają razem z licznikiem, np. `?officeId=2&equipment=PROJEKTOR` zwraca tylko salę 7.
- Testy sprawdzają dokładne identyfikatory sal i ich liczniki.
- Inne trasy nie zwracają nowego pola.
- Test dostępu odpowiada decyzji 2.

## Sprawdzenie przed oddaniem

1. `./check.sh api` w `rezerwo-app`.
2. `npm test` w `rezerwo-e2e` przy uruchomionym API i ustawionym `REZERWO_API_URL`. Sprawdź, że `api-rooms.spec.ts` faktycznie się wykonał.

## Zakres weryfikacji

- Użyto wyszukiwania w plikach, dekompilacji i prototypu. LSP nie był używany.
- Na prototypie przeszło 28 testów API, w tym testy istniejące oraz testy granic, anulowania i filtrów. Prototyp użył nazwy `weekly_booking_count` i nie ograniczał dostępu.
- Nie uruchomiono testów e2e ani testów frontendu. Wnioski o nich pochodzą z czytania kodu.
