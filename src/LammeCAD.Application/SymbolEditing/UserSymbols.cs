using System.Text;
using LammeCAD.Application.Commands;
using LammeCAD.Domain;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.SymbolEditing;

/// <summary>
/// Catalogue de l'application = catalogue livré + symboles utilisateur (spec 21 § 5). Les symboles utilisateur ont une clé <c>user.*</c> ;
/// une clé livrée l'emporte toujours (un symbole livré n'est jamais masqué).
/// </summary>
public sealed class LayeredSymbolCatalog : ISymbolCatalog
{
    private readonly Dictionary<string, SymbolDefinition> _user;

    public LayeredSymbolCatalog(ISymbolCatalog shipped, IEnumerable<SymbolDefinition> user)
    {
        Shipped = shipped ?? throw new ArgumentNullException(nameof(shipped));
        _user = new Dictionary<string, SymbolDefinition>(StringComparer.Ordinal);
        foreach (var s in user ?? Enumerable.Empty<SymbolDefinition>())
            if (s.Key.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) && shipped.Find(s.Key) == null) _user[s.Key] = s;
    }

    public ISymbolCatalog Shipped { get; }
    public IReadOnlyCollection<SymbolDefinition> User => _user.Values;
    public int Count => All.Count();

    public SymbolDefinition? Find(string key) => Shipped.Find(key) ?? (_user.TryGetValue(key, out var s) ? s : null);
    public IEnumerable<SymbolDefinition> All => Shipped.All.Concat(_user.Values);

    /// <summary>Catalogue livré sous-jacent d'un catalogue quelconque (lui-même s'il n'est pas composé).</summary>
    public static ISymbolCatalog ShippedOf(ISymbolCatalog c) => c is LayeredSymbolCatalog l ? l.Shipped : c;

    public bool IsUser(string key) => _user.ContainsKey(key);
}

/// <summary>Points de départ de l'éditeur : nouveau symbole, copie <c>user.*</c> d'un symbole existant (spec 21 § 4).</summary>
public static class UserSymbolFactory
{
    /// <summary>Nouveau symbole vide, clé <c>user.nouveau_symbole_N</c> libre.</summary>
    public static SymbolDefinition New(Func<string, bool> taken, string name) => new()
    {
        Key = FreeKey("user.nouveau_symbole", taken),
        Name = name,
        Category = "Symboles utilisateur",
        Role = SymbolRole.Generic,
    };

    /// <summary>Copie modifiable : clé <c>user.&lt;clé sans norme&gt;</c> libre, origine notée dans <c>source.key</c>.</summary>
    public static SymbolDefinition Copy(SymbolDefinition source, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var rest = source.Key.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) ? source.Key[SymbolEditorRules.UserPrefix.Length..]
            : source.Key.Contains('.') ? source.Key[(source.Key.IndexOf('.') + 1)..] : source.Key;
        var key = FreeKey(SymbolEditorRules.UserPrefix + Sanitize(rest), taken);
        var origin = source.Attributes.TryGetValue(SymbolEditorRules.SourceKeyAttribute, out var o) ? o : source.Key;
        return source with { Key = key, Attributes = source.Attributes.With(SymbolEditorRules.SourceKeyAttribute, origin) };
    }

    /// <summary>Partie après <c>user.</c> réduite aux caractères admis par <see cref="SymbolValidator"/> (minuscules, chiffres, <c>_</c>, points).</summary>
    public static string Sanitize(string rest)
    {
        var sb = new StringBuilder();
        foreach (var c in rest.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_') sb.Append(c);
            else if (c == '.') { if (sb.Length > 0 && sb[^1] != '.') { if (sb[^1] == '_') sb.Length--; sb.Append('.'); } }
            else if (char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        var s = sb.ToString().Trim('.', '_');
        if (s.Length > 60) s = s[..60].Trim('.', '_');
        return s.Length == 0 ? "symbole" : s;
    }

    private static string FreeKey(string stem, Func<string, bool> taken)
    {
        if (!taken(stem)) return stem;
        for (int i = 2; ; i++)
            if (!taken(stem + "_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture))) return stem + "_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Raccourcis propres à la fenêtre de l'éditeur de symboles (spec 21 § 6) : formes canoniques de <see cref="ShortcutRules"/>, mêmes sens que dans
/// le folio pour les raccourcis protégés et les touches d'outil (R rotation, M miroir) ; ils ne sont pas inscrits au registre de la fenêtre principale.
/// </summary>
public static class SymbolEditorShortcuts
{
    public static readonly IReadOnlyDictionary<string, string> Map = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Ctrl+Z"] = "edit.undo", ["Ctrl+Y"] = "edit.redo", ["Ctrl+C"] = "edit.copy", ["Ctrl+V"] = "edit.paste", ["Ctrl+X"] = "edit.cut",
        ["Ctrl+A"] = "edit.select.all", ["Ctrl+S"] = "file.save", ["Delete"] = "edit.delete", ["Escape"] = "draw.select",
        ["R"] = "edit.rotate", ["M"] = "edit.mirror", ["Ctrl+0"] = "view.zoom.fit",
    };

    /// <summary>Action de l'éditeur pour un raccourci (forme quelconque), ou nul.</summary>
    public static string? Find(string? gesture) => ShortcutRules.TryParse(gesture, out var c) && Map.TryGetValue(c, out var a) ? a : null;
}
