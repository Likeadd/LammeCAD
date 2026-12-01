namespace LammeCAD.Domain.Entities;

/// <summary>
/// Macro embarquée dans le projet (P23) : octets de l'enveloppe <c>lammecad.macro</c> (<c>MacroCodec</c>), jamais un chemin, pour que le projet
/// s'ouvre à l'identique sur un autre poste. <see cref="Name"/> reprend le nom de l'en-tête (relu au chargement). Égalité structurelle.
/// </summary>
public sealed record ProjectMacro : Entity
{
    public string Name { get; init; } = "";
    public byte[] Data { get; init; } = Array.Empty<byte>();

    public bool Equals(ProjectMacro? o) => o != null && Id == o.Id && Name == o.Name && Data.AsSpan().SequenceEqual(o.Data);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Data.Length);
}
