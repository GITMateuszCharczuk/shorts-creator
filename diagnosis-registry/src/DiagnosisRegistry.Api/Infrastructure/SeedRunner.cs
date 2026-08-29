using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DiagnosisRegistry.Api.Infrastructure;

/// <summary>
/// Dane startowe przepuszczone przez pełny pipeline rejestracji (walidacja, idempotencja,
/// zgłoszenie do atrapy rejestru po HTTP). Scenariusz celowo zawiera rekordy poprawne
/// i naruszające reguły — te drugie mają zostać odrzucone, a wynik trafia do logu.
/// Zasiew rusza dopiero po starcie serwera, bo zgłoszenia sprawozdawcze idą po HTTP.
/// </summary>
public sealed class SeedRunner : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _clock;
    private readonly ILogger<SeedRunner> _logger;

    public SeedRunner(
        IServiceProvider services,
        IHostApplicationLifetime lifetime,
        IConfiguration configuration,
        TimeProvider clock,
        ILogger<SeedRunner> logger)
    {
        _services = services;
        _lifetime = lifetime;
        _configuration = configuration;
        _clock = clock;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("Seed:Enabled", true))
            return;

        if (!await WaitForApplicationStartedAsync(stoppingToken))
            return;

        try
        {
            await SeedAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SEED] Zasiew danych startowych nie powiódł się.");
        }
    }

    private async Task<bool> WaitForApplicationStartedAsync(CancellationToken ct)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var startedRegistration = _lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        using var stopRegistration = ct.Register(() => started.TrySetCanceled(ct));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task SeedAsync(CancellationToken ct)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RegistryDbContext>();
        if (await db.Patients.AnyAsync(ct))
        {
            _logger.LogInformation("[SEED] Baza już zawiera dane — pomijam zasiew.");
            return;
        }

        var patients = scope.ServiceProvider.GetRequiredService<PatientService>();
        var workflow = scope.ServiceProvider.GetRequiredService<DiagnosisRegistrationWorkflow>();
        var statusService = scope.ServiceProvider.GetRequiredService<DiagnosisStatusService>();

        _logger.LogInformation("[SEED] Start zasiewu danych startowych.");

        // Dwóch różnych pacjentów o tym samym numerze kartoteki: K-1001 w SYS-A
        // to Anna Nowak, K-1001 w SYS-B to Piotr Wiśniewski.
        LogPatient("pacjent SYS-A/K-1001",
            await patients.CreateAsync(
                new CreatePatientRequest("SYS-A", "K-1001", "79010112345", "Anna", "Nowak"), ct));
        LogPatient("pacjent SYS-B/K-1001 (ta sama kartoteka, inna osoba)",
            await patients.CreateAsync(
                new CreatePatientRequest("SYS-B", "K-1001", "85050554321", "Piotr", "Wiśniewski"), ct));

        var icd10 = "http://hl7.org/fhir/sid/icd-10";

        // Rozpoznanie z początkiem dolegliwości podanym jako data.
        var d1 = new RegisterDiagnosisRequest(
            "SYS-A", "REC-0001",
            new PatientRefDto(null, "K-1001"),
            "ENC-2026-0510-01",
            new CodeDto(icd10, "I10", "opis z wejścia — ma zostać zignorowany"),
            new DateOnly(2026, 5, 10),
            "active", "confirmed",
            new OnsetDto(new DateOnly(2026, 3, 15), null));
        LogRegistration("rozpoznanie I10 (początek jako data)", await workflow.ExecuteAsync(d1, ct));

        // Ten sam rekord przysłany drugi raz — nie może powstać kopia.
        LogRegistration("ten sam rekord SYS-A/REC-0001 drugi raz (idempotencja)",
            await workflow.ExecuteAsync(d1, ct));

        // Rozpoznanie z początkiem dolegliwości podanym jako wiek.
        LogRegistration("rozpoznanie E11 (początek jako wiek)", await workflow.ExecuteAsync(
            new RegisterDiagnosisRequest(
                "SYS-A", "REC-0002",
                new PatientRefDto("79010112345", null),
                null,
                new CodeDto(icd10, "E11", null),
                new DateOnly(2026, 6, 1),
                "active", "suspected",
                new OnsetDto(null, 43)),
            ct));

        // Rozpoznanie wyleczone — na nim spróbujemy zabronionego przejścia.
        var resolved = await workflow.ExecuteAsync(
            new RegisterDiagnosisRequest(
                "SYS-B", "REC-0417",
                new PatientRefDto(null, "K-1001"),
                "ENC-2026-0120-07",
                new CodeDto(icd10, "J06.9", null),
                new DateOnly(2026, 1, 20),
                "resolved", "confirmed",
                new OnsetDto(new DateOnly(2026, 1, 15), null)),
            ct);
        LogRegistration("rozpoznanie J06.9 (wyleczone, u Piotra z SYS-B)", resolved);

        // Drugie I10 (u Piotra), żeby zestawienie po kodzie miało co liczyć malejąco.
        LogRegistration("rozpoznanie I10 u drugiego pacjenta", await workflow.ExecuteAsync(
            new RegisterDiagnosisRequest(
                "SYS-B", "REC-0500",
                new PatientRefDto("85050554321", null),
                null,
                new CodeDto(icd10, "I10", null),
                new DateOnly(2026, 7, 7),
                "active", "confirmed",
                null),
            ct));

        // Data postawienia z przyszłości — musi zostać odrzucona.
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().Date);
        LogRegistration("rekord z datą postawienia z przyszłości (oczekiwana odmowa)",
            await workflow.ExecuteAsync(
                new RegisterDiagnosisRequest(
                    "SYS-A", "REC-0901",
                    new PatientRefDto(null, "K-1001"),
                    null,
                    new CodeDto(icd10, "M54.5", null),
                    today.AddDays(30),
                    "active", "confirmed",
                    null),
                ct));

        // Kod spoza zbioru dopuszczalnych kodów — musi zostać odrzucony.
        LogRegistration("rekord z kodem spoza zbioru (oczekiwana odmowa)",
            await workflow.ExecuteAsync(
                new RegisterDiagnosisRequest(
                    "SYS-A", "REC-0902",
                    new PatientRefDto(null, "K-1001"),
                    null,
                    new CodeDto(icd10, "X99.9", null),
                    new DateOnly(2026, 4, 1),
                    "active", "confirmed",
                    null),
                ct));

        // Kod wycofany — jest w zbiorze, ale nie wolno nim rejestrować.
        LogRegistration("rekord z kodem wycofanym U07.2 (oczekiwana odmowa)",
            await workflow.ExecuteAsync(
                new RegisterDiagnosisRequest(
                    "SYS-B", "REC-0903",
                    new PatientRefDto(null, "K-1001"),
                    null,
                    new CodeDto(icd10, "U07.2", null),
                    new DateOnly(2026, 4, 2),
                    "active", "confirmed",
                    null),
                ct));

        // Kod podany z obcym systemem kodowania — musi zostać odrzucony.
        LogRegistration("rekord z obcym systemem kodowania (oczekiwana odmowa)",
            await workflow.ExecuteAsync(
                new RegisterDiagnosisRequest(
                    "SYS-B", "REC-0904",
                    new PatientRefDto(null, "K-1001"),
                    null,
                    new CodeDto("http://snomed.info/sct", "I10", null),
                    new DateOnly(2026, 4, 3),
                    "active", "confirmed",
                    null),
                ct));

        // Zabronione przejście wyleczone -> aktywne na J06.9 — oczekiwany konflikt.
        if (resolved.IsSuccess)
        {
            var transition = await statusService.ChangeClinicalStatusAsync(
                resolved.Value.Diagnosis.Id, "active", ct);
            if (transition.IsSuccess)
                _logger.LogError("[SEED] Zabronione przejście wyleczone->aktywne NIE zostało odrzucone!");
            else
                _logger.LogInformation(
                    "[SEED] Zabronione przejście wyleczone->aktywne odrzucone zgodnie z regułą: {Message}",
                    transition.Violations[0].Message);
        }

        _logger.LogInformation("[SEED] Zasiew zakończony.");
    }

    private void LogPatient(string scenario, OperationResult<Patient> result)
    {
        if (result.IsSuccess)
            _logger.LogInformation("[SEED] {Scenario}: utworzony ({Id}).", scenario, result.Value.Id);
        else
            _logger.LogError("[SEED] {Scenario}: odmowa — {Violations}",
                scenario, string.Join("; ", result.Violations.Select(v => v.Message)));
    }

    private void LogRegistration(string scenario, OperationResult<RegistrationOutcome> result)
    {
        if (result.IsSuccess)
        {
            _logger.LogInformation(
                "[SEED] {Scenario}: {Outcome} ({Id}), zgłoszenie sprawozdawcze: {Reporting}.",
                scenario,
                result.Value.Created ? "zarejestrowane" : "już istniało — bez kopii",
                result.Value.Diagnosis.Id,
                result.Value.Diagnosis.Reporting?.Status.ToString() ?? "brak");
        }
        else
        {
            _logger.LogInformation(
                "[SEED] {Scenario}: odmowa ({Kind}) — {Violations}",
                scenario,
                result.Kind,
                string.Join("; ", result.Violations.Select(v => $"{v.Code}: {v.Message}")));
        }
    }
}
