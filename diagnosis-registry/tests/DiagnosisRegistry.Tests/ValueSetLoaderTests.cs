using DiagnosisRegistry.Api.Infrastructure;

namespace DiagnosisRegistry.Tests;

public class ValueSetLoaderTests
{
    private static string ResourcePath()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "DiagnosisRegistry.Api", "Resources", "valueset-icd10.json");
        return Path.GetFullPath(path);
    }

    [Fact]
    public void Static_value_set_resource_loads_and_validates_offline()
    {
        var valueSet = JsonFileValueSet.LoadFromFile(ResourcePath());

        Assert.Equal("https://przychodnia.example.org/fhir/ValueSet/icd10-rozpoznania", valueSet.Url);
        Assert.Equal("http://hl7.org/fhir/sid/icd-10", valueSet.CodingSystem);
        Assert.True(valueSet.Concepts.Count(c => !c.Inactive) >= 5);

        var known = valueSet.Find("I10");
        Assert.NotNull(known);
        Assert.False(known!.Inactive);
        Assert.Equal("Nadciśnienie samoistne (pierwotne)", known.Display);

        var retired = valueSet.Find("U07.2");
        Assert.NotNull(retired);
        Assert.True(retired!.Inactive);

        Assert.Null(valueSet.Find("X99.9"));
    }
}
