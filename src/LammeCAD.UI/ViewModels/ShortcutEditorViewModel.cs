using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de l'éditeur : une commande du registre et son raccourci effectif.</summary>
public sealed class ShortcutRow : ObservableObject
{
    private string _shortcut = "";
    private bool _customized;

    public ShortcutRow(string id, string title, string menu) { Id = id; Title = title; Menu = menu; }

    public string Id { get; }
    public string Title { get; }
    public string Menu { get; }
    public string Shortcut { get => _shortcut; internal set { if (SetProperty(ref _shortcut, value)) OnPropertyChanged(nameof(Display)); } }
    public bool IsCustomized { get => _customized; internal set => SetProperty(ref _customized, value); }
    public string Display => _shortcut.Length == 0 ? Text.Get("keys.none") : LammeCAD.Application.Commands.ShortcutRules.Display(_shortcut);
}

/// <summary>
/// Décision en attente : le raccourci demandé appartient déjà à une autre commande (<paramref name="OtherId"/>), ou le changement touche un raccourci universel
/// protégé (<paramref name="Protected"/> : Ctrl+C, Ctrl+V…, confirmation explicite). <paramref name="Shortcut"/> vide = retrait.
/// </summary>
public sealed record PendingConflict(string CommandId, string Shortcut, string? OtherId, bool Protected = false);

/// <summary>
/// Éditeur de raccourcis (P19/c) : liste recherchable de toutes les commandes, capture d'une touche, détection de conflit (remplacer ou annuler), rétablissement d'un
/// raccourci ou de tous, import/export JSON du profil. Écrit dans le registre, qui enregistre les redéfinitions dans les préférences de l'utilisateur.
/// </summary>
public sealed class ShortcutEditorViewModel : ObservableObject
{
    private readonly CommandRegistry _registry;
    private readonly List<ShortcutRow> _rows;
    private string _search = "";
    private string _status = "";
    private PendingConflict? _pending;

    public ShortcutEditorViewModel(CommandRegistry registry)
    {
        _registry = registry;
        _rows = registry.All.Select(d => new ShortcutRow(d.Id, registry.Title(d.Id), registry.MenuTitle(d.Menu))).ToList();
        Refresh();
    }

    /// <summary>Toutes les commandes, triées par menu puis titre.</summary>
    public IReadOnlyList<ShortcutRow> Rows => _rows;

    /// <summary>Texte de recherche : tous les mots doivent figurer dans le titre, le menu, l'identifiant ou le raccourci (casse et accents ignorés).</summary>
    public string Search { get => _search; set { if (SetProperty(ref _search, value ?? "")) OnPropertyChanged(nameof(Filtered)); } }

    public IReadOnlyList<ShortcutRow> Filtered
    {
        get
        {
            var words = _search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length == 0) return _rows;
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            return _rows.Where(r => words.All(w => cmp.IndexOf(r.Title, w, o) >= 0 || cmp.IndexOf(r.Menu, w, o) >= 0 || cmp.IndexOf(r.Id, w, o) >= 0 || cmp.IndexOf(r.Shortcut, w, o) >= 0)).ToList();
        }
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Conflit à trancher par <see cref="ConfirmReplace"/> ou <see cref="CancelPending"/>.</summary>
    public PendingConflict? Pending { get => _pending; private set { if (SetProperty(ref _pending, value)) OnPropertyChanged(nameof(HasPending)); } }
    public bool HasPending => _pending != null;

    public ShortcutRow? Find(string id) => _rows.FirstOrDefault(r => r.Id == id);

    /// <summary>Relit le registre (changement fait ailleurs : import, menu, autre éditeur).</summary>
    public void Refresh()
    {
        foreach (var r in _rows) { r.Shortcut = _registry.ShortcutOf(r.Id) ?? ""; r.IsCustomized = _registry.IsCustomized(r.Id); }
        OnPropertyChanged(nameof(Filtered));
    }

    private string TitleOf(string id) => _registry.Title(id);

    /// <summary>Touche capturée pour une commande ; renvoie vrai si elle est affectée, faux sinon (message dans <see cref="Status"/>, conflit dans <see cref="Pending"/>).</summary>
    public bool Capture(string id, string? gesture)
    {
        Pending = null;
        if (_registry.Find(id) == null) return false;
        var check = _registry.Assign(id, gesture);
        switch (check.Status)
        {
            case ShortcutCheckStatus.Ok:
                Status = string.IsNullOrWhiteSpace(gesture) ? Text.Format("keys.cleared", TitleOf(id)) : Text.Format("keys.assigned", TitleOf(id), check.Canonical);
                Refresh();
                return true;
            case ShortcutCheckStatus.Conflict:
                Pending = new PendingConflict(id, check.Canonical!, check.Conflict!);
                Status = Text.Format("keys.conflict", check.Canonical, TitleOf(check.Conflict!));
                return false;
            case ShortcutCheckStatus.Protected:
                Pending = new PendingConflict(id, check.Canonical ?? "", check.Conflict, Protected: true);
                Status = Text.Format("keys.protected", TitleOf(id), check.Canonical ?? Text.Get("keys.none"));
                return false;
            case ShortcutCheckStatus.Reserved:
                Status = Text.Format("keys.reserved", check.Canonical);
                return false;
            default:
                Status = Text.Get("keys.invalid");
                return false;
        }
    }

    /// <summary>Retire le raccourci de la commande.</summary>
    public void Clear(string id) => Capture(id, null);

    /// <summary>Le raccourci passe à la commande demandée ; l'autre commande n'en a plus.</summary>
    public bool ConfirmReplace()
    {
        if (_pending is not { } p) return false;
        Pending = null;
        var check = _registry.Assign(p.CommandId, p.Shortcut.Length == 0 ? null : p.Shortcut, replaceConflict: true, confirmProtected: p.Protected);
        Refresh();
        if (check.Status != ShortcutCheckStatus.Ok) { Status = Text.Get("keys.invalid"); return false; }
        Status = p.OtherId != null ? Text.Format("keys.replaced", p.Shortcut, TitleOf(p.CommandId), TitleOf(p.OtherId))
            : p.Shortcut.Length == 0 ? Text.Format("keys.cleared", TitleOf(p.CommandId)) : Text.Format("keys.assigned", TitleOf(p.CommandId), p.Shortcut);
        return true;
    }

    public void CancelPending()
    {
        Pending = null;
        Status = "";
    }

    public void Reset(string id)
    {
        Pending = null;
        _registry.ResetShortcut(id);
        Refresh();
        Status = Text.Format("keys.reset", TitleOf(id));
    }

    public void ResetAll()
    {
        Pending = null;
        _registry.ResetShortcuts();
        Refresh();
        Status = Text.Get("keys.resetall");
    }

    public string Export() => _registry.ExportShortcutProfile();

    /// <summary>Bilan d'import : nombres, puis les commandes refusées et celles en conflit (dix au plus par liste).</summary>
    public static string ImportSummary(ShortcutImportResult r)
    {
        var text = Text.Format("keys.imported", r.Applied.Count, r.Refused.Count, r.Conflicts.Count);
        static string List(IReadOnlyList<string> ids) => string.Join(", ", ids.Take(10)) + (ids.Count > 10 ? "…" : "");
        if (r.Refused.Count > 0) text += " " + Text.Format("keys.imported.refused", List(r.Refused));
        if (r.Conflicts.Count > 0) text += " " + Text.Format("keys.imported.conflicts", List(r.Conflicts));
        return text;
    }

    /// <summary>Import d'un profil JSON (entrée non fiable) ; le bilan est dans <see cref="Status"/>. Faux si le texte n'est pas un profil.</summary>
    public bool Import(string? json)
    {
        Pending = null;
        try
        {
            var r = _registry.ImportProfile(json ?? "");
            Refresh();
            Status = ImportSummary(r);
            return true;
        }
        catch (JsonException)
        {
            Status = Text.Get("keys.import.bad");
            return false;
        }
    }
}
