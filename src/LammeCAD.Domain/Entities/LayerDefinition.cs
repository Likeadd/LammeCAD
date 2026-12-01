namespace LammeCAD.Domain.Entities;

/// <summary>
/// Calque défini du projet (spec P14 L4-e, ADR-0018 § 7). Correspondance avec <see cref="FolioEntity.Layer"/> ordinale insensible à la casse ;
/// un nom utilisé sans définition est un calque implicite (visible, déverrouillé, sans couleur). Aucun effet électrique.
/// </summary>
public sealed record LayerDefinition : Entity
{
    public string Name { get; init; } = "";
    public bool Visible { get; init; } = true;
    public bool Locked { get; init; }
    /// <summary>ARGB ; remplace la couleur noire par défaut des formes et textes du calque. Nul = aucune.</summary>
    public uint? Color { get; init; }
    public string Description { get; init; } = "";
}
