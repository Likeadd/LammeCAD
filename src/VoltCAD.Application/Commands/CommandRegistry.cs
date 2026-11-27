using System.Globalization;
using System.Text.Json;
using VoltCAD.Application.Localization;

namespace VoltCAD.Application.Commands;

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

    /// <summary>Exécute la commande ; retourne faux si elle est inconnue ou non exécutable dans le contexte courant.</summary>
    public bool Execute(string id, object? parameter = null)
    {
        if (!_cmds.TryGetValue(id, out var e)) return false;
        Executing?.Invoke(id);
        if (!(e.Can?.Invoke(parameter) ?? true)) return false;
        e.Run(parameter);
        Executed?.Invoke(id);
        return true;
    }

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

    public static string? Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var parts = s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var key = parts[^1];
        var mods = parts[..^1].Select(m => m.ToLowerInvariant()).Distinct().OrderBy(m => m, StringComparer.Ordinal);
        // profils enregistrés sous les autres noms des touches de page (Key.Next, Key.Prior)
        var name = key.ToLowerInvariant() switch { "next" => "pagedown", "prior" => "pageup", var k => k };
        return string.Join('+', mods.Append(name));
    }

    /// <summary>Export JSON des surcharges (profil de raccourcis partageable).</summary>
    public string ExportShortcutProfile() =>
        JsonSerializer.Serialize(_overrides.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value), new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Import d'un profil ; les commandes inconnues sont ignorées et listées dans le retour.</summary>
    public IReadOnlyList<string> ImportShortcutProfile(string json)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        var unknown = new List<string>();
        foreach (var (id, sc) in map)
        {
            if (!_cmds.ContainsKey(id)) { unknown.Add(id); continue; }
            _overrides[id] = Normalize(sc) == null ? "" : sc.Trim();
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return unknown;
    }

    public IReadOnlyDictionary<string, string> Overrides => _overrides;

    // ---------- palette de commandes (Ctrl+Maj+P) ----------

    /// <summary>Recherche floue : tous les mots saisis doivent apparaître dans le titre, le menu ou l'identifiant.</summary>
    public IReadOnlyList<CommandDef> Search(string query, int max = 30, CultureInfo? culture = null)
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
