using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Entities;

/// <summary>
/// Définition d'un symbole utilisateur (<c>user.*</c>) utilisé par le projet, embarquée dans le fichier (revue P20 symed I3) : le projet s'ouvre
/// à l'identique sur un autre poste, et la définition du projet fait foi pour ce projet même si la bibliothèque locale en a une autre.
/// </summary>
public sealed record EmbeddedSymbol : Entity
{
    public required SymbolDefinition Definition { get; init; }
}
