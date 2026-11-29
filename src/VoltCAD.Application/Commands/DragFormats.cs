namespace VoltCAD.Application.Commands;

/// <summary>Formats de glisser-déposer internes à l'application (clés de <c>DataObject</c>).</summary>
public static class DragFormats
{
    /// <summary>Clé d'un symbole de la bibliothèque.</summary>
    public const string SymbolKey = "VoltCAD.SymbolKey";

    /// <summary>Identifiant d'un folio de l'explorateur.</summary>
    public const string FolioId = "VoltCAD.FolioId";

    /// <summary>Nom d'une macro (bibliothèque utilisateur ou macro de départ, spec 20 § 6).</summary>
    public const string MacroName = "VoltCAD.MacroName";
}
