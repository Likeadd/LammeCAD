using System.Text.Json;
using System.Text.RegularExpressions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;

namespace LammeCAD.Infrastructure.Libraries;

/// <summary>
/// Base de symboles de l'utilisateur : un dossier de fichiers <c>.vsym</c> et son en-tête <c>base.json</c>. Partagée = dossier choisi par
/// l'utilisateur (lecteur réseau compris) ; non disponible = dossier partagé injoignable pour l'instant.
/// </summary>
public sealed record SymbolBase(string Id, string Name, string Description, string Directory, bool IsPersonal = false, bool IsShared = false, bool IsAvailable = true);

/// <summary>
/// Registre des bases de symboles : la base personnelle (toujours présente), les bases créées ici (un sous-dossier chacune) et les dossiers
/// partagés. Les en-têtes sont non fiables (taille bornée, identifiant contrôlé). Retirer une base n'efface jamais ses symboles : le dossier
/// d'une base locale est déplacé dans <c>_retirees</c>, un dossier partagé est seulement oublié.
/// </summary>
public sealed partial class SymbolBaseRegistry
{
    public const string HeaderFile = "base.json", Format = "lammecad-base/1", RemovedFolder = "_retirees";
    /// <summary>Sous-dossiers d'une base : blocs (<c>.vblock</c>) et macros (<c>.vmacro</c>).</summary>
    public const string BlocksFolder = "blocs", MacrosFolder = "macros";
    public const int MaxHeaderBytes = 64 * 1024;
    /// <summary>Attente maximale d'un dossier partagé : au-delà, la base est dite indisponible (l'interface ne se fige pas).</summary>
    public static readonly TimeSpan ShareTimeout = TimeSpan.FromSeconds(2);

    private readonly string _personal, _root;
    private readonly Func<IReadOnlyList<string>> _shared;
    private readonly Action<string> _log;
    private readonly Dictionary<string, UserSymbolStore> _stores = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Header(string? Format, string? Id, string? Name, string? Description);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 4, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="personalDirectory">Dossier des symboles personnels (nul : <see cref="UserSymbolStore.DefaultDirectory"/>).</param>
    /// <param name="root">Dossier des bases créées ici (nul : <see cref="DefaultRoot"/>).</param>
    /// <param name="shared">Dossiers partagés enregistrés dans les préférences.</param>
    /// <param name="log">Journal des bases et fichiers omis.</param>
    public SymbolBaseRegistry(string? personalDirectory = null, string? root = null, Func<IReadOnlyList<string>>? shared = null, Action<string>? log = null)
    {
        _personal = personalDirectory ?? UserSymbolStore.DefaultDirectory;
        _root = root ?? DefaultRoot;
        _shared = shared ?? (() => Array.Empty<string>());
        _log = log ?? (_ => { });
    }

    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "bases");

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{2,62}$")]
    private static partial Regex IdPattern();

    private static bool ValidId(string? id) => id != null && IdPattern().IsMatch(id) && id != ProjectSymbolBases.Personal && !ProjectSymbolBases.IsShipped(id);

    // ---------- lecture ----------

    /// <summary>Bases connues : personnelle, locales (par nom), partagées (ordre d'ajout). Un identifiant déjà vu est omis et journalisé.</summary>
    public IReadOnlyList<SymbolBase> List()
    {
        var result = new List<SymbolBase> { new(ProjectSymbolBases.Personal, Text.Get("bases.personal"), Text.Get("bases.personal.desc"), _personal, IsPersonal: true) };
        void Add(SymbolBase b)
        {
            if (result.Any(x => x.Id == b.Id)) { _log(Text.Format("bases.log.duplicate", b.Name, b.Directory)); return; }
            result.Add(b);
        }
        var local = new List<SymbolBase>();
        try
        {
            if (Directory.Exists(_root))
                foreach (var dir in Directory.EnumerateDirectories(_root).Where(d => Path.GetFileName(d) != RemovedFolder).Order(StringComparer.Ordinal).Take(ProjectSymbolBases.MaxBases))
                {
                    if (ReadHeader(dir) is { } b) local.Add(b);
                    else _log(Text.Format("bases.log.unreadable", dir));
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log(Text.Format("bases.err.io", ex.Message)); }
        foreach (var b in local.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)) Add(b);
        foreach (var dir in _shared().Take(ProjectSymbolBases.MaxBases))
            Add(Reachable(dir) && ReadHeader(dir) is { } b ? b with { IsShared = true }
                : new SymbolBase("absente:" + dir, Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), dir, dir, IsShared: true, IsAvailable: false));
        return result;
    }

    private static bool Reachable(string dir)
    {
        var probe = Task.Run(() => Directory.Exists(dir));
        try { return probe.Wait(ShareTimeout) && probe.Result; }
        catch (AggregateException) { return false; }
    }

    private static SymbolBase? ReadHeader(string dir)
    {
        try
        {
            var file = new FileInfo(Path.Combine(dir, HeaderFile));
            if (!file.Exists || file.Length > MaxHeaderBytes) return null;
            var h = JsonSerializer.Deserialize<Header>(File.ReadAllText(file.FullName), Json);
            if (h == null || h.Format != Format || !ValidId(h.Id)) return null;
            var name = ProjectSymbolBases.CleanName(h.Name);
            return new SymbolBase(h.Id!, name.Length == 0 ? h.Id! : name, CleanDescription(h.Description), dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static string CleanDescription(string? d)
    {
        var s = new string((d ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return s.Length > 400 ? s[..400] : s;
    }

    /// <summary>Magasin des symboles d'une base (gardé en mémoire : seuls les fichiers nouveaux ou modifiés sont relus).</summary>
    public UserSymbolStore Store(SymbolBase b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return _stores.TryGetValue(b.Directory, out var s) ? s : _stores[b.Directory] = new UserSymbolStore(b.Directory, _log);
    }

    // ---------- écriture ----------

    private static string? CheckName(string? name, IEnumerable<SymbolBase> others)
    {
        var n = ProjectSymbolBases.CleanName(name);
        if (n.Length == 0) return Text.Get("bases.err.name");
        return others.Any(o => string.Equals(o.Name, n, StringComparison.CurrentCultureIgnoreCase)) ? Text.Format("bases.err.taken", n) : null;
    }

    /// <summary>Crée une base vide dans le dossier des bases de ce poste.</summary>
    public Result<SymbolBase, string> Create(string name, string description = "")
    {
        if (CheckName(name, List()) is { } bad) return Result<SymbolBase, string>.Fail(bad);
        var id = NewId(name);
        return WriteHeader(new SymbolBase(id, ProjectSymbolBases.CleanName(name), CleanDescription(description), Path.Combine(_root, id)));
    }

    /// <summary>
    /// Ajoute un dossier partagé : base existante (en-tête lu) ou dossier sans en-tête, qui devient une base portant son nom. L'appelant
    /// enregistre le dossier dans ses préférences.
    /// </summary>
    public Result<SymbolBase, string> Link(string folder)
    {
        static Result<SymbolBase, string> Fail(string m) => Result<SymbolBase, string>.Fail(m);
        if (string.IsNullOrWhiteSpace(folder) || !Reachable(folder)) return Fail(Text.Format("bases.err.folder", folder));
        var full = Path.GetFullPath(folder);
        var known = List();
        if (known.FirstOrDefault(b => SamePath(b.Directory, full)) is { } same) return Fail(Text.Format("bases.err.known", same.Name));
        if (File.Exists(Path.Combine(full, HeaderFile)))
        {
            if (ReadHeader(full) is not { } found) return Fail(Text.Format("bases.err.header", full));
            return known.FirstOrDefault(b => b.Id == found.Id) is { } twin ? Fail(Text.Format("bases.err.known", twin.Name)) : Result<SymbolBase, string>.Ok(found with { IsShared = true });
        }
        var name = ProjectSymbolBases.CleanName(Path.GetFileName(Path.TrimEndingDirectorySeparator(full)));
        if (name.Length == 0) name = Text.Get("bases.shared");
        for (int i = 2; known.Any(b => string.Equals(b.Name, name, StringComparison.CurrentCultureIgnoreCase)); i++) name = Path.GetFileName(full) + " " + i;
        return WriteHeader(new SymbolBase(NewId(name), name, "", full, IsShared: true));
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static string NewId(string name)
    {
        var stem = UserSymbolFactory.Sanitize(name).Replace('_', '-').Replace('.', '-');
        return (stem.Length > 40 ? stem[..40] : stem) + "-" + Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>Nom et description ; retourne le motif du refus, ou nul. La base personnelle garde son nom.</summary>
    public string? Update(string id, string name, string description)
    {
        var all = List();
        if (all.FirstOrDefault(b => b.Id == id) is not { IsPersonal: false, IsAvailable: true } b) return Text.Get("bases.err.fixed");
        if (CheckName(name, all.Where(x => x.Id != id)) is { } bad) return bad;
        var r = WriteHeader(b with { Name = ProjectSymbolBases.CleanName(name), Description = CleanDescription(description) });
        return r.IsOk ? null : r.Error;
    }

    /// <summary>Retire une base : dossier local déplacé dans <see cref="RemovedFolder"/> (récupérable) ; dossier partagé inchangé. Nul = fait.</summary>
    public string? Remove(string id)
    {
        if (List().FirstOrDefault(b => b.Id == id) is not { IsPersonal: false } b) return Text.Get("bases.err.fixed");
        if (b.IsShared) return null;
        try
        {
            var to = Path.Combine(_root, RemovedFolder, b.Id + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            Directory.Move(b.Directory, to);
            _stores.Remove(b.Directory);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Text.Format("bases.err.io", ex.Message); }
    }

    private static Result<SymbolBase, string> WriteHeader(SymbolBase b)
    {
        var path = Path.Combine(b.Directory, HeaderFile);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(b.Directory);
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Header(Format, b.Id, b.Name, b.Description), Json));
            File.Move(tmp, path, overwrite: true);
            return Result<SymbolBase, string>.Ok(b);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return Result<SymbolBase, string>.Fail(Text.Format("bases.err.io", ex.Message));
        }
    }
}
