using System.Text.Json;
using DiagnosisRegistry.Api.Application.ValueSets;

namespace DiagnosisRegistry.Api.Infrastructure;

/// <summary>
/// Implementacja <see cref="IValueSet"/> na statycznym zasobie FHIR ValueSet z pliku JSON.
/// Czyta rozwinięcie zbioru (expansion.contains), więc sprawdzenie kodu nie wymaga sieci.
/// </summary>
public sealed class JsonFileValueSet : IValueSet
{
    private readonly Dictionary<string, ValueSetConcept> _byCode;

    public string Url { get; }
    public string CodingSystem { get; }
    public IReadOnlyList<ValueSetConcept> Concepts { get; }

    private JsonFileValueSet(string url, string codingSystem, List<ValueSetConcept> concepts)
    {
        Url = url;
        CodingSystem = codingSystem;
        Concepts = concepts;
        _byCode = concepts.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
    }

    public ValueSetConcept? Find(string code) =>
        _byCode.TryGetValue(code, out var concept) ? concept : null;

    public static JsonFileValueSet LoadFromFile(string path)
    {
        using var stream = File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        if (root.GetProperty("resourceType").GetString() != "ValueSet")
            throw new InvalidDataException($"Plik {path} nie jest zasobem ValueSet.");

        var url = root.GetProperty("url").GetString()
            ?? throw new InvalidDataException("ValueSet nie ma adresu kanonicznego (url).");

        var codingSystem = root.GetProperty("compose").GetProperty("include")[0]
            .GetProperty("system").GetString()
            ?? throw new InvalidDataException("ValueSet nie wskazuje systemu kodowania.");

        var concepts = new List<ValueSetConcept>();
        foreach (var entry in root.GetProperty("expansion").GetProperty("contains").EnumerateArray())
        {
            var system = entry.GetProperty("system").GetString() ?? codingSystem;
            var code = entry.GetProperty("code").GetString()
                ?? throw new InvalidDataException("Wpis expansion.contains bez kodu.");
            var display = entry.GetProperty("display").GetString()
                ?? throw new InvalidDataException($"Kod {code} nie ma opisu słownego.");
            var inactive = entry.TryGetProperty("inactive", out var flag) && flag.GetBoolean();
            concepts.Add(new ValueSetConcept(system, code, display, inactive));
        }

        if (concepts.Count(c => !c.Inactive) < 5)
            throw new InvalidDataException("ValueSet musi zawierać co najmniej pięć aktywnych kodów.");

        return new JsonFileValueSet(url, codingSystem, concepts);
    }
}
