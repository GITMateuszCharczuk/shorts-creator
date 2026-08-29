# Rejestr rozpoznań

Zadanie końcowe: przychodnia rejestruje rozpoznania (kod ICD-10 + system kodowania + opis,
data postawienia, status kliniczny, stopień potwierdzenia, początek dolegliwości jako data
**albo** wiek) przysyłane z dwóch systemów źródłowych (SYS-A / SYS-B).

Stack: **.NET 8**, ASP.NET Core minimal APIs, **EF Core + SQLite** (schemat z migracji),
**Dapper** (zestawienie w SQL), **HotChocolate** (GraphQL), xUnit.

## Uruchomienie

```bash
dotnet run --project src/DiagnosisRegistry.Api     # http://localhost:5080
dotnet test                                        # testy jednostkowe
```

Przy pierwszym starcie migracja zakłada schemat (`Database.Migrate()`, nie `EnsureCreated`),
a seeder przepuszcza dane startowe przez pełny pipeline — wyniki (w tym oczekiwane odmowy)
widać w logu z prefiksem `[SEED]`. Scenariusz krok po kroku do klikania: `requests.http`.

## Jak wymagania mapują się na kod

### Model i dwa systemy źródłowe
Pacjent ma PESEL (unikatowy globalnie) i numer kartoteki unikatowy **w parze**
(`SourceSystem`, `FileNumber`) — ten sam numer w SYS-A i SYS-B to dwie różne osoby
(`Domain/Patient.cs`, indeksy w `Infrastructure/RegistryDbContext.cs`). Rozpoznanie nosi
identyfikator rekordu nadany przez system źródłowy; para (`SourceSystem`, `SourceRecordId`)
ma unikatowy indeks i jest kluczem idempotencji. Początek dolegliwości to `OnsetDate`
**albo** `OnsetAgeYears` — podanie obu jest naruszeniem. Rozpoznanie może wskazywać wizytę
(`EncounterId`).

### Rejestracja: `POST /api/diagnoses`
- Sukces: **201 + Location**; ten sam rekord źródłowy drugi raz: **200 + Location**
  istniejącego rozpoznania — bez kopii i bez błędu serwera (wyścig równoległych dostaw
  łapie unikatowy indeks, `DiagnosisRegistrationService`).
- Walidacja (`Application/Validation/RegisterDiagnosisValidator.cs`) zbiera **wszystkie
  naruszenia naraz**: data postawienia nie z przyszłości, kod w zbiorze dopuszczalnych kodów
  i z właściwego systemu kodowania (kod wycofany też odpada), onset nie-podwójny itd.
  Opis słowny zapisuje się **ze zbioru**, wejściowy `display` jest ignorowany.
- Odmowa to zwykły wynik (`OperationResult<T>` z `RefusalKind`), nie wyjątek; warstwa HTTP
  (`Api/ProblemResults.cs`) tylko tłumaczy go na **400 `application/problem+json`**
  z listą `violations`. Awarie wracają jako generyczny problem+json (`AddProblemDetails`
  + `UseExceptionHandler`) — treść wyjątku i stack trace zostają w logu.
- Rozpoznanie i wiersz zgłoszenia sprawozdawczego zapisują się **w jednej transakcji**.

### Zbiór dopuszczalnych kodów
Statyczny zasób FHIR **ValueSet** w `src/DiagnosisRegistry.Api/Resources/valueset-icd10.json`:
adres kanoniczny (`url`), jawny system kodowania (`http://hl7.org/fhir/sid/icd-10`),
6 aktywnych kodów z polskimi opisami + 1 wycofany (`U07.2`, `inactive: true` w
`expansion.contains`). Plik jest wczytywany raz przy starcie (`JsonFileValueSet`);
sprawdzenie kodu działa lokalnie, bez sieci. Brak pliku albo <5 aktywnych kodów zatrzymuje start.

### Zgłoszenie do rejestru sprawozdawczego
Atrapa rejestru to osobny endpoint HTTP `POST /external-registry/api/reports`
(`Api/MockRegistryEndpoints.cs`): licznik prób per rozpoznanie, próby 1–2 → **503**,
od 3. → **202**; zgłoszenie bez `diagnosisId` albo `icdCode` → **400 natychmiast i zawsze**.
Aplikacja woła ją wyłącznie przez `HttpClient` (`ReportingRegistryHttpClient`), najwyżej
**3 próby** z przerwą (`Reporting:RetryDelayMs`); ponawiane są **tylko błędy przejściowe**
(5xx, brak łączności) — 4xx to odrzucenie treści i kończy sprawę od razu. Walidacja ICD-10
działa lokalnie, więc nie podlega retry. Po wyczerpaniu prób rozpoznanie **zostaje zapisane**,
a stan zgłoszenia (`pending/accepted/rejected/failed` + liczba prób + ostatni błąd) jest
widoczny w API w polu `reporting` rozpoznania.

### Odczyt
- `GET /api/patients?pesel=…` albo `?fileNumber=…[&sourceSystem=…]` — wynik jednoznaczny:
  numer kartoteki obecny w obu systemach bez `sourceSystem` daje 400 z wyjaśnieniem,
  zamiast zgadywania osoby.
- `GET /api/patients/{id}/diagnoses?clinicalStatus=…&order=asc|desc&page=…&pageSize=…` —
  filtr po statusie klinicznym, sortowanie po dacie postawienia, stronicowanie z twardym
  górnym limitem `Registry:MaxPageSize` (50) — większe `pageSize` jest przycinane.

### Zestawienie
`GET /api/stats/diagnoses-by-code` — liczba rozpoznań per kod ICD-10, malejąco; surowy SQL
(`GROUP BY … ORDER BY COUNT(*) DESC LIMIT/OFFSET`) wykonany **Dapperem** na SQLite
(`Infrastructure/DiagnosisStatsRepository.cs`), poza EF i poza pamięcią procesu.

### Zmiana statusu
`PUT /api/diagnoses/{id}/clinical-status` — przejście **wyleczone → aktywne** jest zabronione
(`Domain/DiagnosisRules.cs`) i kończy się **409** problem+json; powrót choroby rejestruje się
jako `recurrence`.

### GraphQL
Jeden endpoint `/graphql` (HotChocolate). Zapytanie z zagnieżdżeniem
`patient(...) { diagnoses { code { code display } } }` oraz mutacja
`changeClinicalStatus`, która przy odmowie oddaje błąd **w danych odpowiedzi**
(pole `errors` payloadu), nie wyjątkiem.

### Dane startowe (`Infrastructure/SeedRunner.cs`)
Seeder wykonuje przy pierwszym starcie (log `[SEED]`):
- dwóch różnych pacjentów o tej samej kartotece **K-1001**: Anna Nowak (SYS-A,
  PESEL 79010112345) i Piotr Wiśniewski (SYS-B, PESEL 85050554321);
- rozpoznanie **I10** z początkiem jako **data** + **ten sam rekord przysłany dwa razy**
  (drugi przebieg: „już istniało — bez kopii");
- rozpoznanie **E11** z początkiem jako **wiek** (43 lata);
- rozpoznanie **J06.9 wyleczone**, na którym próbowane jest zabronione przejście na
  aktywne (odmowa `Conflict`);
- odrzucane rekordy: **data z przyszłości**, **kod spoza zbioru** (X99.9), **kod wycofany**
  (U07.2), **kod z obcym systemem kodowania** (SNOMED).

## Testy (`tests/DiagnosisRegistry.Tests`)
Walidator zbierający wszystkie naruszenia naraz, reguła zabronionego przejścia, klasyfikacja
odpowiedzi rejestru (co wolno ponawiać), twardy limit stronicowania, idempotencja rejestracji
i wspólna transakcja na SQLite in-memory, ładowanie zasobu ValueSet z pliku.
