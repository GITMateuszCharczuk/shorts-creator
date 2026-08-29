using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Api.Application;

public sealed class PatientService
{
    private readonly RegistryDbContext _db;
    private readonly RegistryOptions _options;

    public PatientService(RegistryDbContext db, IOptions<RegistryOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<OperationResult<Patient>> CreateAsync(CreatePatientRequest request, CancellationToken ct)
    {
        var violations = new List<Violation>();

        if (string.IsNullOrWhiteSpace(request.SourceSystem)
            || !_options.SourceSystems.Contains(request.SourceSystem, StringComparer.Ordinal))
        {
            violations.Add(new Violation(
                "source-system-unknown",
                $"System źródłowy musi być jednym z: {string.Join(", ", _options.SourceSystems)}.",
                "sourceSystem"));
        }

        if (string.IsNullOrWhiteSpace(request.FileNumber))
            violations.Add(new Violation("file-number-missing", "Pacjent musi mieć numer kartoteki.", "fileNumber"));

        if (string.IsNullOrWhiteSpace(request.FirstName))
            violations.Add(new Violation("first-name-missing", "Pacjent musi mieć imię.", "firstName"));

        if (string.IsNullOrWhiteSpace(request.LastName))
            violations.Add(new Violation("last-name-missing", "Pacjent musi mieć nazwisko.", "lastName"));

        if (!string.IsNullOrWhiteSpace(request.Pesel)
            && (request.Pesel.Length != 11 || !request.Pesel.All(char.IsAsciiDigit)))
        {
            violations.Add(new Violation("pesel-invalid", "PESEL musi składać się z 11 cyfr.", "pesel"));
        }

        if (violations.Count > 0)
            return OperationResult<Patient>.Refusal(RefusalKind.Validation, violations);

        var conflicts = new List<Violation>();
        if (await _db.Patients.AnyAsync(
                p => p.SourceSystem == request.SourceSystem && p.FileNumber == request.FileNumber, ct))
        {
            conflicts.Add(new Violation(
                "file-number-taken",
                $"W systemie {request.SourceSystem} istnieje już kartoteka {request.FileNumber}.",
                "fileNumber"));
        }

        if (!string.IsNullOrWhiteSpace(request.Pesel)
            && await _db.Patients.AnyAsync(p => p.Pesel == request.Pesel, ct))
        {
            conflicts.Add(new Violation("pesel-taken", "Pacjent o tym numerze PESEL już istnieje.", "pesel"));
        }

        if (conflicts.Count > 0)
            return OperationResult<Patient>.Refusal(RefusalKind.Conflict, conflicts);

        var patient = new Patient
        {
            Id = Guid.NewGuid(),
            SourceSystem = request.SourceSystem!,
            FileNumber = request.FileNumber!,
            Pesel = string.IsNullOrWhiteSpace(request.Pesel) ? null : request.Pesel,
            FirstName = request.FirstName!,
            LastName = request.LastName!,
        };
        _db.Patients.Add(patient);
        await _db.SaveChangesAsync(ct);
        return OperationResult<Patient>.Success(patient);
    }

    public async Task<OperationResult<Patient>> GetAsync(Guid id, CancellationToken ct)
    {
        var patient = await _db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return patient is null
            ? OperationResult<Patient>.Refusal(
                RefusalKind.NotFound,
                new Violation("patient-not-found", "Pacjent o podanym identyfikatorze nie istnieje."))
            : OperationResult<Patient>.Success(patient);
    }

    /// <summary>
    /// Wyszukanie pacjenta po numerze PESEL albo po numerze kartoteki. Wynik musi być
    /// jednoznaczny: gdy ten sam numer kartoteki istnieje w SYS-A i SYS-B, wyszukanie
    /// bez wskazania systemu jest odmawiane zamiast zgadywać osobę.
    /// </summary>
    public async Task<OperationResult<Patient>> SearchAsync(
        string? pesel, string? fileNumber, string? sourceSystem, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(pesel))
        {
            var byPesel = await _db.Patients.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Pesel == pesel, ct);
            return byPesel is null
                ? OperationResult<Patient>.Refusal(
                    RefusalKind.NotFound,
                    new Violation("patient-not-found", "Żaden pacjent nie ma podanego numeru PESEL."))
                : OperationResult<Patient>.Success(byPesel);
        }

        if (string.IsNullOrWhiteSpace(fileNumber))
        {
            return OperationResult<Patient>.Refusal(
                RefusalKind.Validation,
                new Violation(
                    "search-criteria-missing",
                    "Podaj numer PESEL albo numer kartoteki (fileNumber, opcjonalnie z sourceSystem)."));
        }

        if (!string.IsNullOrWhiteSpace(sourceSystem)
            && !_options.SourceSystems.Contains(sourceSystem, StringComparer.Ordinal))
        {
            return OperationResult<Patient>.Refusal(
                RefusalKind.Validation,
                new Violation(
                    "source-system-unknown",
                    $"System źródłowy musi być jednym z: {string.Join(", ", _options.SourceSystems)}.",
                    "sourceSystem"));
        }

        var query = _db.Patients.AsNoTracking().Where(p => p.FileNumber == fileNumber);
        if (!string.IsNullOrWhiteSpace(sourceSystem))
            query = query.Where(p => p.SourceSystem == sourceSystem);

        var matches = await query.OrderBy(p => p.SourceSystem).Take(3).ToListAsync(ct);
        return matches.Count switch
        {
            0 => OperationResult<Patient>.Refusal(
                RefusalKind.NotFound,
                new Violation("patient-not-found", "Żaden pacjent nie ma podanego numeru kartoteki.")),
            1 => OperationResult<Patient>.Success(matches[0]),
            _ => OperationResult<Patient>.Refusal(
                RefusalKind.Validation,
                new Violation(
                    "file-number-ambiguous",
                    $"Numer kartoteki {fileNumber} występuje w więcej niż jednym systemie "
                    + $"({string.Join(", ", matches.Select(m => m.SourceSystem))}) — wskaż sourceSystem.",
                    "sourceSystem")),
        };
    }
}
