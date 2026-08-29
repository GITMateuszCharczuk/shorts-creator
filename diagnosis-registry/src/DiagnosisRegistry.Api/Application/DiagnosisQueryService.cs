using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Api.Application;

public sealed class DiagnosisQueryService
{
    private readonly RegistryDbContext _db;
    private readonly RegistryOptions _options;

    public DiagnosisQueryService(RegistryDbContext db, IOptions<RegistryOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<OperationResult<Diagnosis>> GetAsync(Guid id, CancellationToken ct)
    {
        var diagnosis = await _db.Diagnoses
            .Include(d => d.Reporting)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == id, ct);
        return diagnosis is null
            ? OperationResult<Diagnosis>.Refusal(
                RefusalKind.NotFound,
                new Violation("diagnosis-not-found", "Rozpoznanie o podanym identyfikatorze nie istnieje."))
            : OperationResult<Diagnosis>.Success(diagnosis);
    }

    /// <summary>
    /// Rozpoznania wskazanego pacjenta: filtr po statusie klinicznym, sortowanie po dacie
    /// postawienia, stronicowanie z twardym górnym limitem rozmiaru strony.
    /// </summary>
    public async Task<OperationResult<PagedResponse<Diagnosis>>> ListForPatientAsync(
        Guid patientId,
        string? clinicalStatus,
        string? order,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        var violations = new List<Violation>();

        ClinicalStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(clinicalStatus))
        {
            if (EnumParser.TryParse<ClinicalStatus>(clinicalStatus, out var parsed))
                statusFilter = parsed;
            else
                violations.Add(new Violation(
                    "clinical-status-invalid",
                    $"Status kliniczny musi być jednym z: {EnumParser.AllowedValues<ClinicalStatus>()}.",
                    "clinicalStatus"));
        }

        var descending = true;
        if (!string.IsNullOrWhiteSpace(order))
        {
            switch (order.ToLowerInvariant())
            {
                case "asc":
                    descending = false;
                    break;
                case "desc":
                    break;
                default:
                    violations.Add(new Violation(
                        "order-invalid", "Kierunek sortowania musi być 'asc' albo 'desc'.", "order"));
                    break;
            }
        }

        if (violations.Count > 0)
            return OperationResult<PagedResponse<Diagnosis>>.Refusal(RefusalKind.Validation, violations);

        if (!await _db.Patients.AnyAsync(p => p.Id == patientId, ct))
        {
            return OperationResult<PagedResponse<Diagnosis>>.Refusal(
                RefusalKind.NotFound,
                new Violation("patient-not-found", "Pacjent o podanym identyfikatorze nie istnieje."));
        }

        var (effectivePage, effectivePageSize) = Paging.Clamp(page, pageSize, _options);

        var query = _db.Diagnoses
            .Include(d => d.Reporting)
            .AsNoTracking()
            .Where(d => d.PatientId == patientId);
        if (statusFilter is not null)
            query = query.Where(d => d.ClinicalStatus == statusFilter);

        var total = await query.CountAsync(ct);

        var ordered = descending
            ? query.OrderByDescending(d => d.RecordedDate).ThenBy(d => d.Id)
            : query.OrderBy(d => d.RecordedDate).ThenBy(d => d.Id);

        var items = await ordered
            .Skip((effectivePage - 1) * effectivePageSize)
            .Take(effectivePageSize)
            .ToListAsync(ct);

        return OperationResult<PagedResponse<Diagnosis>>.Success(
            new PagedResponse<Diagnosis>(items, effectivePage, effectivePageSize, total));
    }
}

public static class Paging
{
    /// <summary>
    /// Przycina parametry stronicowania: strona co najmniej 1, rozmiar strony w przedziale
    /// [1, MaxPageSize]. Twardy górny limit — klient go nie przeskoczy.
    /// </summary>
    public static (int Page, int PageSize) Clamp(int? page, int? pageSize, RegistryOptions options)
    {
        var effectivePage = Math.Max(page ?? 1, 1);
        var effectivePageSize = Math.Clamp(
            pageSize ?? options.DefaultPageSize, 1, options.MaxPageSize);
        return (effectivePage, effectivePageSize);
    }
}
