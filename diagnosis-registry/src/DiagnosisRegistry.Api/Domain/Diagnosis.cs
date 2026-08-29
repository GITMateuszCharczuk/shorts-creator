namespace DiagnosisRegistry.Api.Domain;

/// <summary>
/// Rozpoznanie postawione pacjentowi. Para (SourceSystem, SourceRecordId) jest kluczem
/// idempotencji: ten sam rekord przysłany drugi raz nie tworzy kopii.
/// </summary>
public class Diagnosis
{
    public Guid Id { get; set; }

    public Guid PatientId { get; set; }
    public Patient Patient { get; set; } = null!;

    /// <summary>Opcjonalne wskazanie wizyty, w czasie której powstało rozpoznanie.</summary>
    public string? EncounterId { get; set; }

    /// <summary>System kodowania (URI), z którego pochodzi kod.</summary>
    public required string CodeSystem { get; set; }

    /// <summary>Kod ICD-10 ze zbioru dopuszczalnych kodów.</summary>
    public required string IcdCode { get; set; }

    /// <summary>Opis słowny — zawsze przepisany ze zbioru ValueSet, nigdy z danych wejściowych.</summary>
    public required string CodeDisplay { get; set; }

    /// <summary>Data postawienia rozpoznania. Nie może być z przyszłości.</summary>
    public DateOnly RecordedDate { get; set; }

    public ClinicalStatus ClinicalStatus { get; set; }
    public VerificationStatus VerificationStatus { get; set; }

    /// <summary>Początek dolegliwości jako data — wyklucza się z <see cref="OnsetAgeYears"/>.</summary>
    public DateOnly? OnsetDate { get; set; }

    /// <summary>Początek dolegliwości jako wiek pacjenta w latach — wyklucza się z <see cref="OnsetDate"/>.</summary>
    public int? OnsetAgeYears { get; set; }

    /// <summary>System źródłowy, który przysłał rekord (SYS-A / SYS-B).</summary>
    public required string SourceSystem { get; set; }

    /// <summary>Identyfikator rekordu nadany przez system źródłowy.</summary>
    public required string SourceRecordId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public ReportingSubmission? Reporting { get; set; }
}
