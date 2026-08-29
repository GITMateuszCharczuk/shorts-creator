namespace DiagnosisRegistry.Api.Application;

/// <summary>Ustawienia rejestru — polityka jest danymi konfiguracji, nie stałymi w kodzie.</summary>
public sealed class RegistryOptions
{
    public const string SectionName = "Registry";

    /// <summary>Dopuszczalne identyfikatory systemów źródłowych.</summary>
    public string[] SourceSystems { get; set; } = ["SYS-A", "SYS-B"];

    /// <summary>Twardy górny limit rozmiaru strony — klient go nie przeskoczy.</summary>
    public int MaxPageSize { get; set; } = 50;

    public int DefaultPageSize { get; set; } = 20;
}

/// <summary>Ustawienia zgłaszania do rejestru sprawozdawczego.</summary>
public sealed class ReportingOptions
{
    public const string SectionName = "Reporting";

    /// <summary>Adres bazowy rejestru sprawozdawczego (atrapy) — rozmowa idzie po HTTP.</summary>
    public string BaseUrl { get; set; } = "http://localhost:5080";

    /// <summary>Łączna liczba prób zgłoszenia (ponawiane są wyłącznie błędy przejściowe).</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Przerwa między próbami.</summary>
    public int RetryDelayMs { get; set; } = 500;
}
