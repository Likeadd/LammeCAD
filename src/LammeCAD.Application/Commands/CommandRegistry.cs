using System.Globalization;
using System.Text.Json;
using LammeCAD.Application.Localization;

namespace LammeCAD.Application.Commands;

/// <summary>Description d'une commande : source unique des menus, barres d'outils, palette, raccourcis, menus contextuels et CLI.</summary>
/// <param name="Id">Identifiant stable en notation pointée (ex. <c>file.new</c>, <c>draw.wire</c>).</param>
/// <param name="Title">Libellé localisé.</param>
/// <param name="Menu">Menu parent (ex. « Fichier »).</param>
/// <param name="Module">Module fonctionnel F-xx.</param>
/// <param name="DefaultShortcut">Raccourci par défaut (« Ctrl+Z »), ou nul.</param>
/// <param name="Icon">Nom d'icône (clé de ressource) ou nul.</param>
/// <param name="IsTool">Vrai pour un outil persistant (sortie par Échap / clic droit).</param>
public sealed record CommandDef(string Id, string Title, string Menu, string Module, string? DefaultShortcut = null, string? Icon = null, bool IsTool = false);

public sealed class CommandRegistry
{
    private sealed record Entry(CommandDef Def, Action<object?> Run, Func<object?, bool>? Can);

    private readonly Dictionary<string, Entry> _cmds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    public event EventHandler? Changed;

    /// <summary>Après l'exécution d'une commande (identifiant) : rafraîchissement des états de vue non notifiés (barre d'état).</summary>
    public event Action<string>? Executed;

    public IReadOnlyList<CommandDef> All => _cmds.Values.Select(e => e.Def).OrderBy(d => d.Menu, StringComparer.Ordinal).ThenBy(d => d.Title, StringComparer.CurrentCulture).ToList();

    public void Register(CommandDef def, Action<object?> run, Func<object?, bool>? canExecute = null)
    {
        if (string.IsNullOrWhiteSpace(def.Id) || def.Id.Any(char.IsUpper) || def.Id.Contains(' '))
            throw new ArgumentException($"identifiant de commande invalide : « {def.Id} » (minuscules, notation pointée)");
        if (!_cmds.TryAdd(def.Id, new Entry(def, run, canExecute)))
            throw new InvalidOperationException($"commande déjà enregistrée : {def.Id}");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Titre localisé (clé <c>cmd.id</c>) ; repli sur le titre français du registre. Culture : <see cref="Text.Current"/> par défaut.</summary>
    public string Title(string id, CultureInfo? culture = null) =>
        _cmds.TryGetValue(id, out var e) ? Text.CommandTitle(id, e.Def.Title, culture) : id;

    /// <summary>Nom localisé du menu d'une commande (clé <c>menu.nom</c>).</summary>
    public string MenuTitle(string menu, CultureInfo? culture = null) => Text.Menu(menu, culture);

    public CommandDef? Find(string id) => _cmds.TryGetValue(id, out var e) ? e.Def : null;

    public bool CanExecute(string id, object? parameter = null) =>
        _cmds.TryGetValue(id, out var e) && (e.Can?.Invoke(parameter) ?? true);

    /// <summary>Avant l'évaluation d'une commande connue (identifiant) : validation d'une saisie en attente, qui peut changer son exécutabilité.</summary>
    public event Action<string>? Executing;

    /// <summary>
    /// Après l'exécution réussie d'une commande lancée de premier niveau (pas depuis une autre commande) : identifiant et paramètre.
    /// Sert à l'enregistrement de commandes (<see cref="CommandRecorder"/>).
    /// </summary>
    public event Action<string, object?>? TopLevelRan;

    private int _depth;

    /// <summary>
    /// Nombre d'échecs signalés (<see cref="MarkFailed"/>) depuis le démarrage : une commande qui rattrape son erreur (message à l'utilisateur)
    /// est quand même « exécutée » ; comparer ce compteur avant/après dit si elle a échoué.
    /// </summary>
    public int Failures { get; private set; }

    /// <summary>Signale l'échec de la commande en cours (erreur attendue rattrapée et montrée à l'utilisateur).</summary>
    public void MarkFailed() => Failures++;

    /// <summary>Exécute la commande ; retourne faux si elle est inconnue ou non exécutable dans le contexte courant.</summary>
    public bool Execute(string id, object? parameter = null)
    {
        if (!_cmds.TryGetValue(id, out var e)) return false;
        Executing?.Invoke(id);
        if (!(e.Can?.Invoke(parameter) ?? true)) return false;
        int failures = Failures;
        _depth++;
        try { e.Run(parameter); }
        catch (Documents.DocumentReadOnlyException ex)
        {
            ReadOnlyRefused?.Invoke(id, ex);   // projet en lecture seule : rien n'a été écrit, la commande est simplement refusée
            return false;
        }
        finally { _depth--; }
        Executed?.Invoke(id);
        if (_depth == 0 && Failures == failures) TopLevelRan?.Invoke(id, parameter);   // une commande en échec n'est pas enregistrée
        return true;
    }

    /// <summary>Commande refusée parce que le projet est en lecture seule (aucune écriture n'a eu lieu).</summary>
    public event Action<string, Documents.DocumentReadOnlyException>? ReadOnlyRefused;

    // ---------- raccourcis ----------

    public string? ShortcutOf(string id) =>
        _overrides.TryGetValue(id, out var s) ? (s.Length == 0 ? null : s) : _cmds.GetValueOrDefault(id)?.Def.DefaultShortcut;

    /// <summary>Redéfinit (ou retire, avec une chaîne vide) le raccourci. Retourne la commande en conflit, s'il y en a une.</summary>
    public string? SetShortcut(string id, string? shortcut)
    {
        if (!_cmds.ContainsKey(id)) throw new KeyNotFoundException(id);
        string? norm = Normalize(shortcut);
        var conflict = norm == null ? null : _cmds.Keys.FirstOrDefault(k => k != id && Normalize(ShortcutOf(k)) == norm);
        _overrides[id] = norm == null ? "" : shortcut!.Trim();   // forme saisie conservée pour l'affichage ; la comparaison passe par Normalize
        Changed?.Invoke(this, EventArgs.Empty);
        return conflict;
    }

    public void ResetShortcuts() { _overrides.Clear(); Changed?.Invoke(this, EventArgs.Empty); }

    /// <summary>
    /// Commande liée à un raccourci (comparaison insensible à la casse et à l'ordre des modificateurs) : une surcharge de l'utilisateur l'emporte
    /// sur un raccourci par défaut ; à égalité, ordre des identifiants.
    /// </summary>
    public string? CommandFor(string shortcut)
    {
        var n = Normalize(shortcut);
        return n == null ? null : _cmds.Keys.Where(k => Normalize(ShortcutOf(k)) == n)
            .OrderBy(k => _overrides.ContainsKey(k) ? 0 : 1).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>Raccourci effectif de la commande sous forme canonique (nul si aucun ou illisible).</summary>
    private string? CanonicalOf(string id) => ShortcutRules.TryParse(ShortcutOf(id), out var c) ? c : null;

    public static string? Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var key = parts[^1];
        var mods = parts[..^1].Select(m => m.ToLowerInvariant() switch { "control" => "ctrl", var x => x }).Distinct().OrderBy(m => m, StringComparer.Ordinal);
        // autres noms d'une même touche WPF (Key.Next, Key.Prior, Key.Return, Key.Oem1 = OemSemicolon…) et alias admis par ShortcutRules
        var name = key.ToLowerInvariant() switch
        {
            "next" => "pagedown", "prior" => "pageup", "return" => "enter", "esc" => "escape", "del" => "delete", "backspace" => "back",
            "oem1" => "oemsemicolon", "oem2" => "oemquestion", "oem3" => "oemtilde", "oem4" => "oemopenbrackets", "oem5" => "oempipe",
            "oem6" => "oemclosebrackets", "oem7" => "oemquotes", "oem102" => "oembackslash",
            var k => k,
        };
        return string.Join('+', mods.Append(name));
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Export JSON des surcharges (profil de raccourcis partageable).</summary>
    public string ExportShortcutProfile() =>
        JsonSerializer.Serialize(_overrides.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value), Indented);

    /// <summary>Taille maximale d'un profil de raccourcis lu (au-delà : refus).</summary>
    public const int MaxProfileChars = 256 * 1024;

    /// <summary>Import d'un profil ; les commandes inconnues sont ignorées et listées dans le retour (voir <see cref="ImportProfile"/> pour le détail).</summary>
    public IReadOnlyList<string> ImportShortcutProfile(string json) => ImportProfile(json).Unknown;

    /// <summary>
    /// Import tolérant d'un profil (JSON « identifiant : raccourci », chaîne vide = retire le raccourci). Entrée non fiable : taille et profondeur bornées,
    /// commandes inconnues, valeurs non textuelles, raccourcis mal formés, réservés ou protégés (<see cref="ShortcutRules.Protected"/>) refusés, jamais d'exception
    /// hors JSON illisible (<see cref="JsonException"/>). Une entrée refusée ne libère jamais le raccourci actuel de sa commande ; un raccourci déjà tenu par une
    /// commande non modifiée (ou refusée) ou par une entrée précédente du profil est un conflit, non appliqué (point fixe : un conflit garde son raccourci actuel).
    /// </summary>
    public ShortcutImportResult ImportProfile(string json)
    {
        if (json == null || json.Length > MaxProfileChars) throw new JsonException("profil de raccourcis trop volumineux");
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("profil de raccourcis : objet JSON attendu");
        var unknown = new List<string>(); var invalid = new List<string>(); var protectedIds = new List<string>(); var conflicts = new List<string>();
        var entries = doc.RootElement.EnumerateObject().GroupBy(p => p.Name, StringComparer.Ordinal).Select(g => g.Last()).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        // 1. validation de chaque entrée, sans rien changer
        var candidates = new List<(string Id, string Value)>();
        foreach (var p in entries)
        {
            if (!_cmds.ContainsKey(p.Name)) { unknown.Add(p.Name.Length > 64 ? p.Name[..64] : p.Name); continue; }
            if (p.Value.ValueKind != JsonValueKind.String) { invalid.Add(p.Name); continue; }
            var text = p.Value.GetString() ?? "";
            string canon = "";
            if (text.Trim().Length > 0 && (!ShortcutRules.TryParse(text, out canon) || ShortcutRules.ReservedReason(canon, p.Name) != null)) { invalid.Add(p.Name); continue; }
            if (ShortcutRules.TouchesProtected(p.Name, canon, CanonicalOf(p.Name))) { protectedIds.Add(p.Name); continue; }
            candidates.Add((p.Name, canon));
        }
        // 2. conflits : les commandes hors candidats gardent leur raccourci actuel ; un candidat en conflit le garde aussi, d'où un nouveau passage
        List<(string Id, string Value)> accepted;
        while (true)
        {
            var ids = candidates.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            var taken = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var k in _cmds.Keys.Where(k => !ids.Contains(k)))
                if (Normalize(ShortcutOf(k)) is { } n) taken.TryAdd(n, k);
            foreach (var (key, owner) in ShortcutRules.ToolKeys)
                if (!ids.Contains(owner) && _cmds.ContainsKey(owner)) taken.TryAdd(Normalize(key)!, owner);
            accepted = new List<(string, string)>();
            var refused = new List<(string Id, string Value)>();
            foreach (var c in candidates)
            {
                if (c.Value.Length == 0) { accepted.Add(c); continue; }
                var norm = Normalize(c.Value)!;
                if (taken.ContainsKey(norm)) { refused.Add(c); continue; }
                taken[norm] = c.Id;
                accepted.Add(c);
            }
            if (refused.Count == 0) break;
            conflicts.AddRange(refused.Select(r => r.Id));
            candidates = candidates.Except(refused).ToList();
        }
        foreach (var (id, value) in accepted) _overrides[id] = value;
        Changed?.Invoke(this, EventArgs.Empty);
        conflicts.Sort(StringComparer.Ordinal);
        return new ShortcutImportResult(accepted.Select(a => a.Id).ToList(), unknown, invalid, conflicts) { Protected = protectedIds };
    }

    /// <summary>
    /// Recharge les redéfinitions enregistrées (fichier de préférences de l'utilisateur) : commandes inconnues et valeurs nulles ignorées, aucun contrôle de conflit
    /// (la redéfinition de l'utilisateur l'emporte déjà dans <see cref="CommandFor"/>), aucune notification.
    /// </summary>
    public void LoadOverrides(IEnumerable<KeyValuePair<string, string?>> saved)
    {
        foreach (var (id, sc) in saved)
            if (sc != null && _cmds.ContainsKey(id)) _overrides[id] = Normalize(sc) == null ? "" : sc.Trim();
    }

    // ---------- édition des raccourcis (éditeur des paramètres) ----------

    /// <summary>Raccourci d'origine de la commande, sans tenir compte des redéfinitions.</summary>
    public string? DefaultShortcutOf(string id) => _cmds.GetValueOrDefault(id)?.Def.DefaultShortcut;

    /// <summary>Vrai si la commande a une redéfinition (raccourci changé ou retiré).</summary>
    public bool IsCustomized(string id) => _overrides.ContainsKey(id);

    /// <summary>Rétablit le raccourci d'origine d'une commande.</summary>
    public void ResetShortcut(string id)
    {
        if (_overrides.Remove(id)) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Contrôle sans rien changer : saisie valide, touche non réservée, commande en conflit éventuelle. Raccourci vide = retrait, toujours accepté.</summary>
    public ShortcutCheck CheckShortcut(string id, string? shortcut)
    {
        if (!_cmds.ContainsKey(id)) throw new KeyNotFoundException(id);
        string? canon = null;
        if (!string.IsNullOrWhiteSpace(shortcut))
        {
            if (!ShortcutRules.TryParse(shortcut, out var c)) return new ShortcutCheck(ShortcutCheckStatus.Invalid, null, null);
            if (ShortcutRules.ReservedReason(c, id) != null) return new ShortcutCheck(ShortcutCheckStatus.Reserved, null, c);
            canon = c;
        }
        var norm = Normalize(canon);
        var conflict = norm == null ? null : _cmds.Keys.Where(k => k != id && Normalize(ShortcutOf(k)) == norm).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        // touche d'outil (R, M) : sans titulaire dans le registre, elle reste celle de la rotation / du miroir pendant la pose
        if (conflict == null && canon != null && ShortcutRules.ToolKeys.TryGetValue(canon, out var toolOwner) && toolOwner != id && _cmds.ContainsKey(toolOwner)) conflict = toolOwner;
        if (ShortcutRules.TouchesProtected(id, canon, CanonicalOf(id))) return new ShortcutCheck(ShortcutCheckStatus.Protected, conflict, canon);
        return new ShortcutCheck(conflict == null ? ShortcutCheckStatus.Ok : ShortcutCheckStatus.Conflict, conflict, canon);
    }

    /// <summary>
    /// Affecte un raccourci après contrôle. En cas de conflit : refusé, sauf <paramref name="replaceConflict"/> (la commande en conflit perd son raccourci).
    /// Raccourci protégé touché (<see cref="ShortcutCheckStatus.Protected"/>) : refusé, sauf confirmation explicite <paramref name="confirmProtected"/> (qui vaut aussi
    /// remplacement de la commande en conflit).
    /// Un raccourci égal à celui d'origine supprime la redéfinition.
    /// </summary>
    public ShortcutCheck Assign(string id, string? shortcut, bool replaceConflict = false, bool confirmProtected = false)
    {
        var check = CheckShortcut(id, shortcut);
        if (check.Status is ShortcutCheckStatus.Invalid or ShortcutCheckStatus.Reserved) return check;
        if (check.Status == ShortcutCheckStatus.Protected && !confirmProtected) return check;
        if (check.Conflict != null && !replaceConflict && !confirmProtected) return check with { Status = ShortcutCheckStatus.Conflict };
        if (check.Conflict != null) _overrides[check.Conflict] = "";
        if (check.Canonical == null) _overrides[id] = "";
        else if (Normalize(check.Canonical) == Normalize(DefaultShortcutOf(id))) _overrides.Remove(id);
        else _overrides[id] = check.Canonical;
        Changed?.Invoke(this, EventArgs.Empty);
        return check with { Status = ShortcutCheckStatus.Ok };
    }

    public IReadOnlyDictionary<string, string> Overrides => _overrides;

    // ---------- palette de commandes (Ctrl+Maj+P) ----------

    /// <summary>Recherche floue : tous les mots saisis doivent apparaître dans le titre, le menu ou l'identifiant.</summary>
    public IReadOnlyList<CommandDef> Search(string query, int max = 50, CultureInfo? culture = null)
    {
        var c = culture ?? Text.Current;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IEnumerable<CommandDef> src = _cmds.Values.Select(e => e.Def);
        if (words.Length > 0)
            src = src.Where(d => words.All(w => c.CompareInfo.IndexOf(Title(d.Id, c), w, CompareOptions.IgnoreCase) >= 0
                || d.Id.Contains(w, StringComparison.OrdinalIgnoreCase) || c.CompareInfo.IndexOf(MenuTitle(d.Menu, c), w, CompareOptions.IgnoreCase) >= 0));
        return src.OrderBy(d => words.Length > 0 && c.CompareInfo.IsPrefix(Title(d.Id, c), words[0], CompareOptions.IgnoreCase) ? 0 : 1)
                  .ThenBy(d => Title(d.Id, c), StringComparer.Create(c, false)).Take(max).ToList();
    }
}

public enum ShortcutCheckStatus { Ok, Invalid, Reserved, Conflict, Protected }

/// <summary>Résultat d'un contrôle de raccourci : état, commande en conflit, forme canonique du raccourci (nulle pour un retrait).</summary>
public sealed record ShortcutCheck(ShortcutCheckStatus Status, string? Conflict, string? Canonical);

/// <summary>Bilan d'un import de profil : identifiants appliqués, inconnus, mal formés ou réservés, refusés pour conflit, refusés car ils touchent un raccourci protégé.</summary>
public sealed record ShortcutImportResult(IReadOnlyList<string> Applied, IReadOnlyList<string> Unknown, IReadOnlyList<string> Invalid, IReadOnlyList<string> Conflicts)
{
    public IReadOnlyList<string> Protected { get; init; } = Array.Empty<string>();

    /// <summary>Entrées refusées hors conflit : inconnues, mal formées ou réservées, protégées.</summary>
    public IReadOnlyList<string> Refused => Unknown.Concat(Invalid).Concat(Protected).ToList();
}
