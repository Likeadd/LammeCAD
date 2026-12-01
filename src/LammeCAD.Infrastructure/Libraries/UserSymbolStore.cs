using System.Text;
using System.Text.Json;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Blocks;

namespace LammeCAD.Infrastructure.Libraries;

/// <summary>
/// Codec des symboles utilisateur (spec 21 § 5), entrée non fiable : taille bornée avant lecture, UTF-8 strict, profondeur JSON bornée,
/// nombres finis, format <c>lammecad-symbols/1</c>, puis <see cref="SymbolValidator"/> et règles de l'éditeur (clé <c>user.*</c>, bornes) ; refus intégral.
/// </summary>
public static class UserSymbolCodec
{
    /// <summary>Taille maximale d'un fichier <c>.vsym</c> (un symbole).</summary>
    public const int MaxBytes = 1024 * 1024;
    /// <summary>Taille maximale d'un lot <c>.json</c> importé.</summary>
    public const int MaxBatchBytes = 16 * 1024 * 1024;
    public const int MaxBatchSymbols = 1000;
    public const int MaxDepth = 16;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] Encode(SymbolDefinition s) => Encoding.UTF8.GetBytes(SymbolJson.WriteLibrary(new[] { s }));

    public static byte[] EncodeBatch(IEnumerable<SymbolDefinition> symbols) => Encoding.UTF8.GetBytes(SymbolJson.WriteLibrary(symbols));

    /// <summary>Un fichier <c>.vsym</c> : exactement un symbole valide.</summary>
    public static Result<SymbolDefinition, string> Decode(byte[] bytes)
    {
        var r = DecodeBatch(bytes, MaxBytes);
        if (!r.IsOk) return Result<SymbolDefinition, string>.Fail(r.Error!);
        return r.Value!.Count == 1 ? Result<SymbolDefinition, string>.Ok(r.Value[0]) : Result<SymbolDefinition, string>.Fail(Text.Get("symed.file.single"));
    }

    /// <summary>Lot <c>lammecad-symbols/1</c> : ≤ <see cref="MaxBatchSymbols"/> symboles valides à clés <c>user.*</c> uniques ; une erreur refuse le lot entier.</summary>
    public static Result<IReadOnlyList<SymbolDefinition>, string> DecodeBatch(byte[] bytes, int maxBytes = MaxBatchBytes)
    {
        static Result<IReadOnlyList<SymbolDefinition>, string> Fail(string m) => Result<IReadOnlyList<SymbolDefinition>, string>.Fail(m);
        if (bytes == null || bytes.Length == 0) return Fail(Text.Get("symed.file.empty"));
        if (bytes.Length > maxBytes) return Fail(Text.Format("symed.file.toobig", bytes.Length, maxBytes));
        string json;
        try { json = StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return Fail(Text.Get("symed.file.utf8")); }
        SymbolJson.LibraryFile lib;
        try
        {
            using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth, CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return Fail(Text.Get("symed.file.format"));
                if (doc.RootElement.TryGetProperty("symbols", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > MaxBatchSymbols)
                    return Fail(Text.Format("symed.file.toomany", MaxBatchSymbols));
                if (!AllFinite(doc.RootElement)) return Fail(Text.Get("symed.file.number"));
            }
            lib = SymbolJson.ParseLibrary(json);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException or NotSupportedException)
        {
            return Fail(Text.Format("symed.file.format.detail", ex.Message));
        }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in lib.Symbols)
        {
            if (s == null || s.Key == null) return Fail(Text.Get("symed.file.format"));
            if (s.Primitives.Any(p => p == null) || s.ConnectionPoints.Any(c => c == null || c.Id == null || c.Label == null) || s.InternalLinks.Any(l => l == null)
                || s.Keywords.Any(k => k == null) || s.Name == null || s.Category == null || s.FunctionLetter == null)
                return Fail(Text.Format("symed.file.invalid", s.Key, Text.Get("symed.file.null")));
            if (!keys.Add(s.Key)) return Fail(Text.Format("symed.file.invalid", s.Key, Text.Get("symed.file.dupkey")));
            var issues = SymbolEditorRules.Check(s, StoreContext(s)).Where(i => i.IsBlocking).ToList();
            if (issues.Count > 0) return Fail(Text.Format("symed.file.invalid", s.Key, issues[0].Message));
        }
        return Result<IReadOnlyList<SymbolDefinition>, string>.Ok(lib.Symbols.ToList());
    }

    /// <summary>
    /// Contexte de validation du magasin : une copie d'un symbole livré (attribut <c>source.key</c>) garde ses broches au pas de 2,5 mm du
    /// validateur livré (avertissement dans l'éditeur, jamais un refus à l'enregistrement ni à la relecture ; revue P20 symed I1).
    /// </summary>
    internal static SymbolEditorContext StoreContext(SymbolDefinition s) =>
        s.Attributes.TryGetValue(SymbolEditorRules.SourceKeyAttribute, out var src) && !string.IsNullOrWhiteSpace(src)
            ? SymbolEditorContext.None with { InheritedPins = s.ConnectionPoints }
            : SymbolEditorContext.None;

    private static bool AllFinite(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Number:
                return e.TryGetDouble(out var d) && double.IsFinite(d);
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) if (!AllFinite(x)) return false;
                return true;
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject()) if (!AllFinite(p.Value)) return false;
                return true;
            case JsonValueKind.String:
                return e.GetString()!.Length <= 4096;
            default:
                return true;
        }
    }
}

/// <summary>
/// Bibliothèque <b>utilisateur</b> de symboles (spec 21 § 5) : un fichier <c>.vsym</c> par symbole (défaut <c>%APPDATA%\LammeCAD\symbols</c>), nom = clé.
/// Même moteur que les blocs et macros (<see cref="LibraryFileStore{T,THeader}"/>) : fichiers non fiables bornés, écriture atomique relue avant
/// remplacement, fichier illisible ou en double omis et journalisé. Seules les clés <c>user.*</c> sont acceptées : un symbole livré n'est jamais écrasé.
/// </summary>
public sealed class UserSymbolStore
{
    public const string Extension = ".vsym";
    public const string BatchExtension = ".json";

    private static readonly LibraryFileFormat<SymbolDefinition, SymbolDefinition> Format = new(
        Extension, UserSymbolCodec.MaxBytes, "symbole", "symed",
        UserSymbolCodec.Encode, UserSymbolCodec.Decode,
        s => s, s => s.Key, s => s == null ? Text.Get("symed.file.format") : SymbolEditorRules.Check(s, UserSymbolCodec.StoreContext(s)).FirstOrDefault(i => i.IsBlocking)?.Message,
        (_, h) => h, (h, name) => h with { Key = name });

    private readonly LibraryFileStore<SymbolDefinition, SymbolDefinition> _store;

    /// <param name="directory">Dossier (nul : <see cref="DefaultDirectory"/>).</param>
    /// <param name="log">Journal des fichiers omis.</param>
    /// <param name="beforeReplace">Point d'observation (tests) appelé avec le temporaire complet juste avant le remplacement.</param>
    public UserSymbolStore(string? directory = null, Action<string>? log = null, Action<string>? beforeReplace = null) =>
        _store = new LibraryFileStore<SymbolDefinition, SymbolDefinition>(directory ?? DefaultDirectory, Format, log, beforeReplace);

    public string Directory => _store.Directory;

    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "symbols");

    /// <summary>Symboles valides (le fichier entier est décodé au balayage), triés par clé, au plus 1 000.</summary>
    public IReadOnlyList<SymbolDefinition> List() => _store.List().Select(e => e.Header).ToList();

    public Result<SymbolDefinition, string> Load(string key) => _store.Load(key);

    /// <summary>Nombre maximal de symboles utilisateur : au-delà, le balayage les omettrait (revue P20 symed I4).</summary>
    public const int MaxSymbols = LibraryFileStore<SymbolDefinition, SymbolDefinition>.MaxListed;

    /// <summary>
    /// Enregistre ; clé déjà prise sans <paramref name="overwrite"/> = refus ; clé hors <c>user.*</c> = refus ; nouveau symbole quand la
    /// bibliothèque en compte déjà <see cref="MaxSymbols"/> = refus (sinon il serait invisible et sa clé réutilisable dans un second fichier).
    /// </summary>
    public string? Save(SymbolDefinition s, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(s);
        var list = List();
        bool exists = list.Any(e => string.Equals(e.Key, s.Key, StringComparison.OrdinalIgnoreCase));
        if (!exists && list.Count >= MaxSymbols) return Text.Format("symed.store.full", MaxSymbols);
        return _store.Save(s, overwrite);
    }

    public string? Delete(string key) => _store.Delete(key);

    /// <summary>
    /// Importe un <c>.vsym</c> ou un lot <c>.json</c> : taille bornée avant lecture, décodage complet ; une clé déjà présente (utilisateur ou
    /// <paramref name="isShipped"/>) refuse l'import entier, rien n'est écrit. Retourne les symboles importés.
    /// </summary>
    public Result<IReadOnlyList<SymbolDefinition>, string> Import(string path, Func<string, bool>? isShipped = null)
    {
        static Result<IReadOnlyList<SymbolDefinition>, string> Fail(string m) => Result<IReadOnlyList<SymbolDefinition>, string>.Fail(m);
        if (string.IsNullOrWhiteSpace(path)) return Fail(Text.Format("symed.store.badpath", path ?? ""));
        var ext = Path.GetExtension(path);
        bool single = string.Equals(ext, Extension, StringComparison.OrdinalIgnoreCase);
        if (!single && !string.Equals(ext, BatchExtension, StringComparison.OrdinalIgnoreCase)) return Fail(Text.Format("symed.store.badpath", path));
        int max = single ? UserSymbolCodec.MaxBytes : UserSymbolCodec.MaxBatchBytes;
        byte[] bytes;
        try
        {
            var len = new FileInfo(path).Length;
            if (len > max) return Fail(Text.Format("symed.store.toobig", len, max));
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Fail(Text.Format("symed.store.io", ex.Message));
        }
        var decoded = UserSymbolCodec.DecodeBatch(bytes, max);
        if (!decoded.IsOk) return decoded;
        var existing = List().Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var s in decoded.Value!)
            if (existing.Contains(s.Key) || isShipped?.Invoke(s.Key) == true) return Fail(Text.Format("symed.store.exists", s.Key));
        if (existing.Count + decoded.Value!.Count > MaxSymbols) return Fail(Text.Format("symed.store.full", MaxSymbols));
        var written = new List<SymbolDefinition>();
        foreach (var s in decoded.Value!)
        {
            if (Save(s, overwrite: false) is { } err)
            {
                // Lot : tout ou rien. Un retrait impossible est signalé (jamais un import partiel passé sous silence).
                var left = written.Where(w => Delete(w.Key) != null).Select(w => w.Key).ToList();
                return Fail(left.Count == 0 ? err : err + Environment.NewLine + Text.Format("symed.store.rollback", string.Join(", ", left)));
            }
            written.Add(s);
        }
        return Result<IReadOnlyList<SymbolDefinition>, string>.Ok(written);
    }

    /// <summary>Exporte un symbole (<c>.vsym</c>) ; écriture atomique.</summary>
    public string? Export(SymbolDefinition s, string path) => _store.Export(s, path);

    /// <summary>Exporte un lot (<c>.json</c> <c>lammecad-symbols/1</c>) ; relu avant écriture, écriture atomique.</summary>
    public string? ExportBatch(IReadOnlyList<SymbolDefinition> symbols, string path)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        if (!string.Equals(Path.GetExtension(path ?? ""), BatchExtension, StringComparison.OrdinalIgnoreCase)) return Text.Format("symed.store.badpath", path ?? "");
        var bytes = UserSymbolCodec.EncodeBatch(symbols);
        var check = UserSymbolCodec.DecodeBatch(bytes);
        if (!check.IsOk) return check.Error;
        string tmp = "";
        try
        {
            var full = Path.GetFullPath(path!);
            if (Path.GetFileName(full).Contains(':')) return Text.Format("symed.store.badpath", path);
            tmp = Path.Combine(Path.GetDirectoryName(full) ?? "", "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, full, overwrite: true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Text.Format("symed.store.io", ex.Message);
        }
        finally
        {
            try { if (tmp.Length > 0 && File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
