using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DiagnosisRegistry.Api.Application;

public sealed class DiagnosisStatusService
{
    private readonly RegistryDbContext _db;

    public DiagnosisStatusService(RegistryDbContext db)
    {
        _db = db;
    }

    public async Task<OperationResult<Diagnosis>> ChangeClinicalStatusAsync(
        Guid diagnosisId, string? newStatus, CancellationToken ct)
    {
        if (!EnumParser.TryParse<ClinicalStatus>(newStatus, out var target))
        {
            return OperationResult<Diagnosis>.Refusal(
                RefusalKind.Validation,
                new Violation(
                    "clinical-status-invalid",
                    $"Status kliniczny musi być jednym z: {EnumParser.AllowedValues<ClinicalStatus>()}.",
                    "clinicalStatus"));
        }

        var diagnosis = await _db.Diagnoses
            .Include(d => d.Reporting)
            .FirstOrDefaultAsync(d => d.Id == diagnosisId, ct);
        if (diagnosis is null)
        {
            return OperationResult<Diagnosis>.Refusal(
                RefusalKind.NotFound,
                new Violation("diagnosis-not-found", "Rozpoznanie o podanym identyfikatorze nie istnieje."));
        }

        if (!DiagnosisRules.IsTransitionAllowed(diagnosis.ClinicalStatus, target))
        {
            return OperationResult<Diagnosis>.Refusal(
                RefusalKind.Conflict,
                new Violation(
                    "clinical-status-transition-forbidden",
                    "Przejście z wyleczonego na aktywne jest zabronione — powrót choroby rejestruje się jako nawrót (recurrence).",
                    "clinicalStatus"));
        }

        diagnosis.ClinicalStatus = target;
        await _db.SaveChangesAsync(ct);
        return OperationResult<Diagnosis>.Success(diagnosis);
    }
}
