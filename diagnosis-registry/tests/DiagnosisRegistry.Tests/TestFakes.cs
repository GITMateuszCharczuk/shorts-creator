using DiagnosisRegistry.Api.Application.ValueSets;

namespace DiagnosisRegistry.Tests;

/// <summary>Zbiór kodów w pamięci — testy walidacji nie czytają plików ani sieci.</summary>
public sealed class FakeValueSet : IValueSet
{
    public const string Icd10 = "http://hl7.org/fhir/sid/icd-10";

    private readonly Dictionary<string, ValueSetConcept> _concepts;

    public FakeValueSet()
    {
        var concepts = new[]
        {
            new ValueSetConcept(Icd10, "I10", "Nadciśnienie samoistne (pierwotne)", false),
            new ValueSetConcept(Icd10, "E11", "Cukrzyca insulinoniezależna (typu 2)", false),
            new ValueSetConcept(Icd10, "J06.9", "Ostre zakażenie górnych dróg oddechowych", false),
            new ValueSetConcept(Icd10, "M54.5", "Ból okolicy lędźwiowo-krzyżowej", false),
            new ValueSetConcept(Icd10, "F32.9", "Epizod depresyjny, nieokreślony", false),
            new ValueSetConcept(Icd10, "U07.2", "COVID-19, wirus niezidentyfikowany", true),
        };
        _concepts = concepts.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
    }

    public string Url => "https://przychodnia.example.org/fhir/ValueSet/icd10-rozpoznania";
    public string CodingSystem => Icd10;
    public IReadOnlyList<ValueSetConcept> Concepts => _concepts.Values.ToList();

    public ValueSetConcept? Find(string code) =>
        _concepts.TryGetValue(code, out var concept) ? concept : null;
}

/// <summary>Zegar zatrzymany na znanej chwili — walidacja daty jest deterministyczna.</summary>
public sealed class FrozenClock : TimeProvider
{
    private readonly DateTimeOffset _now;

    public FrozenClock(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
