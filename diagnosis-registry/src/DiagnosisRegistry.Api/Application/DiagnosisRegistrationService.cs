using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DiagnosisRegistry.Api.Application;

/// <summary>Wynik rejestracji. <see cref="Created"/> == false, gdy rekord już był w rejestrze.</summary>
public sealed record RegistrationOutcome(Diagnosis Diagnosis, bool Created);

public sealed class DiagnosisRegistrationService
{
    private readonly RegistryDbContext _db;
    private readonly RegisterDiagnosisValidator _validator;
    private readonly TimeProvider _clock;
    private readonly ILogger<DiagnosisRegistrationService> _logger;

    public DiagnosisRegistrationService(
        RegistryDbContext db,
        RegisterDiagnosisValidator validator,
        TimeProvider clock,
        ILogger<DiagnosisRegistrationService> logger)
    {
        _db = db;
        _validator = validator;
        _clock = clock;
        _logger = logger;
    }

    public async Task<OperationResult<RegistrationOutcome>> RegisterAsync(
        RegisterDiagnosisRequest request,
        CancellationToken ct)
    {
        var (violations, parsed) = _validator.Validate(request);

        var patient = await ResolvePatientAsync(request, violations, ct);

        if (violations.Count > 0)
            return OperationResult<RegistrationOutcome>.Refusal(RefusalKind.Validation, violations);

        // Idempotencja: ten sam rekord źródłowy przysłany drugi raz nie tworzy kopii
        // i nie kończy się błędem — zwracamy istniejące rozpoznanie.
        var existing = await FindBySourceAsync(request.SourceSystem!, request.SourceRecordId!, ct);
        if (existing is not null)
            return OperationResult<RegistrationOutcome>.Success(new RegistrationOutcome(existing, Created: false));

        var now = _clock.GetUtcNow();
        var diagnosis = new Diagnosis
        {
            Id = Guid.NewGuid(),
            PatientId = patient!.Id,
            EncounterId = string.IsNullOrWhiteSpace(request.EncounterId) ? null : request.EncounterId,
            CodeSystem = parsed!.Concept.System,
            IcdCode = parsed.Concept.Code,
            // Opis słowny zawsze ze zbioru — wejście może kłamać.
            CodeDisplay = parsed.Concept.Display,
            RecordedDate = request.RecordedDate!.Value,
            ClinicalStatus = parsed.ClinicalStatus,
            VerificationStatus = parsed.VerificationStatus,
            OnsetDate = request.Onset?.Date,
            OnsetAgeYears = request.Onset?.AgeYears,
            SourceSystem = request.SourceSystem!,
            SourceRecordId = request.SourceRecordId!,
            CreatedAt = now,
            Reporting = new ReportingSubmission
            {
                Id = Guid.NewGuid(),
                Status = ReportingStatus.Pending,
                CreatedAt = now,
            },
        };

        try
        {
            // Rozpoznanie i wiersz zgłoszenia sprawozdawczego zapisują się
            // w jednej transakcji — albo oba, albo żaden.
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            _db.Diagnoses.Add(diagnosis);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Wyścig dwóch równoległych dostaw tego samego rekordu: unikatowy indeks
            // (SourceSystem, SourceRecordId) przepuścił pierwszą — zwracamy jej wynik.
            _db.ChangeTracker.Clear();
            var raced = await FindBySourceAsync(
                request.SourceSystem!, request.SourceRecordId!, CancellationToken.None);
            if (raced is null)
                throw;

            _logger.LogInformation(
                "Rekord {SourceSystem}/{SourceRecordId} zarejestrowany równolegle — zwracam istniejące rozpoznanie.",
                request.SourceSystem, request.SourceRecordId);
            return OperationResult<RegistrationOutcome>.Success(new RegistrationOutcome(raced, Created: false));
        }

        return OperationResult<RegistrationOutcome>.Success(new RegistrationOutcome(diagnosis, Created: true));
    }

    private Task<Diagnosis?> FindBySourceAsync(string sourceSystem, string sourceRecordId, CancellationToken ct) =>
        _db.Diagnoses
            .Include(d => d.Reporting)
            .AsNoTracking()
            .FirstOrDefaultAsync(
                d => d.SourceSystem == sourceSystem && d.SourceRecordId == sourceRecordId, ct);

    private async Task<Patient?> ResolvePatientAsync(
        RegisterDiagnosisRequest request,
        List<Violation> violations,
        CancellationToken ct)
    {
        var patientRef = request.Patient;
        if (patientRef is null)
            return null;

        if (!string.IsNullOrWhiteSpace(patientRef.Pesel))
        {
            var byPesel = await _db.Patients
                .FirstOrDefaultAsync(p => p.Pesel == patientRef.Pesel, ct);
            if (byPesel is null)
            {
                violations.Add(new Violation(
                    "patient-not-found",
                    "Żaden pacjent nie ma podanego numeru PESEL.",
                    "patient.pesel"));
            }

            return byPesel;
        }

        if (string.IsNullOrWhiteSpace(patientRef.FileNumber) || string.IsNullOrWhiteSpace(request.SourceSystem))
            return null;

        // Numer kartoteki jest jednoznaczny tylko w obrębie systemu źródłowego rekordu —
        // ten sam numer w SYS-A i SYS-B to dwie różne osoby.
        var byFileNumber = await _db.Patients.FirstOrDefaultAsync(
            p => p.SourceSystem == request.SourceSystem && p.FileNumber == patientRef.FileNumber, ct);
        if (byFileNumber is null)
        {
            violations.Add(new Violation(
                "patient-not-found",
                $"W systemie {request.SourceSystem} nie ma kartoteki o numerze {patientRef.FileNumber}.",
                "patient.fileNumber"));
        }

        return byFileNumber;
    }
}
