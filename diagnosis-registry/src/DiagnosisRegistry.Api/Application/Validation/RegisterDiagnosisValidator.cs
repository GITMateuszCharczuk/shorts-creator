using DiagnosisRegistry.Api.Application.ValueSets;
using DiagnosisRegistry.Api.Domain;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Api.Application.Validation;

/// <summary>Wartości sparsowane w trakcie walidacji — dostępne tylko przy braku naruszeń.</summary>
public sealed record ParsedRegistration(
    ClinicalStatus ClinicalStatus,
    VerificationStatus VerificationStatus,
    ValueSetConcept Concept);

/// <summary>
/// Walidacja rejestracji rozpoznania. Zbiera wszystkie naruszenia naraz —
/// odmowa nigdy nie kończy się na pierwszym napotkanym błędzie.
/// Sprawdzenie kodu działa lokalnie na wczytanym zbiorze, bez sieci.
/// </summary>
public sealed class RegisterDiagnosisValidator
{
    private readonly IValueSet _valueSet;
    private readonly RegistryOptions _options;
    private readonly TimeProvider _clock;

    public RegisterDiagnosisValidator(
        IValueSet valueSet,
        IOptions<RegistryOptions> options,
        TimeProvider clock)
    {
        _valueSet = valueSet;
        _options = options.Value;
        _clock = clock;
    }

    public (List<Violation> Violations, ParsedRegistration? Parsed) Validate(
        RegisterDiagnosisRequest request)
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

        if (string.IsNullOrWhiteSpace(request.SourceRecordId))
        {
            violations.Add(new Violation(
                "source-record-id-missing",
                "Rekord musi nieść identyfikator nadany przez system źródłowy.",
                "sourceRecordId"));
        }

        ValidatePatientRef(request.Patient, violations);
        ValidateRecordedDate(request.RecordedDate, violations);
        var concept = ValidateCode(request.Code, violations);

        if (!EnumParser.TryParse<ClinicalStatus>(request.ClinicalStatus, out var clinicalStatus))
        {
            violations.Add(new Violation(
                "clinical-status-invalid",
                $"Status kliniczny musi być jednym z: {EnumParser.AllowedValues<ClinicalStatus>()}.",
                "clinicalStatus"));
        }

        if (!EnumParser.TryParse<VerificationStatus>(request.VerificationStatus, out var verificationStatus))
        {
            violations.Add(new Violation(
                "verification-status-invalid",
                $"Stopień potwierdzenia musi być jednym z: {EnumParser.AllowedValues<VerificationStatus>()}.",
                "verificationStatus"));
        }

        if (request.Onset is { Date: not null, AgeYears: not null })
        {
            violations.Add(new Violation(
                "onset-ambiguous",
                "Początek dolegliwości podaje się albo jako datę, albo jako wiek — nigdy jako jedno i drugie.",
                "onset"));
        }

        if (request.Onset is { AgeYears: < 0 or > 150 })
        {
            violations.Add(new Violation(
                "onset-age-out-of-range",
                "Wiek początku dolegliwości musi mieścić się w przedziale 0–150 lat.",
                "onset.ageYears"));
        }

        if (violations.Count > 0)
            return (violations, null);

        return (violations, new ParsedRegistration(clinicalStatus, verificationStatus, concept!));
    }

    private static void ValidatePatientRef(PatientRefDto? patient, List<Violation> violations)
    {
        if (patient is null
            || (string.IsNullOrWhiteSpace(patient.Pesel) && string.IsNullOrWhiteSpace(patient.FileNumber)))
        {
            violations.Add(new Violation(
                "patient-ref-missing",
                "Rozpoznanie musi wskazywać pacjenta numerem PESEL albo numerem kartoteki.",
                "patient"));
            return;
        }

        if (!string.IsNullOrWhiteSpace(patient.Pesel)
            && (patient.Pesel.Length != 11 || !patient.Pesel.All(char.IsAsciiDigit)))
        {
            violations.Add(new Violation(
                "pesel-invalid",
                "PESEL musi składać się z 11 cyfr.",
                "patient.pesel"));
        }
    }

    private void ValidateRecordedDate(DateOnly? recordedDate, List<Violation> violations)
    {
        if (recordedDate is null)
        {
            violations.Add(new Violation(
                "recorded-date-missing",
                "Rozpoznanie musi mieć datę postawienia.",
                "recordedDate"));
            return;
        }

        var today = DateOnly.FromDateTime(_clock.GetLocalNow().Date);
        if (recordedDate.Value > today)
        {
            violations.Add(new Violation(
                "recorded-date-in-future",
                $"Data postawienia {recordedDate:yyyy-MM-dd} jest z przyszłości (dziś: {today:yyyy-MM-dd}).",
                "recordedDate"));
        }
    }

    private ValueSetConcept? ValidateCode(CodeDto? code, List<Violation> violations)
    {
        if (code is null || string.IsNullOrWhiteSpace(code.Code))
        {
            violations.Add(new Violation(
                "code-missing",
                "Rozpoznanie musi nieść kod ICD-10.",
                "code"));
            return null;
        }

        if (string.IsNullOrWhiteSpace(code.System)
            || !string.Equals(code.System, _valueSet.CodingSystem, StringComparison.Ordinal))
        {
            violations.Add(new Violation(
                "code-system-mismatch",
                $"Kod musi pochodzić z systemu kodowania {_valueSet.CodingSystem}.",
                "code.system"));
        }

        var concept = _valueSet.Find(code.Code);
        if (concept is null)
        {
            violations.Add(new Violation(
                "code-unknown",
                $"Kod {code.Code} nie należy do zbioru dopuszczalnych kodów ({_valueSet.Url}).",
                "code.code"));
            return null;
        }

        if (concept.Inactive)
        {
            violations.Add(new Violation(
                "code-retired",
                $"Kod {code.Code} został wycofany i nie wolno nim rejestrować nowych rozpoznań.",
                "code.code"));
            return null;
        }

        return concept;
    }
}
