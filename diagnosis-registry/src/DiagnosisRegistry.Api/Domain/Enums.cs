namespace DiagnosisRegistry.Api.Domain;

/// <summary>Status kliniczny rozpoznania.</summary>
public enum ClinicalStatus
{
    /// <summary>aktywne</summary>
    Active,

    /// <summary>wyleczone</summary>
    Resolved,

    /// <summary>nawrót</summary>
    Recurrence,
}

/// <summary>Stopień potwierdzenia rozpoznania.</summary>
public enum VerificationStatus
{
    /// <summary>podejrzenie</summary>
    Suspected,

    /// <summary>potwierdzone</summary>
    Confirmed,
}

/// <summary>Stan zgłoszenia rozpoznania do zewnętrznego rejestru sprawozdawczego.</summary>
public enum ReportingStatus
{
    /// <summary>Jeszcze nie zgłoszone albo zgłaszanie w toku.</summary>
    Pending,

    /// <summary>Rejestr przyjął zgłoszenie (202).</summary>
    Accepted,

    /// <summary>Rejestr odrzucił zgłoszenie z powodu treści (błąd trwały — nie ponawiamy).</summary>
    Rejected,

    /// <summary>Wyczerpano próby na błędach przejściowych; rozpoznanie pozostaje zapisane.</summary>
    Failed,
}
