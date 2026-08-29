using DiagnosisRegistry.Api.Domain;

namespace DiagnosisRegistry.Api.Application;

// ---- Żądania ----------------------------------------------------------------
// Pola statusów przyjmujemy jako tekst i parsujemy w walidatorze, żeby odmowa
// mogła wypisać wszystkie naruszenia naraz zamiast wywracać się na bindowaniu.

public sealed record CodeDto(string? System, string? Code, string? Display);

public sealed record OnsetDto(DateOnly? Date, int? AgeYears);

public sealed record PatientRefDto(string? Pesel, string? FileNumber);

public sealed record RegisterDiagnosisRequest(
    string? SourceSystem,
    string? SourceRecordId,
    PatientRefDto? Patient,
    string? EncounterId,
    CodeDto? Code,
    DateOnly? RecordedDate,
    string? ClinicalStatus,
    string? VerificationStatus,
    OnsetDto? Onset);

public sealed record CreatePatientRequest(
    string? SourceSystem,
    string? FileNumber,
    string? Pesel,
    string? FirstName,
    string? LastName);

public sealed record ChangeClinicalStatusRequest(string? ClinicalStatus);

// ---- Odpowiedzi -------------------------------------------------------------

public sealed record CodeResponse(string System, string Code, string Display);

public sealed record OnsetResponse(DateOnly? Date, int? AgeYears);

public sealed record ReportingResponse(
    string Status,
    int Attempts,
    string? LastError,
    DateTimeOffset? LastAttemptAt);

public sealed record DiagnosisResponse(
    Guid Id,
    Guid PatientId,
    string? EncounterId,
    CodeResponse Code,
    DateOnly RecordedDate,
    string ClinicalStatus,
    string VerificationStatus,
    OnsetResponse? Onset,
    string SourceSystem,
    string SourceRecordId,
    ReportingResponse? Reporting)
{
    public static DiagnosisResponse From(Diagnosis d) => new(
        d.Id,
        d.PatientId,
        d.EncounterId,
        new CodeResponse(d.CodeSystem, d.IcdCode, d.CodeDisplay),
        d.RecordedDate,
        ToCamel(d.ClinicalStatus.ToString()),
        ToCamel(d.VerificationStatus.ToString()),
        d.OnsetDate is null && d.OnsetAgeYears is null
            ? null
            : new OnsetResponse(d.OnsetDate, d.OnsetAgeYears),
        d.SourceSystem,
        d.SourceRecordId,
        d.Reporting is null
            ? null
            : new ReportingResponse(
                ToCamel(d.Reporting.Status.ToString()),
                d.Reporting.Attempts,
                d.Reporting.LastError,
                d.Reporting.LastAttemptAt));

    private static string ToCamel(string value) =>
        char.ToLowerInvariant(value[0]) + value[1..];
}

public sealed record PatientResponse(
    Guid Id,
    string SourceSystem,
    string FileNumber,
    string? Pesel,
    string FirstName,
    string LastName)
{
    public static PatientResponse From(Patient p) =>
        new(p.Id, p.SourceSystem, p.FileNumber, p.Pesel, p.FirstName, p.LastName);
}

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record DiagnosisCountRow(string IcdCode, string Display, long Count);
