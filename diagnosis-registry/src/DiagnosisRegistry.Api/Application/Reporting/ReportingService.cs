using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Api.Application.Reporting;

/// <summary>
/// Zgłasza zarejestrowane rozpoznanie do rejestru sprawozdawczego: najwyżej
/// <see cref="ReportingOptions.MaxAttempts"/> prób z przerwą między nimi,
/// ponawiane są wyłącznie błędy przejściowe. Po wyczerpaniu prób rozpoznanie
/// zostaje zapisane, a stan zgłoszenia jest widoczny przez API.
/// </summary>
public sealed class ReportingService
{
    private readonly RegistryDbContext _db;
    private readonly IReportingRegistryClient _client;
    private readonly ReportingOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<ReportingService> _logger;

    public ReportingService(
        RegistryDbContext db,
        IReportingRegistryClient client,
        IOptions<ReportingOptions> options,
        TimeProvider clock,
        ILogger<ReportingService> logger)
    {
        _db = db;
        _client = client;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    public async Task ReportAsync(Guid diagnosisId, CancellationToken ct)
    {
        var submission = await _db.ReportingSubmissions
            .Include(s => s.Diagnosis)
            .FirstOrDefaultAsync(s => s.DiagnosisId == diagnosisId, ct);
        if (submission is null)
            throw new InvalidOperationException(
                $"Rozpoznanie {diagnosisId} nie ma wiersza zgłoszenia sprawozdawczego.");

        if (submission.Status is ReportingStatus.Accepted or ReportingStatus.Rejected)
            return;

        while (submission.Attempts < _options.MaxAttempts)
        {
            if (submission.Attempts > 0)
                await Task.Delay(TimeSpan.FromMilliseconds(_options.RetryDelayMs), ct);

            submission.Attempts++;
            submission.LastAttemptAt = _clock.GetUtcNow();

            var outcome = await _client.SubmitAsync(diagnosisId, submission.Diagnosis.IcdCode, ct);
            switch (outcome.Kind)
            {
                case SubmissionOutcomeKind.Accepted:
                    submission.Status = ReportingStatus.Accepted;
                    submission.LastError = null;
                    await _db.SaveChangesAsync(ct);
                    _logger.LogInformation(
                        "Rejestr przyjął zgłoszenie rozpoznania {DiagnosisId} w próbie {Attempt}.",
                        diagnosisId, submission.Attempts);
                    return;

                case SubmissionOutcomeKind.PermanentFailure:
                    // Odrzucenie z powodu treści zgłoszenia nie jest przejściowe — nie ponawiamy.
                    submission.Status = ReportingStatus.Rejected;
                    submission.LastError = outcome.Detail;
                    await _db.SaveChangesAsync(ct);
                    _logger.LogWarning(
                        "Rejestr odrzucił zgłoszenie rozpoznania {DiagnosisId}: {Detail}",
                        diagnosisId, outcome.Detail);
                    return;

                case SubmissionOutcomeKind.TransientFailure:
                    submission.LastError = outcome.Detail;
                    await _db.SaveChangesAsync(ct);
                    _logger.LogWarning(
                        "Próba {Attempt}/{Max} zgłoszenia rozpoznania {DiagnosisId} nieudana (przejściowo): {Detail}",
                        submission.Attempts, _options.MaxAttempts, diagnosisId, outcome.Detail);
                    break;
            }
        }

        // Rejestr milczy po wyczerpaniu prób: rozpoznanie zostaje zapisane,
        // a niepowodzenie nie znika po cichu — stan Failed widać przez API.
        submission.Status = ReportingStatus.Failed;
        await _db.SaveChangesAsync(ct);
        _logger.LogError(
            "Zgłoszenie rozpoznania {DiagnosisId} nieudane po {Max} próbach — stan Failed widoczny w API.",
            diagnosisId, _options.MaxAttempts);
    }
}
