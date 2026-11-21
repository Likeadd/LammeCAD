using System.Globalization;
using System.Text;
using VoltCAD.Application.Localization;
using VoltCAD.Domain;
using VoltCAD.Domain.Blocks;

namespace VoltCAD.Infrastructure.Blocks;

/// <summary>Bloc de la bibliothèque : en-tête (faisant foi pour le nom) et nom du fichier <c>.vblock</c> dans le dossier de la bibliothèque.</summary>
public sealed record BlockEntry(BlockHeader Header, string FileName);

/// <summary>
/// Bibliothèque <b>utilisateur</b> de blocs (spec P14 § 5) : un fichier <c>.vblock</c> par bloc dans un dossier (défaut
/// <c>%APPDATA%\VoltCAD\blocks</c>) ; les blocs ne sont pas stockés dans le projet. Les fichiers sont non fiables : taille bornée avant
/// lecture, <see cref="BlockCodec.TryDecode"/>, refus intégral. Toute écriture = temporaire dans le même dossier puis remplacement ;
/// échec = destination inchangée, temporaire supprimé, message (jamais d'exception vers l'appelant pour une erreur de fichier).
/// Nom unique (ordinal, insensible à la casse) ; fichier illisible ou en double : omis de <see cref="List"/> et journalisé.
/// </summary>
public sealed class BlockLibraryStore
{
    public const string Extension = ".vblock";
    public const int MaxListed = 1000, MaxScanned = 10_000, MaxStem = 40;
    /// <summary>Octets lus (hors index) par balayage de la bibliothèque.</summary>
    public const long MaxScanBytes = 256L * 1024 * 1024;

    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "com0", "lpt0", "conin", "conout", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    };

    private readonly Action<string> _log;
    private readonly Action<string>? _beforeReplace;
    private readonly object _gate = new();
    private readonly Dictionary<string, Indexed> _index = new(StringComparer.OrdinalIgnoreCase);
    private int _decoded;

    /// <summary>Diagnostic/tests : nombre de fichiers lus et décodés depuis la création du magasin.</summary>
    internal int FilesDecoded => Volatile.Read(ref _decoded);

    /// <param name="directory">Dossier de la bibliothèque (nul : <see cref="DefaultDirectory"/>).</param>
    /// <param name="log">Journal des fichiers omis (nul : ignoré).</param>
    /// <param name="beforeReplace">Point d'observation (tests) appelé avec le temporaire complet juste avant le remplacement ; peut lever une exception d'E/S.</param>
    public BlockLibraryStore(string? directory = null, Action<string>? log = null, Action<string>? beforeReplace = null)
    {
        Directory = directory ?? DefaultDirectory;
        _log = log ?? (_ => { });
        _beforeReplace = beforeReplace;
    }

    public string Directory { get; }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VoltCAD", "blocks");

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---------- lecture ----------

    /// <summary>Blocs valides, triés par nom ; au plus <see cref="MaxListed"/>. Illisible ou en double : omis et journalisé.</summary>
    /// <remarks>
    /// Index en mémoire par fichier (taille + date d'écriture) : seul un fichier nouveau ou modifié est relu et décodé. Les octets lus par
    /// balayage sont bornés (<see cref="MaxScanBytes"/>) ; les fichiers non traités le sont au balayage suivant.
    /// </remarks>
    public IReadOnlyList<BlockEntry> List()
    {
        lock (_gate)
        {
            var entries = new List<BlockEntry>();
            var files = Candidates();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long budget = MaxScanBytes;
            foreach (var path in files)
            {
                var file = Path.GetFileName(path);
                seen.Add(path);
                var (hit, error) = Index(path, ref budget);
                if (error != null) { _log(Text.Format("p14.l4c.store.log.unreadable", file, error)); continue; }
                if (hit == null) continue;
                var h = hit;
                if (entries.FirstOrDefault(e => SameName(e.Header.Name, h.Name)) is { } first)
                {
                    _log(Text.Format("p14.l4c.store.log.duplicate", file, first.FileName));
                    continue;
                }
                if (entries.Count >= MaxListed)
                {
                    _log(Text.Format("p14.l4c.store.log.capped", MaxListed));
                    break;
                }
                entries.Add(new BlockEntry(h, file));
            }
            foreach (var k in _index.Keys.Where(k => !seen.Contains(k)).ToList()) _index.Remove(k);
            return entries.OrderBy(e => e.Header.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Header.Name, StringComparer.Ordinal).ToList();
        }
    }

    private sealed record Indexed(long Length, long Ticks, BlockHeader? Header, string? Error);

    /// <summary>En-tête (ou motif d'illisibilité) d'un fichier, depuis l'index s'il est à jour. En-tête nul sans erreur : budget d'octets épuisé.</summary>
    private (BlockHeader? Header, string? Error) Index(string path, ref long budget)
    {
        long length, ticks;
        try { var fi = new FileInfo(path); length = fi.Length; ticks = fi.LastWriteTimeUtc.Ticks; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (null, Text.Format("p14.l4c.store.io", ex.Message)); }
        if (_index.TryGetValue(path, out var c) && c.Length == length && c.Ticks == ticks) return (c.Header, c.Error);
        if (length > BlockCodec.MaxBytes) { var big = Text.Format("p14.l4c.store.toobig", length, BlockCodec.MaxBytes); _index[path] = new Indexed(length, ticks, null, big); return (null, big); }
        if (budget < length) { _log(Text.Format("p14.l4c.store.log.capped", MaxScanBytes / (1024 * 1024) + " Mio")); budget = 0; return (null, null); }
        budget -= length;
        var r = ReadFile(path);
        var e = new Indexed(length, ticks, r.IsOk ? r.Value!.Header : null, r.IsOk ? null : r.Error);
        _index[path] = e;
        return (e.Header, e.Error);
    }

    /// <summary>Fichiers <c>.vblock</c> du dossier, triés (ordinal) pour un résultat déterministe, au plus <see cref="MaxScanned"/>.</summary>
    private List<string> Candidates()
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return new List<string>();
            var all = System.IO.Directory.EnumerateFiles(Directory)
                .Where(p => string.Equals(Path.GetExtension(p), Extension, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal).ToList();
            if (all.Count > MaxScanned)
            {
                _log(Text.Format("p14.l4c.store.log.capped", MaxScanned));
                all.RemoveRange(MaxScanned, all.Count - MaxScanned);
            }
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log(Text.Format("p14.l4c.store.io", ex.Message));
            return new List<string>();
        }
    }

    /// <summary>Taille bornée <b>avant</b> lecture, puis décodage complet ; toute erreur est un message.</summary>
    private Result<Block, string> ReadFile(string path)
    {
        try
        {
            long length = new FileInfo(path).Length;
            if (length > BlockCodec.MaxBytes) return Result<Block, string>.Fail(Text.Format("p14.l4c.store.toobig", length, BlockCodec.MaxBytes));
            var bytes = File.ReadAllBytes(path);
            Interlocked.Increment(ref _decoded);
            return BlockCodec.TryDecode(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Result<Block, string>.Fail(Text.Format("p14.l4c.store.io", ex.Message));
        }
    }

    /// <summary>Bloc de ce nom (insensible à la casse) ou motif du refus.</summary>
    public Result<Block, string> Load(string name)
    {
        var e = Find(name);
        return e == null ? Result<Block, string>.Fail(Text.Format("p14.l4c.store.unknown", name)) : ReadFile(Path.Combine(Directory, e.FileName));
    }

    private BlockEntry? Find(string name) => name == null ? null : List().FirstOrDefault(e => SameName(e.Header.Name, name));

    // ---------- écriture ----------

    /// <summary>Enregistre le bloc ; nom déjà pris sans <paramref name="overwrite"/> = refus. Retourne le motif du refus, nul si écrit.</summary>
    public string? Save(Block block, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (BlockCodec.ValidateHeader(block.Header) is { } bad) return Text.Format("p14.l4c.header.invalid", bad);
        var entries = List();
        var existing = entries.FirstOrDefault(e => SameName(e.Header.Name, block.Header.Name));
        if (existing != null && !overwrite) return Text.Format("p14.l4c.store.exists", block.Header.Name);
        return Write(block, existing?.FileName ?? NewFileName(block.Header.Name, entries));
    }

    /// <summary>Renomme (réécrit l'en-tête du même fichier, atomiquement). Nouveau nom invalide ou déjà pris par un autre bloc = refus.</summary>
    public string? Rename(string oldName, string newName)
    {
        var entries = List();
        var old = entries.FirstOrDefault(e => SameName(e.Header.Name, oldName ?? ""));
        if (old == null) return Text.Format("p14.l4c.store.unknown", oldName);
        var header = old.Header with { Name = newName ?? "" };
        if (BlockCodec.ValidateHeader(header) is { } bad) return Text.Format("p14.l4c.header.invalid", bad);
        if (entries.Any(e => e.FileName != old.FileName && SameName(e.Header.Name, newName!))) return Text.Format("p14.l4c.store.exists", newName);
        var r = ReadFile(Path.Combine(Directory, old.FileName));
        if (!r.IsOk) return r.Error;
        return Write(r.Value! with { Header = header }, old.FileName);
    }

    public string? Delete(string name)
    {
        var e = Find(name);
        if (e == null) return Text.Format("p14.l4c.store.unknown", name);
        var target = Path.Combine(Directory, e.FileName);
        try { File.Delete(target); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Text.Format("p14.l4c.store.io", ex.Message); }
        finally { lock (_gate) _index.Remove(target); }
    }

    /// <summary>Importe un fichier externe : taille bornée, <see cref="BlockCodec.TryDecode"/>, puis <see cref="Save"/> (jamais une copie brute).</summary>
    public Result<Block, string> Import(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Result<Block, string>.Fail(Text.Format("p14.l4c.store.badpath", path ?? ""));
        var r = ReadFile(path);
        if (!r.IsOk) return r;
        return Save(r.Value!, overwrite: false) is { } err ? Result<Block, string>.Fail(err) : r;
    }

    /// <summary>Exporte le bloc vers <paramref name="path"/> (encodage canonique, écriture atomique).</summary>
    public string? Export(string name, string path)
    {
        if (!string.Equals(Path.GetExtension(path ?? ""), Extension, StringComparison.OrdinalIgnoreCase)) return Text.Format("p14.l4c.store.badpath", path ?? "");
        var r = Load(name);
        if (!r.IsOk) return r.Error;
        return WriteAtomic(path!, BlockCodec.Encode(r.Value!));
    }

    private string? Write(Block block, string fileName)
    {
        byte[] bytes;
        try { bytes = BlockCodec.Encode(block); }
        catch (ArgumentException ex) { return Text.Format("p14.l4c.header.invalid", ex.Message); }
        if (bytes.Length > BlockCodec.MaxBytes) return Text.Get("p14.l4c.toolarge");
        var check = BlockCodec.TryDecode(bytes);   // jamais écrire un fichier que la relecture refuserait (l'ancien bloc reste intact)
        if (!check.IsOk) return Text.Format("p14.l4c.header.invalid", check.Error);
        try { System.IO.Directory.CreateDirectory(Directory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return Text.Format("p14.l4c.store.io", ex.Message); }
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
            if (name.Length == 0 || name.Contains(':')) return Text.Format("p14.l4c.store.badpath", name);   // « : » = flux de données NTFS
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
            return Text.Format("p14.l4c.store.io", ex.Message);
        }
        finally
        {
            try { if (tmp.Length > 0 && File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---------- noms de fichier ----------

    /// <summary>Identifiant ASCII dérivé du nom (minuscules, chiffres, tirets), évitant les noms réservés de Windows.</summary>
    internal static string Stem(string name)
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
        if (stem.Length == 0) stem = "bloc";
        return Reserved.Contains(stem) ? "bloc-" + stem : stem;
    }

    private string NewFileName(string name, IReadOnlyList<BlockEntry> entries)
    {
        var stem = Stem(name);
        var used = entries.Select(e => e.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++)
        {
            var file = (i == 1 ? stem : stem + "-" + i.ToString(CultureInfo.InvariantCulture)) + Extension;
            if (!used.Contains(file) && !File.Exists(Path.Combine(Directory, file))) return file;
        }
    }
}
