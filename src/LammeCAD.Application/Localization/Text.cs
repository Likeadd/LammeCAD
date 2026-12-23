using System.Globalization;
using System.Resources;
using System.Text;

[assembly: NeutralResourcesLanguage("fr")]

namespace LammeCAD.Application.Localization;

/// <summary>
/// Accès aux chaînes d'interface (Strings*.resx = français neutre, Strings*.en.resx = anglais ; Strings puis un dictionnaire par domaine).
/// La culture est toujours explicite : celle de <see cref="Current"/> (réglée au démarrage, jamais <c>CurrentUICulture</c>) ou celle passée en argument.
/// </summary>
public static class Text
{
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr");
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    /// <summary>Dictionnaires de domaine (spec 18 § 2) : un par lot de la refonte UI, en plus de <c>Strings</c> ; le souligné évite toute lecture comme une culture.</summary>
    public static readonly IReadOnlyList<string> Dictionaries = new[]
    {
        "Strings", "Strings_Theme", "Strings_Shell", "Strings_Explorer", "Strings_Inspector", "Strings_Canvas", "Strings_Exchange", "Strings_Layouts", "Strings_Chrome", "Strings_Settings", "Strings_Macros", "Strings_SymbolEditor", "Strings_Pdf", "Strings_TitleBlock", "Strings_Generation", "Strings_CatalogImport", "Strings_LayoutPro", "Strings_Dossier", "Strings_Drafting", "Strings_Etim", "Strings_Cabinet", "Strings_Equipment", "Strings_Bases", "Strings_Variants", "Strings_GettingStarted", "Strings_Automation",
    };

    private static readonly ResourceManager[] Managers = Dictionaries.Select(n => new ResourceManager("LammeCAD.Application.Localization." + n, typeof(Text).Assembly)).ToArray();

    /// <summary>Gestionnaire d'un dictionnaire par son nom (tests de parité et de doublons).</summary>
    public static ResourceManager Manager(string dictionary) => Managers[Dictionaries.ToList().IndexOf(dictionary)];

    private static string? Lookup(string key, CultureInfo culture)
    {
        foreach (var rm in Managers)
            if (rm.GetString(key, culture) is { } value) return value;
        return null;
    }
    private static readonly AsyncLocal<CultureInfo?> Scoped = new();
    private static volatile CultureInfo _default = French;

    /// <summary>Langues d'interface proposées.</summary>
    public static IReadOnlyList<string> Languages { get; } = new[] { "fr", "en" };

    /// <summary>Culture de l'interface : portée locale (<see cref="Use"/>) sinon culture du processus.</summary>
    public static CultureInfo Current
    {
        get => Scoped.Value ?? _default;
        set => _default = value;
    }

    /// <summary>Culture d'interface pour un code de langue (fr|en) ; toute autre valeur donne le français.</summary>
    public static CultureInfo ForLanguage(string? language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? English : French;

    /// <summary>Langue par défaut selon la culture système : en si anglaise, sinon fr.</summary>
    public static string DefaultLanguage(CultureInfo system) => system.TwoLetterISOLanguageName == "en" ? "en" : "fr";

    /// <summary>Fixe la culture pour le flux d'exécution courant jusqu'à la libération (tests, rendus ponctuels).</summary>
    public static IDisposable Use(CultureInfo culture)
    {
        var previous = Scoped.Value;
        Scoped.Value = culture;
        return new Restore(previous);
    }

    private sealed class Restore(CultureInfo? previous) : IDisposable
    {
        public void Dispose() => Scoped.Value = previous;
    }

    public static bool Has(string key, CultureInfo culture) => Lookup(key, culture) != null;

    public static string Get(string key) => Get(key, Current);

    /// <summary>Chaîne de la culture demandée, repli sur le français neutre, puis sur la clé elle-même.</summary>
    public static string Get(string key, CultureInfo culture) => Lookup(key, culture) ?? key;

    public static string Format(string key, params object?[] args) => Format(key, Current, args);

    public static string Format(string key, CultureInfo culture, params object?[] args) =>
        string.Format(culture, Get(key, culture), args);

    /// <summary>Clé de ressource d'un nom de menu (valeur française de <c>CommandDef.Menu</c>) : <c>menu.fils-cables</c>.</summary>
    public static string MenuKey(string frenchName)
    {
        var sb = new StringBuilder("menu.");
        bool dash = false;
        foreach (var c in frenchName.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(c)) { if (dash) sb.Append('-'); sb.Append(char.ToLowerInvariant(c)); dash = false; }
            else dash = sb.Length > 5;
        }
        return sb.ToString();
    }

    public static string Menu(string frenchName, CultureInfo? culture = null)
    {
        var c = culture ?? Current;
        return Lookup(MenuKey(frenchName), c) ?? frenchName;
    }

    /// <summary>Titre localisé d'une commande : clé <c>cmd.&lt;id&gt;</c>, repli sur le titre français du registre.</summary>
    public static string CommandTitle(string id, string fallback, CultureInfo? culture = null) =>
        Lookup("cmd." + id, culture ?? Current) ?? fallback;
}
