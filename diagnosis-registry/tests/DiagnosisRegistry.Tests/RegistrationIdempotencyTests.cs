using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Tests;

/// <summary>
/// Serwis rejestracji na prawdziwym SQLite w pamięci: ten sam rekord źródłowy
/// przysłany dwa razy nie tworzy kopii ani nie kończy się błędem.
/// </summary>
public sealed class RegistrationIdempotencyTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly RegistryDbContext _db;
    private readonly DiagnosisRegistrationService _service;

    public RegistrationIdempotencyTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<RegistryDbContext>()
            .UseSqlite(_connection)
            .Options;
        _db = new RegistryDbContext(options);
        _db.Database.Migrate();

        var clock = new FrozenClock(new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero));
        _service = new DiagnosisRegistrationService(
            _db,
            new RegisterDiagnosisValidator(
                new FakeValueSet(), Options.Create(new RegistryOptions()), clock),
            clock,
            NullLogger<DiagnosisRegistrationService>.Instance);

        _db.Patients.Add(new Patient
        {
            Id = Guid.NewGuid(),
            SourceSystem = "SYS-A",
            FileNumber = "K-1001",
            Pesel = "79010112345",
            FirstName = "Anna",
            LastName = "Nowak",
        });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private static RegisterDiagnosisRequest Request() => new(
        "SYS-A",
        "REC-0001",
        new PatientRefDto(null, "K-1001"),
        null,
        new CodeDto(FakeValueSet.Icd10, "I10", null),
        new DateOnly(2026, 5, 10),
        "active",
        "confirmed",
        new OnsetDto(null, 43));

    [Fact]
    public async Task Same_source_record_delivered_twice_creates_no_copy_and_no_error()
    {
        var first = await _service.RegisterAsync(Request(), CancellationToken.None);
        var second = await _service.RegisterAsync(Request(), CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.True(first.Value.Created);
        Assert.True(second.IsSuccess);
        Assert.False(second.Value.Created);
        Assert.Equal(first.Value.Diagnosis.Id, second.Value.Diagnosis.Id);
        Assert.Equal(1, await _db.Diagnoses.CountAsync());
    }

    [Fact]
    public async Task Registration_persists_reporting_row_in_the_same_transaction()
    {
        var result = await _service.RegisterAsync(Request(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var submission = await _db.ReportingSubmissions
            .SingleAsync(s => s.DiagnosisId == result.Value.Diagnosis.Id);
        Assert.Equal(ReportingStatus.Pending, submission.Status);
    }

    [Fact]
    public async Task Refusal_lists_all_violations_and_persists_nothing()
    {
        var bad = Request() with
        {
            RecordedDate = new DateOnly(2027, 1, 1),
            Code = new CodeDto(FakeValueSet.Icd10, "X99.9", null),
        };

        var result = await _service.RegisterAsync(bad, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(RefusalKind.Validation, result.Kind);
        Assert.Contains(result.Violations, v => v.Code == "recorded-date-in-future");
        Assert.Contains(result.Violations, v => v.Code == "code-unknown");
        Assert.Equal(0, await _db.Diagnoses.CountAsync());
    }
}
