# REZ-101: Tygodniowa liczba rezerwacji sal

Status: szkic zweryfikowany z kodem i LSP (2026-12-15). Dwie decyzje są otwarte.

Podstawa: `.plans/REZ-101.md` i `.plans/REZ-101-changes.md`.

## Cel i zakres

- `GET /rooms` zwraca dla każdej sali liczbę całkowitą: potwierdzone rezerwacje w bieżącym tygodniu finansowym biura. Nazwa robocza pola to `weekly_booking_count`.
- Aktywna sala bez pasujących rezerwacji zostaje na liście z wynikiem 0. Sale nieaktywne nadal są pomijane.
- Filtry `officeId` i `equipment` działają jak dotąd, drugi bez rozróżniania wielkości liter.
- Inne trasy nie zmieniają odpowiedzi.
- Interfejs użytkownika, wykresy, eksporty i inne tygodnie są poza zakresem.

## Reguła tygodnia

Tydzień trwa od poniedziałku 06:00 (włącznie) do następnego poniedziałku 06:00 (wyłącznie), w strefie czasowej biura. Liczy się początek potwierdzonej rezerwacji. W poniedziałek przed 06:00 trwa jeszcze poprzedni tydzień.

Źródło: OpenWiki (MCP), wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `Finance week` (`finance-week`), odczyt 2026-12-15.

Znana różnica: `rezerwo-reports/definicje.md` (sekcja `Week`) i `raport_tygodniowy.py` liczą tydzień od poniedziałku 00:00. W REZ-101 obowiązuje OpenWiki, zgodnie z `AGENTS.md` (`Week policy`). API przyjmuje tylko rezerwacje w godzinach pracy biura (08:00-20:00), więc dla nich liczby za ten sam tydzień są zgodne. Raport i API wskazują inny bieżący tydzień tylko w poniedziałek między 00:00 a 06:00. Ujednolicenie należy do późniejszej części REZ-100.

## Do decyzji przed implementacją

1. **Nazwa pola.** Plan zachowuje `weekly_booking_count`. `rezerwo-reports/definicje.md`, sekcja `Field name in other systems`, wymaga w API nazwy `bookings_in_week`. Tak nazywa się też pole w eksporcie JSON raportu. Ticket i OpenWiki nie podają nazwy. Rekomendacja: `bookings_in_week`.
2. **Dostęp.** Reguła 9 w REZ-100 pozwala widzieć licznik tylko office managerowi biura sali i administratorowi, także przez API. Dziś `RoomsController.List` nie ma `[Authorize]` i zwraca 200 nawet bez nagłówka `X-User-Id`. Z tej trasy korzysta też aplikacja pracownika, więc zablokowanie całej trasy odcięłoby ją od listy sal.
   - Wariant A: pole widzą wszyscy. Jest to niezgodne z regułą 9.
   - Wariant B: pole dostają tylko uprawnieni, a pozostali dostają listę bez niego. Jest to zgodne z regułą 9, ale zestaw pól zależy od użytkownika.
   - Rekomendacja: wariant B. Poniższe kroki i testy opisują wariant A, tak jak oryginalny plan. Wybór B wymaga ich uzupełnienia.

## Symbole C# sprawdzone w kodzie

| Symbol | Wynik | Znaczenie dla planu |
| --- | --- | --- |
| `FinanceWeek.LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` | Zwraca `DateOnly` | Zgodne z planem |
| `FinanceWeek.Bounds(DateOnly date, TimeZoneInfo zone)` | Zwraca parę `DateTime` z `Kind=Unspecified`, poniedziałki 06:00 | Zgodne z planem. Granice trzeba przeliczyć na UTC |
| `FinanceWeek.FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` | Zwraca `DateTimeOffset` | Służy trasie `availability`, nie tygodniowi |
| `OccupancyWindow.ForOffice` | Liczy od poniedziałku 00:00, używają jej tylko testy | Nie używać w REZ-101 |
| `Room` | Używa go tylko `RoomsController.List` | Nowe pole nie zmieni innych tras |
| `RoomRow` | Typ lokalny pliku, używany tylko w `List` | Można dodać `time_zone` |
| `RoomsController` | Brak innych odwołań w kodzie | Zmiana konstruktora jest bezpieczna |
| `ApiFactory.Clock` | `FakeTimeProvider`, start `2026-12-01T09:00:00Z` | `AdjustTime` pozwala cofnąć zegar |

`FinanceWeek` pochodzi z `api/lib/Rezerwo.Finance.Weeks.dll`. Sygnatury parametrów potwierdził LSP, a typ i wartości zwracane przez `Bounds` - uruchomienie w kopii projektu.

## Kroki implementacji

1. W `RoomModels.cs` dodaj do `Room` pole `int weekly_booking_count`.
2. Wstrzyknij `TimeProvider` do `RoomsController`. Jest już zarejestrowany w `Program.cs:10`.
3. W `List` dołącz `offices` do zapytania o sale i dodaj `time_zone` do `RoomRow`. Poprzedź kolumny aliasem tabeli, bo `id` i `name` występują w obu tabelach.
4. Pobierz `now` raz na żądanie. Dla każdego biura z wyniku:
   1. Oblicz `day = FinanceWeek.LocalDay(now, zone)` i `FinanceWeek.Bounds(day, zone)`.
   2. Przelicz obie granice przez `TimeZoneInfo.ConvertTimeToUtc(granica, zone)`.
   3. Jeśli `now` jest wcześniejsze niż początek, powtórz obliczenie dla `day.AddDays(-7)`. `Bounds` zna tylko datę, więc w poniedziałek przed 06:00 zwraca tydzień, który się jeszcze nie zaczął.
5. Dla każdego biura pobierz liczniki jednym zapytaniem z `GROUP BY room_id`. Warunki: `status='confirmed'`, `starts_at_utc >= @start` i `starts_at_utc < @end`. Nie wysyłaj osobnego zapytania dla każdej sali.
6. Granice przekaż jako parametry `DateTime` w UTC, nie jako tekst ISO. SQLite porównuje te daty jako tekst w formacie `2026-11-23 05:00:00`. Zapis z `T` i `Z` daje błędny wynik.
7. Zmapuj wynik na `Room`. Dla sali bez wpisu w licznikach użyj 0. Zachowaj obecne filtry i `equipment: null` dla sali bez wyposażenia.

## Pliki do zmiany

Ścieżki są podane względem katalogu głównego klonu warsztatowego.

- `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs` - nowe pole w `Room`.
- `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs` - `TimeProvider`, `RoomRow`, granice tygodnia i liczniki.
- `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` - nowe testy HTTP.
- `repos/rezerwo-e2e/tests/api-rooms.spec.ts` - nowe pole w dokładnej liście kluczy. Bez tego test nie przejdzie. Test działa jako użytkownik 1 (pracownik), więc przy wariancie B ta lista zostaje bez zmian.

Bez zmian: migracje, pliki `.csproj`, `web/` i `rezerwo-reports`. Klient w `web/packages/api-client` mapuje wybrane pola, więc pominie nowe.

## Testy

### Przygotowanie

1. Utwórz `ApiFactory`, potem klienta, a dopiero potem wywołaj `Clock.AdjustTime(2026-11-23T05:30:00Z)`. Dane startowe zależą od zegara. Cofnięcie go przed utworzeniem klienta dodaje rezerwacje startowe do badanego tygodnia.
2. Wstaw rezerwacje testowe bezpośrednio przez `Db` z `app.Services`, bo API odrzuca początek poza godzinami pracy. Daty przekaż jako parametry `DateTime`.
3. Oczekiwane granice wpisz jako stałe UTC. Projekt testowy nie ma odwołania do DLL z `FinanceWeek` i go nie potrzebuje.
4. Sprawdzaj odpowiedź jako JSON, bez nowego typu odpowiedzi C#.

### Granice dla `2026-11-23T05:30:00Z`

| Biuro | Czas lokalny | Początek UTC (włącznie) | Koniec UTC (wyłącznie) |
| --- | --- | --- | --- |
| Warszawa | poniedziałek 06:30 | `2026-11-23T05:00:00Z` | `2026-11-30T05:00:00Z` |
| Lizbona | poniedziałek 05:30 | `2026-11-16T06:00:00Z` | `2026-11-23T06:00:00Z` |

### Kryteria akceptacji

- W obu biurach rezerwacja dokładnie na początku tygodnia jest liczona, a dokładnie na końcu nie.
- Rezerwacja, która zaczęła się przed tygodniem i tylko na niego nachodzi, nie jest liczona.
- Rezerwacja anulowana nie jest liczona.
- Aktywna sala bez pasujących rezerwacji jest na liście z wynikiem 0. Sali nieaktywnej (Bzura, id 6) nie ma.
- Testy sprawdzają dokładne identyfikatory sal i ich liczniki.
- Filtry `officeId` i `equipment` działają razem z licznikiem, drugi bez rozróżniania wielkości liter.
- Tylko `GET /rooms` zwraca nowe pole.
- `./check.sh api` przechodzi. Test kontraktu w `rezerwo-e2e` przechodzi na uruchomionym API.

## Co zmieniono względem oryginalnego planu

Reguła tygodnia, sygnatury `FinanceWeek` i przykładowe granice były poprawne. Doprecyzowano:

- kolejność: najpierw klient, potem cofnięcie zegara,
- format dat w parametrach SQL i danych testowych,
- aliasy kolumn po dołączeniu `offices` i jedno zapytanie o liczniki na biuro,
- brak dostępu do `FinanceWeek` w projekcie testowym,
- obecny brak kontroli dostępu w `GET /rooms` i jego skutki dla reguły 9,
- ostrzeżenie przed `OccupancyWindow`, które liczy tydzień od 00:00.
