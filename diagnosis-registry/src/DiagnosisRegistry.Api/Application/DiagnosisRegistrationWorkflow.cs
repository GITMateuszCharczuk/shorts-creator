using DiagnosisRegistry.Api.Application.Reporting;
using DiagnosisRegistry.Api.Domain;

namespace DiagnosisRegistry.Api.Application;

/// <summary>
/// Pełny przebieg rejestracji: zapis rozpoznania, a po udanym zapisie nowego rekordu —
/// zgłoszenie do rejestru sprawozdawczego. Wynik zgłoszenia nie unieważnia rejestracji:
/// rozpoznanie zostaje zapisane niezależnie od losu zgłoszenia.
/// </summary>
public sealed class DiagnosisRegistrationWorkflow
{
    private readonly DiagnosisRegistrationService _registration;
    private readonly ReportingService _reporting;

    public DiagnosisRegistrationWorkflow(
        DiagnosisRegistrationService registration,
        ReportingService reporting)
    {
        _registration = registration;
        _reporting = reporting;
    }

    public async Task<OperationResult<RegistrationOutcome>> ExecuteAsync(
        RegisterDiagnosisRequest request, CancellationToken ct)
    {
        var result = await _registration.RegisterAsync(request, ct);
        if (result.IsSuccess && result.Value.Created)
            await _reporting.ReportAsync(result.Value.Diagnosis.Id, ct);
        return result;
    }
}
