namespace DiagnosisRegistry.Api.Domain;

/// <summary>
/// Stan zgłoszenia rozpoznania do rejestru sprawozdawczego. Wiersz powstaje w tej samej
/// transakcji co rozpoznanie, więc nieudane zgłoszenie nigdy nie znika po cichu —
/// jego stan jest widoczny przez API.
/// </summary>
public class ReportingSubmission
{
    public Guid Id { get; set; }

    public Guid DiagnosisId { get; set; }
    public Diagnosis Diagnosis { get; set; } = null!;

    public ReportingStatus Status { get; set; } = ReportingStatus.Pending;

    /// <summary>Liczba wykonanych prób zgłoszenia.</summary>
    public int Attempts { get; set; }

    /// <summary>Opis ostatniego niepowodzenia (dla operatora; nie trafia do rejestru).</summary>
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
}
