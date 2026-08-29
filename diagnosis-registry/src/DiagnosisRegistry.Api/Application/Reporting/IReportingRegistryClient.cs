namespace DiagnosisRegistry.Api.Application.Reporting;

public enum SubmissionOutcomeKind
{
    /// <summary>Rejestr przyjął zgłoszenie (202).</summary>
    Accepted,

    /// <summary>Błąd przejściowy (5xx, brak łączności) — wolno ponowić.</summary>
    TransientFailure,

    /// <summary>Odrzucenie z powodu treści zgłoszenia (4xx) — ponawianie nie ma sensu.</summary>
    PermanentFailure,
}

public sealed record SubmissionOutcome(SubmissionOutcomeKind Kind, string? Detail);

/// <summary>Klient rejestru sprawozdawczego. Rozmowa idzie po HTTP — atrapy nie wolno obchodzić.</summary>
public interface IReportingRegistryClient
{
    Task<SubmissionOutcome> SubmitAsync(Guid diagnosisId, string icdCode, CancellationToken ct);
}
