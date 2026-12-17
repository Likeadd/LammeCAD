using System.Globalization;

namespace LammeCAD.Domain.Terminals;

/// <summary>Configuration nommée de génération du folio de bornier (ADR-0023 § 7).</summary>
public sealed record StripFolioConfig(string Name, string Description, GeneratedFolioOptions Options);

/// <summary>
/// Configurations nommées rangées dans les réglages du projet : <c>strip.gen.&lt;nom&gt;</c> = <c>w=…;h=…;row=…;desc=…</c>,
/// configuration par défaut : <c>strip.gen-default</c> = nom.
/// </summary>
public static class StripFolioConfigs
{
    public const string Prefix = "strip.gen.", DefaultKey = "strip.gen-default";
    public const int MaxName = 40;
    public const double MaxSize = 2000;

    public static string? NameError(string? name) =>
        name is null || name != name.Trim() || name.Length is 0 or > MaxName || name.Any(c => char.IsControl(c) || c is ';' or '=') ? $"nom invalide : 1 à {MaxName} caractères, sans « ; » ni « = »" : null;

    public static string Format(StripFolioConfig c) => string.Join(";",
        "w=" + c.Options.Width.ToString(CultureInfo.InvariantCulture), "h=" + c.Options.Height.ToString(CultureInfo.InvariantCulture),
        "row=" + c.Options.RowHeight.ToString(CultureInfo.InvariantCulture), "desc=" + c.Description.Trim());

    /// <summary>Lit une configuration ; texte invalide : <see cref="FormatException"/> ou <see cref="ArgumentException"/> (format hors bornes).</summary>
    public static StripFolioConfig Parse(string name, string text)
    {
        double w = 420, h = 297, row = 6;
        string desc = "";
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0) throw new FormatException($"configuration illisible : « {part} »");
            var (k, v) = (part[..eq].Trim(), part[(eq + 1)..].Trim());
            double D() => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw new FormatException($"{k} : nombre attendu");
            switch (k)
            {
                case "w": w = D(); break;
                case "h": h = D(); break;
                case "row": row = D(); break;
                case "desc": desc = v; break;
                default: throw new FormatException($"réglage inconnu : {k}");
            }
        }
        var options = new GeneratedFolioOptions(w, h, row);
        options.Validate();
        if (w > MaxSize || h > MaxSize || row > 50) throw new ArgumentException($"format de folio hors bornes : {MaxSize} mm au plus, ligne de 50 mm au plus");
        if (desc.Length > 200) throw new FormatException("description : 200 caractères au plus");
        return new StripFolioConfig(name, desc, options);
    }

    public static IReadOnlyList<StripFolioConfig> All(ValueMap settings)
    {
        var res = new List<StripFolioConfig>();
        foreach (var (k, v) in settings.Where(kv => kv.Key.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var name = k[Prefix.Length..];
            if (NameError(name) != null) continue;
            try { res.Add(Parse(name, v)); }
            catch (Exception e) when (e is FormatException or ArgumentException) { }
        }
        return res;
    }

    /// <summary>Configuration par défaut du projet, nulle si aucune ou illisible.</summary>
    public static StripFolioConfig? Default(ValueMap settings) =>
        settings.TryGetValue(DefaultKey, out var name) ? All(settings).FirstOrDefault(c => c.Name == name) : null;
}
