namespace DiagnosisRegistry.Api.Domain;

/// <summary>Pojedyncze naruszenie reguły. Odmowa wypisuje wszystkie naruszenia naraz.</summary>
public sealed record Violation(string Code, string Message, string? Field = null);

/// <summary>Rodzaj odmowy — warstwa HTTP tłumaczy go na kod odpowiedzi.</summary>
public enum RefusalKind
{
    /// <summary>Żądanie narusza reguły rejestru → 400.</summary>
    Validation,

    /// <summary>Wskazany zasób nie istnieje → 404.</summary>
    NotFound,

    /// <summary>Operacja koliduje ze stanem zasobu (np. zabronione przejście statusu) → 409.</summary>
    Conflict,
}

/// <summary>
/// Wynik operacji domenowej. Odmowa jest zwykłym wynikiem, nie wyjątkiem —
/// wyjątki zostają dla awarii, a nie dla naruszeń reguł.
/// </summary>
public sealed class OperationResult<T>
{
    private readonly T? _value;

    public bool IsSuccess { get; }
    public RefusalKind Kind { get; }
    public IReadOnlyList<Violation> Violations { get; }

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Result is a refusal; it has no value.");

    private OperationResult(T value)
    {
        IsSuccess = true;
        _value = value;
        Violations = Array.Empty<Violation>();
    }

    private OperationResult(RefusalKind kind, IReadOnlyList<Violation> violations)
    {
        IsSuccess = false;
        Kind = kind;
        Violations = violations;
    }

    public static OperationResult<T> Success(T value) => new(value);

    public static OperationResult<T> Refusal(RefusalKind kind, IReadOnlyList<Violation> violations) =>
        new(kind, violations);

    public static OperationResult<T> Refusal(RefusalKind kind, Violation violation) =>
        new(kind, new[] { violation });
}
