namespace DiagnosisRegistry.Api.Domain;

/// <summary>
/// Pacjent. Numer kartoteki (<see cref="FileNumber"/>) jest unikatowy tylko w obrębie
/// systemu źródłowego — ten sam numer w SYS-A i SYS-B oznacza dwie różne osoby,
/// dlatego klucz naturalny to para (SourceSystem, FileNumber).
/// </summary>
public class Patient
{
    public Guid Id { get; set; }

    /// <summary>System źródłowy, z którego pochodzi kartoteka (SYS-A / SYS-B).</summary>
    public required string SourceSystem { get; set; }

    /// <summary>Numer kartoteki — unikatowy w obrębie jednego systemu źródłowego.</summary>
    public required string FileNumber { get; set; }

    /// <summary>PESEL — globalnie unikatowy, gdy znany.</summary>
    public string? Pesel { get; set; }

    public required string FirstName { get; set; }
    public required string LastName { get; set; }

    public List<Diagnosis> Diagnoses { get; set; } = new();
}
