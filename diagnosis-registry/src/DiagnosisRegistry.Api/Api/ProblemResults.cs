using DiagnosisRegistry.Api.Domain;

namespace DiagnosisRegistry.Api.Api;

/// <summary>
/// Tłumaczy odmowę domenową na odpowiedź application/problem+json. Warstwa HTTP tylko
/// mapuje wynik na kod — nie zna reguł i nie widzi wyjątków. Wszystkie naruszenia
/// trafiają do klienta naraz, w rozszerzeniu "violations".
/// </summary>
public static class ProblemResults
{
    public static IResult From(RefusalKind kind, IReadOnlyList<Violation> violations)
    {
        var (status, title, type) = kind switch
        {
            RefusalKind.NotFound => (
                StatusCodes.Status404NotFound,
                "Zasób nie istnieje",
                "urn:diagnosis-registry:problem:not-found"),
            RefusalKind.Conflict => (
                StatusCodes.Status409Conflict,
                "Operacja koliduje ze stanem zasobu",
                "urn:diagnosis-registry:problem:conflict"),
            _ => (
                StatusCodes.Status400BadRequest,
                "Żądanie narusza reguły rejestru",
                "urn:diagnosis-registry:problem:validation"),
        };

        return Results.Problem(
            title: title,
            statusCode: status,
            type: type,
            extensions: new Dictionary<string, object?>
            {
                ["violations"] = violations
                    .Select(v => new { code = v.Code, field = v.Field, message = v.Message })
                    .ToArray(),
            });
    }
}
