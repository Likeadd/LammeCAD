using System.Globalization;
using System.Resources;
using System.Text;

[assembly: NeutralResourcesLanguage("fr")]

namespace VoltCAD.Application.Localization;

/// <summary>
/// Accès aux chaînes d'interface (Strings.resx = français neutre, Strings.en.resx = anglais).
/// La culture est toujours explicite : celle de <see cref="Current"/> (réglée au démarrage, jamais <c>CurrentUICulture</c>) ou celle passée en argument.
/// </summary>
public static class Text
{
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr");
    public static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    private static readonly ResourceManager Rm = new("VoltCAD.Application.Localization.Strings", typeof(Text).Assembly);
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

    public static bool Has(string key, CultureInfo culture) => Rm.GetString(key, culture) != null;

    public static string Get(string key) => Get(key, Current);

    /// <summary>Chaîne de la culture demandée, repli sur le français neutre, puis sur la clé elle-même.</summary>
    public static string Get(string key, CultureInfo culture) => Rm.GetString(key, culture) ?? key;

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
        return Rm.GetString(MenuKey(frenchName), c) ?? frenchName;
    }

    /// <summary>Titre localisé d'une commande : clé <c>cmd.&lt;id&gt;</c>, repli sur le titre français du registre.</summary>
    public static string CommandTitle(string id, string fallback, CultureInfo? culture = null) =>
        Rm.GetString("cmd." + id, culture ?? Current) ?? fallback;
}
