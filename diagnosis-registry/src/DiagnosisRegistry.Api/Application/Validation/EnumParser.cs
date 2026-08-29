namespace DiagnosisRegistry.Api.Application.Validation;

public static class EnumParser
{
    /// <summary>Parsuje wartość enum bez rozróżniania wielkości liter ("active", "Active", "ACTIVE").</summary>
    public static bool TryParse<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        return !string.IsNullOrWhiteSpace(value)
            && Enum.TryParse(value, ignoreCase: true, out parsed)
            // Enum.TryParse przyjmuje też surowe liczby ("7") — odrzucamy je.
            && !int.TryParse(value, out _);
    }

    public static string AllowedValues<TEnum>()
        where TEnum : struct, Enum =>
        string.Join(", ", Enum.GetNames<TEnum>().Select(n => char.ToLowerInvariant(n[0]) + n[1..]));
}
