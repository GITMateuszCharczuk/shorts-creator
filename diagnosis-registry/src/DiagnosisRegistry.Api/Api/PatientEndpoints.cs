using DiagnosisRegistry.Api.Application;

namespace DiagnosisRegistry.Api.Api;

public static class PatientEndpoints
{
    public static void MapPatientEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/patients");

        group.MapPost("/", async (
            CreatePatientRequest request, PatientService patients, CancellationToken ct) =>
        {
            var result = await patients.CreateAsync(request, ct);
            return result.IsSuccess
                ? Results.Created(
                    $"/api/patients/{result.Value.Id}", PatientResponse.From(result.Value))
                : ProblemResults.From(result.Kind, result.Violations);
        });

        // Wyszukanie pacjenta po numerze PESEL albo po numerze kartoteki.
        // Numer kartoteki obecny w obu systemach bez wskazania sourceSystem
        // jest niejednoznaczny i kończy się odmową zamiast zgadywaniem osoby.
        group.MapGet("/", async (
            string? pesel,
            string? fileNumber,
            string? sourceSystem,
            PatientService patients,
            CancellationToken ct) =>
        {
            var result = await patients.SearchAsync(pesel, fileNumber, sourceSystem, ct);
            return result.IsSuccess
                ? Results.Ok(PatientResponse.From(result.Value))
                : ProblemResults.From(result.Kind, result.Violations);
        });

        group.MapGet("/{id:guid}", async (
            Guid id, PatientService patients, CancellationToken ct) =>
        {
            var result = await patients.GetAsync(id, ct);
            return result.IsSuccess
                ? Results.Ok(PatientResponse.From(result.Value))
                : ProblemResults.From(result.Kind, result.Violations);
        });

        // Rozpoznania pacjenta: filtr po statusie klinicznym, sortowanie po dacie
        // postawienia, stronicowanie z twardym górnym limitem rozmiaru strony.
        group.MapGet("/{id:guid}/diagnoses", async (
            Guid id,
            string? clinicalStatus,
            string? order,
            int? page,
            int? pageSize,
            DiagnosisQueryService queries,
            CancellationToken ct) =>
        {
            var result = await queries.ListForPatientAsync(
                id, clinicalStatus, order, page, pageSize, ct);
            if (!result.IsSuccess)
                return ProblemResults.From(result.Kind, result.Violations);

            var pageResult = result.Value;
            return Results.Ok(new PagedResponse<DiagnosisResponse>(
                pageResult.Items.Select(DiagnosisResponse.From).ToList(),
                pageResult.Page,
                pageResult.PageSize,
                pageResult.TotalCount));
        });
    }
}
