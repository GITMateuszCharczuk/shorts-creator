using System.Net;
using DiagnosisRegistry.Api.Application.Reporting;

namespace DiagnosisRegistry.Api.Infrastructure;

/// <summary>
/// Klient HTTP atrapy rejestru sprawozdawczego. Klasyfikuje odpowiedzi:
/// 202 = przyjęte, 4xx = odrzucenie treści (trwałe), 5xx i błędy łączności = przejściowe.
/// </summary>
public sealed class ReportingRegistryHttpClient : IReportingRegistryClient
{
    private readonly HttpClient _http;

    public ReportingRegistryHttpClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<SubmissionOutcome> SubmitAsync(
        Guid diagnosisId, string icdCode, CancellationToken ct)
    {
        try
        {
            using var response = await _http.PostAsJsonAsync(
                "external-registry/api/reports",
                new { diagnosisId, icdCode },
                ct);

            return Classify(response.StatusCode);
        }
        catch (HttpRequestException ex)
        {
            return new SubmissionOutcome(
                SubmissionOutcomeKind.TransientFailure, $"Brak łączności z rejestrem: {ex.Message}");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return new SubmissionOutcome(
                SubmissionOutcomeKind.TransientFailure, "Rejestr nie odpowiedział w limicie czasu.");
        }
    }

    public static SubmissionOutcome Classify(HttpStatusCode statusCode)
    {
        var code = (int)statusCode;
        return code switch
        {
            StatusCodes.Status202Accepted => new SubmissionOutcome(SubmissionOutcomeKind.Accepted, null),
            >= 400 and < 500 => new SubmissionOutcome(
                SubmissionOutcomeKind.PermanentFailure,
                $"Rejestr odrzucił zgłoszenie z powodu treści (HTTP {code})."),
            _ => new SubmissionOutcome(
                SubmissionOutcomeKind.TransientFailure,
                $"Rejestr niedostępny (HTTP {code})."),
        };
    }
}
