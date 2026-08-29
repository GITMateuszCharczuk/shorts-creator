namespace DiagnosisRegistry.Api.Domain;

public static class DiagnosisRules
{
    /// <summary>
    /// Przejście z wyleczonego na aktywne jest zabronione — powrót choroby
    /// rejestruje się jako nawrót, nie jako ponowną aktywację.
    /// </summary>
    public static bool IsTransitionAllowed(ClinicalStatus from, ClinicalStatus to) =>
        !(from == ClinicalStatus.Resolved && to == ClinicalStatus.Active);
}
