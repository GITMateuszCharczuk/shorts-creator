using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using HotChocolate;
using Microsoft.EntityFrameworkCore;

namespace DiagnosisRegistry.Api.GraphQL;

public class Query
{
    /// <summary>
    /// Pacjent po numerze PESEL albo numerze kartoteki (z sourceSystem, gdy numer
    /// występuje w obu systemach), razem z rozpoznaniami i ich kodami — jedno
    /// zapytanie z zagnieżdżeniem pacjent -> rozpoznania -> kod.
    /// </summary>
    public async Task<PatientGql?> GetPatient(
        string? pesel,
        string? fileNumber,
        string? sourceSystem,
        string? clinicalStatus,
        [Service] PatientService patients,
        [Service] IDbContextFactory<RegistryDbContext> dbFactory,
        CancellationToken ct)
    {
        var search = await patients.SearchAsync(pesel, fileNumber, sourceSystem, ct);
        if (!search.IsSuccess)
        {
            if (search.Kind == RefusalKind.NotFound)
                return null;

            throw new GraphQLException(
                search.Violations
                    .Select(v => ErrorBuilder.New()
                        .SetMessage(v.Message)
                        .SetCode(v.Code)
                        .Build())
                    .ToArray());
        }

        ClinicalStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(clinicalStatus))
        {
            if (!EnumParser.TryParse<ClinicalStatus>(clinicalStatus, out var parsed))
            {
                throw new GraphQLException(ErrorBuilder.New()
                    .SetMessage($"Status kliniczny musi być jednym z: {EnumParser.AllowedValues<ClinicalStatus>()}.")
                    .SetCode("clinical-status-invalid")
                    .Build());
            }

            statusFilter = parsed;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Diagnoses
            .Include(d => d.Reporting)
            .AsNoTracking()
            .Where(d => d.PatientId == search.Value.Id);
        if (statusFilter is not null)
            query = query.Where(d => d.ClinicalStatus == statusFilter);

        var diagnoses = await query
            .OrderByDescending(d => d.RecordedDate)
            .ThenBy(d => d.Id)
            .ToListAsync(ct);

        return PatientGql.From(search.Value, diagnoses);
    }

    /// <summary>Zbiór dopuszczalnych kodów — do wglądu, sprawdzenie działa lokalnie.</summary>
    public IReadOnlyList<CodeGql> GetValueSetCodes(
        [Service] Application.ValueSets.IValueSet valueSet) =>
        valueSet.Concepts
            .Select(c => new CodeGql(c.System, c.Code, c.Inactive ? $"{c.Display} [wycofany]" : c.Display))
            .ToList();
}
