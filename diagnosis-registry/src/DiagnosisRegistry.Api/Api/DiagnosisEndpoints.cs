using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Infrastructure;

namespace DiagnosisRegistry.Api.Api;

public static class DiagnosisEndpoints
{
    public static void MapDiagnosisEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnoses");

        // Rejestracja rozpoznania. 201 + Location dla nowego rekordu; ten sam rekord
        // źródłowy przysłany ponownie daje 200 + Location istniejącego rozpoznania.
        group.MapPost("/", async (
            RegisterDiagnosisRequest request,
            DiagnosisRegistrationWorkflow workflow,
            HttpContext http,
            CancellationToken ct) =>
        {
            var result = await workflow.ExecuteAsync(request, ct);
            if (!result.IsSuccess)
                return ProblemResults.From(result.Kind, result.Violations);

            var outcome = result.Value;
            var location = $"/api/diagnoses/{outcome.Diagnosis.Id}";
            var body = DiagnosisResponse.From(outcome.Diagnosis);

            if (outcome.Created)
                return Results.Created(location, body);

            http.Response.Headers.Location = location;
            return Results.Ok(body);
        });

        group.MapGet("/{id:guid}", async (
            Guid id, DiagnosisQueryService queries, CancellationToken ct) =>
        {
            var result = await queries.GetAsync(id, ct);
            return result.IsSuccess
                ? Results.Ok(DiagnosisResponse.From(result.Value))
                : ProblemResults.From(result.Kind, result.Violations);
        });

        // Zmiana statusu klinicznego. Przejście wyleczone -> aktywne kończy się 409.
        group.MapPut("/{id:guid}/clinical-status", async (
            Guid id,
            ChangeClinicalStatusRequest request,
            DiagnosisStatusService statusService,
            CancellationToken ct) =>
        {
            var result = await statusService.ChangeClinicalStatusAsync(id, request.ClinicalStatus, ct);
            return result.IsSuccess
                ? Results.Ok(DiagnosisResponse.From(result.Value))
                : ProblemResults.From(result.Kind, result.Violations);
        });
    }

    public static void MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        // Zestawienie liczby rozpoznań po kodzie ICD-10, malejąco — SQL przez Dappera.
        app.MapGet("/api/stats/diagnoses-by-code", async (
            int? page,
            int? pageSize,
            DiagnosisStatsRepository stats,
            Microsoft.Extensions.Options.IOptions<RegistryOptions> options,
            CancellationToken ct) =>
        {
            var (effectivePage, effectivePageSize) = Paging.Clamp(page, pageSize, options.Value);
            return Results.Ok(await stats.CountByCodeAsync(effectivePage, effectivePageSize, ct));
        });
    }
}
