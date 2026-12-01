namespace LammeCAD.Domain;

/// <summary>Résultat d'une opération qui peut être refusée sans exception (entrée non fiable) : valeur, ou motif du refus.</summary>
public readonly record struct Result<T, TError>
{
    private Result(T? value, TError? error, bool ok) { Value = value; Error = error; IsOk = ok; }

    public T? Value { get; }
    public TError? Error { get; }
    public bool IsOk { get; }

    public static Result<T, TError> Ok(T value) => new(value, default, true);
    public static Result<T, TError> Fail(TError error) => new(default, error, false);
}
