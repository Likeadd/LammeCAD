using System.Globalization;
using System.Text;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;

namespace LammeCAD.Infrastructure.Blocks;

/// <summary>Élément d'une bibliothèque de fichiers : en-tête (faisant foi pour le nom) et nom du fichier dans le dossier de la bibliothèque.</summary>
public sealed record LibraryEntry<THeader>(THeader Header, string FileName)
{
    /// <summary>Taille et date d'écriture (UTC, ticks) du fichier au moment du balayage : clé de cache des contenus décodés (vignettes, macros).</summary>
    public long Length { get; init; }
    public long Ticks { get; init; }
}

/// <summary>
/// Format d'une bibliothèque de fichiers (blocs <c>.vblock</c>, macros <c>.vmacro</c>) : extension, taille maximale, codec (entrée non fiable),
/// accès à l'en-tête et préfixe des messages (<c>{TextPrefix}.store.*</c>, <c>{TextPrefix}.header.invalid</c>, <c>{TextPrefix}.toolarge</c>).
/// </summary>
public sealed record LibraryFileFormat<T, THeader>(
    string Extension, int MaxBytes, string DefaultStem, string TextPrefix,
    Func<T, byte[]> Encode, Func<byte[], Result<T, string>> Decode,
    Func<T, THeader> HeaderOf, Func<THeader, string> NameOf, Func<THeader?, string?> ValidateHeader,
    Func<T, THeader, T> WithHeader, Func<THeader, string, THeader> Renamed)
    where T : class where THeader : class;

/// <summary>
/// Bibliothèque <b>utilisateur</b> de fichiers (spec P14 § 5, spec 20 § 3) : un fichier par élément dans un dossier. Les fichiers sont non fiables :
/// taille bornée avant lecture, décodage complet, refus intégral. Toute écriture = temporaire dans le même dossier puis remplacement ;
/// échec = destination inchangée, temporaire supprimé, message (jamais d'exception vers l'appelant pour une erreur de fichier).
/// Nom unique (ordinal, insensible à la casse) ; fichier illisible ou en double : omis de <see cref="List"/> et journalisé.
/// </summary>
public sealed class LibraryFileStore<T, THeader> where T : class where THeader : class
{
    public const int MaxListed = 1000, MaxScanned = 10_000;
    /// <summary>Octets lus (hors index) par balayage de la bibliothèque.</summary>
    public const long MaxScanBytes = 256L * 1024 * 1024;

    private readonly LibraryFileFormat<T, THeader> _f;
    private readonly Action<string> _log;
    private readonly Action<string>? _beforeReplace;
    private readonly object _gate = new();
    private readonly Dictionary<string, Indexed> _index = new(StringComparer.OrdinalIgnoreCase);
    private int _decoded;

    /// <summary>Diagnostic/tests : nombre de fichiers lus et décodés depuis la création du magasin.</summary>
    internal int FilesDecoded => Volatile.Read(ref _decoded);

    /// <param name="directory">Dossier de la bibliothèque.</param>
    /// <param name="format">Format des fichiers.</param>
    /// <param name="log">Journal des fichiers omis (nul : ignoré).</param>
    /// <param name="beforeReplace">Point d'observation (tests) appelé avec le temporaire complet juste avant le remplacement ; peut lever une exception d'E/S.</param>
    public LibraryFileStore(string directory, LibraryFileFormat<T, THeader> format, Action<string>? log = null, Action<string>? beforeReplace = null)
    {
        Directory = directory;
        _f = format;
        _log = log ?? (_ => { });
        _beforeReplace = beforeReplace;
    }

    public string Directory { get; }

    private string Key(string suffix) => _f.TextPrefix + "." + suffix;

    private bool SameName(THeader h, string name) => string.Equals(_f.NameOf(h), name, StringComparison.OrdinalIgnoreCase);

    // ---------- lecture ----------

    /// <summary>Éléments valides, triés par nom ; au plus <see cref="MaxListed"/>. Illisible ou en double : omis et journalisé.</summary>
    /// <remarks>
    /// Index en mémoire par fichier (taille + date d'écriture) : seul un fichier nouveau ou modifié est relu et décodé. Les octets lus par
    /// balayage sont bornés (<see cref="MaxScanBytes"/>) ; les fichiers non traités le sont au balayage suivant.
    /// </remarks>
    public IReadOnlyList<LibraryEntry<THeader>> List()
    {
        lock (_gate)
        {
            var entries = new List<LibraryEntry<THeader>>();
            var files = Candidates();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long budget = MaxScanBytes;
            foreach (var path in files)
            {
                var file = Path.GetFileName(path);
                seen.Add(path);
                var (hit, error) = Index(path, ref budget);
                if (error != null) { _log(Text.Format(Key("store.log.unreadable"), file, error)); continue; }
                if (hit == null) continue;
                var h = hit;
                if (entries.FirstOrDefault(e => SameName(e.Header, _f.NameOf(h))) is { } first)
                {
                    _log(Text.Format(Key("store.log.duplicate"), file, first.FileName));
                    continue;
                }
                if (entries.Count >= MaxListed)
                {
                    _log(Text.Format(Key("store.log.capped"), MaxListed));
                    break;
                }
                var stamp = _index.GetValueOrDefault(path);
                entries.Add(new LibraryEntry<THeader>(h, file) { Length = stamp?.Length ?? 0, Ticks = stamp?.Ticks ?? 0 });
            }
            foreach (var k in _index.Keys.Where(k => !seen.Contains(k)).ToList()) _index.Remove(k);
            return entries.OrderBy(e => _f.NameOf(e.Header), StringComparer.OrdinalIgnoreCase).ThenBy(e => _f.NameOf(e.Header), StringComparer.Ordinal).ToList();
        }
    }

    private sealed record Indexed(long Length, long Ticks, THeader? Header, string? Error);

    /// <summary>En-tête (ou motif d'illisibilité) d'un fichier, depuis l'index s'il est à jour. En-tête nul sans erreur : budget d'octets épuisé.</summary>
    private (THeader? Header, string? Error) Index(string path, ref long budget)
    {
        long length, ticks;
        try { var fi = new FileInfo(path); length = fi.Length; ticks = fi.LastWriteTimeUtc.Ticks; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, Text.Format(Key("store.io"), ex.Message)); }
        if (_index.TryGetValue(path, out var c) && c.Length == length && c.Ticks == ticks) return (c.Header, c.Error);
        if (length > _f.MaxBytes) { var big = Text.Format(Key("store.toobig"), length, _f.MaxBytes); _index[path] = new Indexed(length, ticks, null, big); return (null, big); }
        if (budget < length) { _log(Text.Format(Key("store.log.capped"), MaxScanBytes / (1024 * 1024) + " Mio")); budget = 0; return (null, null); }
        budget -= length;
        var r = ReadFile(path);
        var e = new Indexed(length, ticks, r.IsOk ? _f.HeaderOf(r.Value!) : null, r.IsOk ? null : r.Error);
        _index[path] = e;
        return (e.Header, e.Error);
    }

    /// <summary>Fichiers de l'extension du format, triés (ordinal) pour un résultat déterministe, au plus <see cref="MaxScanned"/>.</summary>
    private List<string> Candidates()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return new List<string>();
            var all = System.IO.Directory.EnumerateFiles(Directory)
                .Where(p => string.Equals(Path.GetExtension(p), _f.Extension, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal).ToList();
            if (all.Count > MaxScanned)
            {
                _log(Text.Format(Key("store.log.capped"), MaxScanned));
                all.RemoveRange(MaxScanned, all.Count - MaxScanned);
            }
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log(Text.Format(Key("store.io"), ex.Message));
            return new List<string>();
        }
    }

    /// <summary>Taille bornée <b>avant</b> lecture, puis décodage complet ; toute erreur est un message.</summary>
    private Result<T, string> ReadFile(string path)
    {
        try
        {
            long length = new FileInfo(path).Length;
            if (length > _f.MaxBytes) return Result<T, string>.Fail(Text.Format(Key("store.toobig"), length, _f.MaxBytes));
            var bytes = File.ReadAllBytes(path);
            Interlocked.Increment(ref _decoded);
            return _f.Decode(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Result<T, string>.Fail(Text.Format(Key("store.io"), ex.Message));
        }
    }

    /// <summary>Élément de ce nom (insensible à la casse) ou motif du refus.</summary>
    public Result<T, string> Load(string name)
    {
        var e = Find(name);
        return e == null ? Result<T, string>.Fail(Text.Format(Key("store.unknown"), name)) : ReadFile(Path.Combine(Directory, e.FileName));
    }

    /// <summary>Élément d'une entrée de <see cref="List"/> (lecture de ce seul fichier, sans nouveau balayage).</summary>
    public Result<T, string> Load(LibraryEntry<THeader> entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return ReadFile(Path.Combine(Directory, entry.FileName));
    }

    private LibraryEntry<THeader>? Find(string name) => name == null ? null : List().FirstOrDefault(e => SameName(e.Header, name));

    // ---------- écriture ----------

    /// <summary>Enregistre l'élément ; nom déjà pris sans <paramref name="overwrite"/> = refus. Retourne le motif du refus, nul si écrit.</summary>
    public string? Save(T item, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(item);
        var header = _f.HeaderOf(item);
        if (_f.ValidateHeader(header) is { } bad) return Text.Format(Key("header.invalid"), bad);
        var entries = List();
        var name = _f.NameOf(header);
        var existing = entries.FirstOrDefault(e => SameName(e.Header, name));
        if (existing != null && !overwrite) return Text.Format(Key("store.exists"), name);
        return Write(item, existing?.FileName ?? NewFileName(name, entries));
    }

    /// <summary>Renomme (réécrit l'en-tête du même fichier, atomiquement). Nouveau nom invalide ou déjà pris par un autre élément = refus.</summary>
    public string? Rename(string oldName, string newName)
    {
        var entries = List();
        var old = entries.FirstOrDefault(e => SameName(e.Header, oldName ?? ""));
        if (old == null) return Text.Format(Key("store.unknown"), oldName);
        var header = _f.Renamed(old.Header, newName ?? "");
        if (_f.ValidateHeader(header) is { } bad) return Text.Format(Key("header.invalid"), bad);
        if (entries.Any(e => e.FileName != old.FileName && SameName(e.Header, newName!))) return Text.Format(Key("store.exists"), newName);
        var r = ReadFile(Path.Combine(Directory, old.FileName));
        if (!r.IsOk) return r.Error;
        return Write(_f.WithHeader(r.Value!, header), old.FileName);
    }

    /// <summary>Remplace l'élément de ce nom par <paramref name="item"/> (même fichier, même nom exigé) ; écriture atomique.</summary>
    public string? Replace(string name, T item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var e = Find(name);
        if (e == null) return Text.Format(Key("store.unknown"), name);
        var header = _f.HeaderOf(item);
        if (_f.ValidateHeader(header) is { } bad) return Text.Format(Key("header.invalid"), bad);
        if (!SameName(header, name)) return Text.Format(Key("store.exists"), _f.NameOf(header));
        return Write(item, e.FileName);
    }

    public string? Delete(string name)
    {
        var e = Find(name);
        if (e == null) return Text.Format(Key("store.unknown"), name);
        var target = Path.Combine(Directory, e.FileName);
        try { File.Delete(target); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Text.Format(Key("store.io"), ex.Message); }
        finally { lock (_gate) _index.Remove(target); }
    }

    /// <summary>Importe un fichier externe : taille bornée, décodage, puis <see cref="Save"/> (jamais une copie brute).</summary>
    public Result<T, string> Import(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Result<T, string>.Fail(Text.Format(Key("store.badpath"), path ?? ""));
        var r = ReadFile(path);
        if (!r.IsOk) return r;
        return Save(r.Value!, overwrite: false) is { } err ? Result<T, string>.Fail(err) : r;
    }

    /// <summary>Exporte l'élément vers <paramref name="path"/> (encodage canonique, écriture atomique).</summary>
    public string? Export(string name, string path)
    {
        if (!string.Equals(Path.GetExtension(path ?? ""), _f.Extension, StringComparison.OrdinalIgnoreCase)) return Text.Format(Key("store.badpath"), path ?? "");
        var r = Load(name);
        if (!r.IsOk) return r.Error;
        return WriteAtomic(path!, _f.Encode(r.Value!));
    }

    /// <summary>Exporte un élément qui n'est pas forcément dans la bibliothèque (encodage canonique, écriture atomique).</summary>
    public string? Export(T item, string path)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!string.Equals(Path.GetExtension(path ?? ""), _f.Extension, StringComparison.OrdinalIgnoreCase)) return Text.Format(Key("store.badpath"), path ?? "");
        byte[] bytes;
        try { bytes = _f.Encode(item); }
        catch (ArgumentException ex) { return Text.Format(Key("header.invalid"), ex.Message); }
        if (bytes.Length > _f.MaxBytes) return Text.Get(Key("toolarge"));
        var check = _f.Decode(bytes);   // jamais exporter un fichier que la relecture refuserait (M6)
        if (!check.IsOk) return Text.Format(Key("header.invalid"), check.Error);
        return WriteAtomic(path!, bytes);
    }

    private string? Write(T item, string fileName)
    {
        byte[] bytes;
        try { bytes = _f.Encode(item); }
        catch (ArgumentException ex) { return Text.Format(Key("header.invalid"), ex.Message); }
        if (bytes.Length > _f.MaxBytes) return Text.Get(Key("toolarge"));
        var check = _f.Decode(bytes);   // jamais écrire un fichier que la relecture refuserait (l'ancien élément reste intact)
        if (!check.IsOk) return Text.Format(Key("header.invalid"), check.Error);
        try { System.IO.Directory.CreateDirectory(Directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return Text.Format(Key("store.io"), ex.Message); }
        var target = Path.Combine(Directory, fileName);
        try { return WriteAtomic(target, bytes); }
        finally { lock (_gate) _index.Remove(target); }
    }

    /// <summary>Temporaire unique dans le même dossier, écrit et vidé sur disque, puis remplacement ; échec : message, temporaire supprimé.</summary>
    private string? WriteAtomic(string path, byte[] bytes)
    {
        string tmp = "";
        try
        {
            var name = Path.GetFileName(path);
            if (name.Length == 0 || name.Contains(':')) return Text.Format(Key("store.badpath"), name);   // « : » = flux de données NTFS
            var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            tmp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            _beforeReplace?.Invoke(tmp);
            File.Move(tmp, path, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Text.Format(Key("store.io"), ex.Message);
        }
        finally
        {
            try { if (tmp.Length > 0 && File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---------- noms de fichier ----------

    private string NewFileName(string name, IReadOnlyList<LibraryEntry<THeader>> entries)
    {
        var stem = LibraryFileNames.Stem(name, _f.DefaultStem);
        var used = entries.Select(e => e.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++)
        {
            var file = (i == 1 ? stem : stem + "-" + i.ToString(CultureInfo.InvariantCulture)) + _f.Extension;
            if (!used.Contains(file) && !File.Exists(Path.Combine(Directory, file))) return file;
        }
    }
}

/// <summary>Noms de fichier des bibliothèques : identifiant ASCII dérivé du nom.</summary>
internal static class LibraryFileNames
{
    public const int MaxStem = 40;

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "com0", "lpt0", "conin", "conout", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    /// <summary>Identifiant ASCII dérivé du nom (minuscules, chiffres, tirets), évitant les noms réservés de Windows ; vide = <paramref name="fallback"/>.</summary>
    internal static string Stem(string name, string fallback)
    {
        var sb = new StringBuilder();
        bool dash = false;
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            char l = char.ToLowerInvariant(c);
            if (l is (>= 'a' and <= 'z') or (>= '0' and <= '9')) { sb.Append(l); dash = false; }
            else if (!dash && sb.Length > 0) { sb.Append('-'); dash = true; }
        }
        var stem = sb.ToString().Trim('-');
        if (stem.Length > MaxStem) stem = stem[..MaxStem].TrimEnd('-');
        if (stem.Length == 0) stem = fallback;
        return Reserved.Contains(stem) ? fallback + "-" + stem : stem;
    }
}
