using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Domain;
using Microsoft.Extensions.Options;

namespace DiagnosisRegistry.Tests;

public class RegisterDiagnosisValidatorTests
{
    private static readonly DateOnly Today = new(2026, 8, 29);

    private static RegisterDiagnosisValidator CreateValidator() => new(
        new FakeValueSet(),
        Options.Create(new RegistryOptions()),
        new FrozenClock(new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero)));

    private static RegisterDiagnosisRequest ValidRequest() => new(
        "SYS-A",
        "REC-1",
        new PatientRefDto(null, "K-1001"),
        null,
        new CodeDto(FakeValueSet.Icd10, "I10", "opis z wejścia"),
        Today,
        "active",
        "confirmed",
        new OnsetDto(new DateOnly(2026, 1, 1), null));

    [Fact]
    public void Valid_request_passes_and_display_comes_from_value_set()
    {
        var (violations, parsed) = CreateValidator().Validate(ValidRequest());

        Assert.Empty(violations);
        Assert.NotNull(parsed);
        // Opis słowny pochodzi ze zbioru, nie z danych wejściowych.
        Assert.Equal("Nadciśnienie samoistne (pierwotne)", parsed!.Concept.Display);
    }

    [Fact]
    public void All_violations_are_collected_at_once_not_first_encountered()
    {
        var request = new RegisterDiagnosisRequest(
            "SYS-X",                                   // nieznany system źródłowy
            null,                                      // brak identyfikatora rekordu
            new PatientRefDto(null, "K-1001"),
            null,
            new CodeDto(FakeValueSet.Icd10, "X99.9", null),  // kod spoza zbioru
            Today.AddDays(30),                         // data z przyszłości
            "zombie",                                  // zły status kliniczny
            "confirmed",
            new OnsetDto(new DateOnly(2026, 1, 1), 40)); // data i wiek naraz

        var (violations, parsed) = CreateValidator().Validate(request);

        Assert.Null(parsed);
        var codes = violations.Select(v => v.Code).ToHashSet();
        Assert.Contains("source-system-unknown", codes);
        Assert.Contains("source-record-id-missing", codes);
        Assert.Contains("code-unknown", codes);
        Assert.Contains("recorded-date-in-future", codes);
        Assert.Contains("clinical-status-invalid", codes);
        Assert.Contains("onset-ambiguous", codes);
        Assert.True(violations.Count >= 6);
    }

    [Fact]
    public void Recorded_date_in_future_is_rejected()
    {
        var request = ValidRequest() with { RecordedDate = Today.AddDays(1) };

        var (violations, _) = CreateValidator().Validate(request);

        Assert.Contains(violations, v => v.Code == "recorded-date-in-future");
    }

    [Fact]
    public void Recorded_date_today_is_accepted()
    {
        var (violations, _) = CreateValidator().Validate(ValidRequest());

        Assert.DoesNotContain(violations, v => v.Code == "recorded-date-in-future");
    }

    [Fact]
    public void Retired_code_is_rejected()
    {
        var request = ValidRequest() with
        {
            Code = new CodeDto(FakeValueSet.Icd10, "U07.2", null),
        };

        var (violations, _) = CreateValidator().Validate(request);

        Assert.Contains(violations, v => v.Code == "code-retired");
    }

    [Fact]
    public void Foreign_coding_system_is_rejected()
    {
        var request = ValidRequest() with
        {
            Code = new CodeDto("http://snomed.info/sct", "I10", null),
        };

        var (violations, _) = CreateValidator().Validate(request);

        Assert.Contains(violations, v => v.Code == "code-system-mismatch");
    }

    [Fact]
    public void Onset_as_date_alone_or_age_alone_is_accepted()
    {
        var byDate = ValidRequest() with { Onset = new OnsetDto(new DateOnly(2026, 1, 1), null) };
        var byAge = ValidRequest() with { Onset = new OnsetDto(null, 43) };

        Assert.Empty(CreateValidator().Validate(byDate).Violations);
        Assert.Empty(CreateValidator().Validate(byAge).Violations);
    }

    [Fact]
    public void Onset_as_both_date_and_age_is_rejected()
    {
        var request = ValidRequest() with { Onset = new OnsetDto(new DateOnly(2026, 1, 1), 43) };

        var (violations, _) = CreateValidator().Validate(request);

        Assert.Contains(violations, v => v.Code == "onset-ambiguous");
    }
}
