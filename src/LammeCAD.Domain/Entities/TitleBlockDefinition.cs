using LammeCAD.Domain.Drawing;

namespace LammeCAD.Domain.Entities;

/// <summary>Cartouche personnalisé embarqué dans le projet (fichier autonome). <see cref="TitleBlockTemplate.Id"/> est l'identifiant de résolution.</summary>
public sealed record TitleBlockDefinition : Entity
{
    public string Name { get; init; } = "";
    public required TitleBlockTemplate Template { get; init; }
}
