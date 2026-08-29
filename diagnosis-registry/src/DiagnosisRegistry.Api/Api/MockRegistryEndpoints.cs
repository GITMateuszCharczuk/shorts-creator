using System.Collections.Concurrent;

namespace DiagnosisRegistry.Api.Api;

/// <summary>Licznik prób atrapy — prowadzony osobno dla każdego rozpoznania.</summary>
public sealed class MockRegistryState
{
    private readonly ConcurrentDictionary<string, int> _attempts = new();

    public int NextAttempt(string diagnosisId) =>
        _attempts.AddOrUpdate(diagnosisId, 1, (_, attempts) => attempts + 1);

    public IReadOnlyDictionary<string, int> Snapshot() => new Dictionary<string, int>(_attempts);
}

public sealed record MockReportRequest(string? DiagnosisId, string? IcdCode);

/// <summary>
/// Atrapa zewnętrznego rejestru sprawozdawczego, wołana wyłącznie po HTTP.
/// Dla każdego rozpoznania: pierwsze dwie próby odrzuca 503, trzecia i kolejne
/// przyjmują 202. Zgłoszenie bez identyfikatora rozpoznania albo bez kodu
/// odrzuca 400 — natychmiast i zawsze, bez zaliczania próby.
/// </summary>
public static class MockRegistryEndpoints
{
    public static void MapMockRegistryEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/external-registry/api");

        group.MapPost("/reports", (MockReportRequest request, MockRegistryState state) =>
        {
            if (string.IsNullOrWhiteSpace(request.DiagnosisId)
                || string.IsNullOrWhiteSpace(request.IcdCode))
            {
                return Results.Problem(
                    title: "Zgłoszenie musi nieść identyfikator rozpoznania i kod",
                    statusCode: StatusCodes.Status400BadRequest,
                    type: "urn:external-registry:problem:invalid-report");
            }

            var attempt = state.NextAttempt(request.DiagnosisId);
            if (attempt <= 2)
            {
                return Results.Problem(
                    title: "Rejestr chwilowo niedostępny — spróbuj ponownie",
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    type: "urn:external-registry:problem:unavailable",
                    extensions: new Dictionary<string, object?> { ["attempt"] = attempt });
            }

            return Results.Accepted(
                value: new { status = "accepted", diagnosisId = request.DiagnosisId, attempt });
        });

        // Podgląd liczników prób — wyłącznie do diagnostyki atrapy.
        group.MapGet("/reports/attempts", (MockRegistryState state) => Results.Ok(state.Snapshot()));
    }
}
