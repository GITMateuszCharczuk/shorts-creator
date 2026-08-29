using DiagnosisRegistry.Api.Application;
using HotChocolate;

namespace DiagnosisRegistry.Api.GraphQL;

public sealed record ChangeClinicalStatusInput(Guid DiagnosisId, string NewStatus);

/// <summary>Odmowa wraca w danych odpowiedzi (pole errors), nie wyjątkiem.</summary>
public sealed record ChangeClinicalStatusPayload(
    DiagnosisGql? Diagnosis,
    IReadOnlyList<UserError> Errors);

public class Mutation
{
    /// <summary>
    /// Zmiana statusu klinicznego rozpoznania. Zabronione przejście (wyleczone -> aktywne)
    /// wraca jako błąd w payloadzie — klient dostaje dane, nie wyjątek transportu.
    /// </summary>
    public async Task<ChangeClinicalStatusPayload> ChangeClinicalStatus(
        ChangeClinicalStatusInput input,
        [Service] DiagnosisStatusService statusService,
        CancellationToken ct)
    {
        var result = await statusService.ChangeClinicalStatusAsync(
            input.DiagnosisId, input.NewStatus, ct);

        return result.IsSuccess
            ? new ChangeClinicalStatusPayload(DiagnosisGql.From(result.Value), Array.Empty<UserError>())
            : new ChangeClinicalStatusPayload(
                null,
                result.Violations.Select(v => new UserError(v.Code, v.Message, v.Field)).ToList());
    }
}
