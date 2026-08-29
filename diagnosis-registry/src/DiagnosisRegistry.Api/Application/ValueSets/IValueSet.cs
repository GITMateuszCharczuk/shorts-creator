namespace DiagnosisRegistry.Api.Application.ValueSets;

/// <summary>Pojedynczy wpis zbioru. <see cref="Inactive"/> oznacza kod wycofany.</summary>
public sealed record ValueSetConcept(string System, string Code, string Display, bool Inactive);

/// <summary>
/// Zbiór dopuszczalnych kodów rozpoznań, wczytany raz przy starcie aplikacji
/// ze statycznego zasobu ValueSet (JSON). Sprawdzenie kodu działa bez dostępu do sieci.
/// </summary>
public interface IValueSet
{
    /// <summary>Adres kanoniczny zbioru.</summary>
    string Url { get; }

    /// <summary>System kodowania, z którego pochodzą kody zbioru.</summary>
    string CodingSystem { get; }

    IReadOnlyList<ValueSetConcept> Concepts { get; }

    /// <summary>Zwraca wpis dla kodu albo null, gdy kodu nie ma w zbiorze.</summary>
    ValueSetConcept? Find(string code);
}
