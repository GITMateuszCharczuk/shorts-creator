using DiagnosisRegistry.Api.Domain;

namespace DiagnosisRegistry.Api.GraphQL;

// Modele GraphQL są zmaterializowanymi projekcjami encji — schemat zachowuje
// zagnieżdżenie pacjent -> rozpoznania -> kod, a daty jadą jako ISO-8601.

public sealed record CodeGql(string System, string Code, string Display);

public sealed record OnsetGql(string? Date, int? AgeYears);

public sealed record ReportingGql(string Status, int Attempts, string? LastError);

public sealed record DiagnosisGql(
    Guid Id,
    CodeGql Code,
    string RecordedDate,
    string ClinicalStatus,
    string VerificationStatus,
    OnsetGql? Onset,
    string? EncounterId,
    ReportingGql? Reporting)
{
    public static DiagnosisGql From(Diagnosis d) => new(
        d.Id,
        new CodeGql(d.CodeSystem, d.IcdCode, d.CodeDisplay),
        d.RecordedDate.ToString("yyyy-MM-dd"),
        ToCamel(d.ClinicalStatus.ToString()),
        ToCamel(d.VerificationStatus.ToString()),
        d.OnsetDate is null && d.OnsetAgeYears is null
            ? null
            : new OnsetGql(d.OnsetDate?.ToString("yyyy-MM-dd"), d.OnsetAgeYears),
        d.EncounterId,
        d.Reporting is null
            ? null
            : new ReportingGql(
                ToCamel(d.Reporting.Status.ToString()),
                d.Reporting.Attempts,
                d.Reporting.LastError));

    internal static string ToCamel(string value) =>
        char.ToLowerInvariant(value[0]) + value[1..];
}

public sealed record PatientGql(
    Guid Id,
    string SourceSystem,
    string FileNumber,
    string? Pesel,
    string FirstName,
    string LastName,
    IReadOnlyList<DiagnosisGql> Diagnoses)
{
    public static PatientGql From(Patient p, IEnumerable<Diagnosis> diagnoses) => new(
        p.Id,
        p.SourceSystem,
        p.FileNumber,
        p.Pesel,
        p.FirstName,
        p.LastName,
        diagnoses.Select(DiagnosisGql.From).ToList());
}

public sealed record UserError(string Code, string Message, string? Field);
