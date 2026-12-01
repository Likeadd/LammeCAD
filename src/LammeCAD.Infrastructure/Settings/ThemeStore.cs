using System.Globalization;
using System.Text;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Exchange;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.Infrastructure.Settings;

/// <summary>
/// Refus du magasin de thèmes. <see cref="Rule"/> : règle du codec (<c>size</c>, <c>syntax</c>, <c>name</c>, <c>contrast</c>…) ou du magasin
/// (<c>limit</c>, <c>builtin</c>, <c>io</c>) ; <see cref="Detail"/> : propriété ou message système.
/// </summary>
public sealed class ThemeStoreException : Exception
{
    public ThemeStoreException(string rule, string detail = "") : base(detail.Length == 0 ? rule : rule + " : " + detail) { Rule = rule; Detail = detail; }
    public string Rule { get; }
    public string Detail { get; }
}

/// <summary>
/// Magasin des thèmes enregistrés (<c>%APPDATA%\LammeCAD\themes\*.vctheme</c>, spec 17 § 5, A8) [CRITIQUE]. Le nom de fichier est <b>dérivé</b> du nom du
/// thème (slug ASCII), jamais pris tel quel ; toute écriture est atomique (temporaire unique puis remplacement) ; un thème importé est relu par le codec
/// puis réécrit sous sa forme canonique (jamais copié tel quel) ; 200 thèmes au plus ; les cinq thèmes intégrés sont en lecture seule.
/// </summary>
public sealed class ThemeStore
{
    public const string Extension = ".vctheme";
    public const int MaxThemes = 200;
    private const int MaxSlug = 48;

    private static readonly string[] BuiltInNames = { "Clair", "Sombre", "Noir et blanc", "Contraste élevé", "Système" };
    private static readonly string[] BuiltInEnglish = { "Light", "Dark", "Black and white", "High contrast", "System" };
    private static readonly ThemeMode[] BuiltInModes = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast, ThemeMode.System };

    private static readonly string[] ReservedStems =
        new[] { "con", "prn", "aux", "nul" }.Concat(Enumerable.Range(0, 10).SelectMany(i => new[] { "com" + i, "lpt" + i })).ToArray();

    private readonly IAtomicFileWriter _writer;

    public ThemeStore(string? directory = null, IAtomicFileWriter? writer = null)
    {
        Directory = directory ?? Path.Combine(AppSettings.DefaultDirectory, "themes");
        _writer = writer ?? new AtomicFileWriter();
    }

    public string Directory { get; }

    /// <summary>Clair, Sombre, Noir et blanc, Contraste élevé, Système : lecture seule, non supprimables.</summary>
    public IReadOnlyList<ThemeFile> BuiltIn { get; } =
        BuiltInNames.Select((n, i) => new ThemeFile(n, new InterfaceAppearance(BuiltInModes[i]), new FolioAppearance())).ToArray();

    // ---------- lecture ----------

    private IEnumerable<string> ThemeFiles()
    {
        if (!System.IO.Directory.Exists(Directory)) return Array.Empty<string>();
        try
        {
            return System.IO.Directory.EnumerateFiles(Directory)
                .Where(p => p.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static ThemeFile? ReadStored(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > ThemeFileCodec.MaxBytes) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return ThemeFileCodec.TryParse(ReadBounded(fs, out var tooBig)).Theme is { } t && !tooBig ? t : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Lit au plus <see cref="ThemeFileCodec.MaxBytes"/> + 1 octets (jamais davantage, même si le fichier grandit pendant la lecture).</summary>
    private static byte[] ReadBounded(Stream s, out bool tooBig)
    {
        var buf = new byte[ThemeFileCodec.MaxBytes + 1];
        int total = 0, n;
        while (total < buf.Length && (n = s.Read(buf, total, buf.Length - total)) > 0) total += n;
        tooBig = total > ThemeFileCodec.MaxBytes;
        return tooBig ? new byte[ThemeFileCodec.MaxBytes + 1] : buf[..total];
    }

    private List<(ThemeFile Theme, string Path)> Stored() =>
        ThemeFiles().Select(p => (Theme: ReadStored(p), Path: p)).Where(x => x.Theme != null && BuiltInIndex(x.Theme.Name) < 0).Select(x => (x.Theme!, x.Path)).ToList();   // un fichier ne masque jamais un thème intégré

    /// <summary>Thèmes enregistrés valides, triés par nom ; les fichiers étrangers, corrompus ou trop gros sont ignorés.</summary>
    public IReadOnlyList<ThemeFile> List() => Stored().Select(x => x.Theme).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();

    /// <summary>Thème intégré ou enregistré de ce nom (casse ignorée), ou nul.</summary>
    public ThemeFile? Find(string name)
    {
        var b = BuiltInIndex(name);
        if (b >= 0) return BuiltIn[b];
        return Stored().Select(x => x.Theme).FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private static int BuiltInIndex(string? name)
    {
        for (int i = 0; i < BuiltInNames.Length; i++)
            if (string.Equals(name, BuiltInNames[i], StringComparison.OrdinalIgnoreCase) || string.Equals(name, BuiltInEnglish[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // ---------- nom de fichier dérivé ----------

    /// <summary>Slug ASCII minuscule (lettres et chiffres, tirets uniques), 48 caractères au plus ; vide si le nom n'a aucun caractère ASCII exploitable.</summary>
    public static string Slug(string name)
    {
        var sb = new StringBuilder();
        bool dash = false;
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or (>= 'A' and <= 'Z'))
            {
                if (dash && sb.Length > 0) sb.Append('-');
                dash = false;
                sb.Append(char.ToLowerInvariant(c));
            }
            else dash = true;
        }
        var slug = sb.ToString();
        return slug.Length <= MaxSlug ? slug : slug[..MaxSlug].TrimEnd('-');
    }

    private string FreeFilePath(string name)
    {
        var stem = Slug(name);
        if (stem.Length == 0) stem = "theme";
        else if (ReservedStems.Contains(stem)) stem = "theme-" + stem;
        for (int n = 1; n < 100_000; n++)
        {
            var path = Path.Combine(Directory, (n == 1 ? stem : stem + "-" + n.ToString(CultureInfo.InvariantCulture)) + Extension);
            if (!File.Exists(path)) return path;
        }
        throw new ThemeStoreException("io", "aucun nom de fichier libre");
    }

    private string UniqueName(string name)
    {
        var taken = new HashSet<string>(Stored().Select(x => x.Theme.Name).Concat(BuiltInNames).Concat(BuiltInEnglish), StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(name)) return name;
        for (int n = 2; n < 100_000; n++)
        {
            var suffix = $" ({n.ToString(CultureInfo.InvariantCulture)})";
            var candidate = name[..Math.Min(name.Length, ThemeFileCodec.MaxNameLength - suffix.Length)].TrimEnd(' ', '.') + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
        throw new ThemeStoreException("limit");
    }

    // ---------- écriture ----------

    /// <summary>Le thème tel qu'il sera relu : refusé (règle du codec) s'il ne se relit pas, par exemple contraste A5 ou nom invalide.</summary>
    private static ThemeFile Checked(ThemeFile theme)
    {
        if (ThemeFileCodec.ValidateName(theme.Name) != null) throw new ThemeStoreException("name", "name");
        var r = ThemeFileCodec.TryParse(ThemeFileCodec.Serialize(theme));
        return r.Theme ?? throw new ThemeStoreException(r.Refusal!.Rule, r.Refusal.Detail);
    }

    private void WriteAtomic(string path, byte[] bytes, bool overwrite)
    {
        try { _writer.Write(path, s => s.Write(bytes, 0, bytes.Length), overwrite); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { throw new ThemeStoreException("io", ex.Message); }
    }

    /// <summary>
    /// Enregistre sous le nom du thème (suffixe « (2) » s'il existe déjà ou s'il porte le nom d'un thème intégré) ; rend le thème stocké.
    /// Refus : nom invalide, thème illisible (A5), 200 thèmes atteints, erreur d'écriture ; dans tous les cas le dossier est inchangé.
    /// </summary>
    public ThemeFile Save(ThemeFile theme)
    {
        var valid = Checked(theme);
        if (ThemeFiles().Count() >= MaxThemes) throw new ThemeStoreException("limit");
        var stored = valid with { Name = UniqueName(valid.Name) };
        try { System.IO.Directory.CreateDirectory(Directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ThemeStoreException("io", ex.Message); }
        WriteAtomic(FreeFilePath(stored.Name), ThemeFileCodec.Serialize(stored), overwrite: false);
        return stored;
    }

    /// <summary>
    /// Importe un fichier <c>.vctheme</c> non fiable : taille vérifiée avant lecture, lecture bornée, codec (refus intégral), puis copie canonique
    /// dans le dossier des thèmes sous un nom de fichier dérivé.
    /// </summary>
    public ThemeFile Import(string path)
    {
        byte[] bytes;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new ThemeStoreException("io", Path.GetFileName(path));
            if (info.Length > ThemeFileCodec.MaxBytes) throw new ThemeStoreException("size");
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            bytes = ReadBounded(fs, out var tooBig);
            if (tooBig) throw new ThemeStoreException("size");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        { throw new ThemeStoreException("io", ex.Message); }
        var r = ThemeFileCodec.TryParse(bytes);
        if (r.Theme == null) throw new ThemeStoreException(r.Refusal!.Rule, r.Refusal.Detail);
        return Save(r.Theme);
    }

    /// <summary>Exporte la réécriture canonique du thème vers <paramref name="path"/> (écriture atomique ; un fichier existant est remplacé).</summary>
    public void Export(ThemeFile theme, string path)
    {
        var valid = Checked(theme);
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { throw new ThemeStoreException("io", ex.Message); }
        WriteAtomic(full, ThemeFileCodec.Serialize(valid), overwrite: true);
    }

    /// <summary>Supprime le thème enregistré de ce nom ; faux s'il n'existe pas ; refus pour un thème intégré. Le fichier est trouvé par énumération du dossier, jamais par un chemin construit.</summary>
    public bool Delete(string name)
    {
        if (BuiltInIndex(name) >= 0) throw new ThemeStoreException("builtin");
        var hit = Stored().FirstOrDefault(x => string.Equals(x.Theme.Name, name, StringComparison.OrdinalIgnoreCase));
        if (hit.Theme == null) return false;
        try { File.Delete(hit.Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ThemeStoreException("io", ex.Message); }
        return true;
    }
}
