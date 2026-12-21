using LammeCAD.Application.Commands;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.UI.ViewModels;

/// <summary>Où se trouve le focus clavier de la fenêtre principale, pour l'acheminement des raccourcis (P19/c).</summary>
public enum KeyFocus
{
    /// <summary>Le canevas d'un folio.</summary>
    Canvas,
    /// <summary>Autre contrôle sans saisie (barres, panneaux, fenêtre).</summary>
    Other,
    /// <summary>Champ de texte, éditeur riche ou mot de passe : seuls les raccourcis à Ctrl (hors Ctrl+A/C/V/X/Y/Z et Ctrl+1…9) restent actifs.</summary>
    TextInput,
    /// <summary>Liste, arbre, grille, liste déroulante : les touches nues y servent à la navigation et à la recherche par frappe.</summary>
    ItemList,
}

/// <summary>Raccourcis de dessin rapide (P19/c) : touches d'outils, répétition, derniers symboles, ortho, zoom sélection ; acheminement des touches de la fenêtre.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Nombre de symboles récents accessibles par Ctrl+1 … Ctrl+9.</summary>
    public const int QuickSymbolSlots = 9;

    private string? _lastRepeatable;
    private bool _ortho;

    /// <summary>
    /// Liste blanche de « Répéter la dernière commande » (revue P19 I6) : outils de dessin et d'insertion, symboles récents, duplication — des commandes non
    /// destructives et annulables. Jamais une suppression, le catalogue, le repérage global, un fichier ou un réglage.
    /// </summary>
    internal static bool IsRepeatable(string id) =>
        (id.StartsWith("draw.", StringComparison.Ordinal) && id != "draw.select")
        || id is "symbol.insert" or "symbol.last" or "edit.duplicate"
        || id.StartsWith("symbol.recent.", StringComparison.Ordinal);

    /// <summary>Dernière commande répétable exécutée (nulle au démarrage).</summary>
    public string? LastRepeatableCommand => _lastRepeatable;

    /// <summary>Mode orthogonal : les outils Ligne et Polyligne contraignent leurs segments aux axes sans toucher Maj (les fils sont toujours orthogonaux).</summary>
    public bool OrthoMode
    {
        get => _ortho;
        set
        {
            if (_ortho == value) return;
            _ortho = value;
            StorePref(PrefKeys.Ortho, value);
            OnPropertyChanged();
        }
    }

    private void RegisterKeyCommands()
    {
        const string E = "Édition", V = "Affichage", I = "Insertion";
        Reg("edit.repeat", "Répéter la dernière commande", E, "F-02", "Enter", _ => RepeatLast(), _ => CanRepeat());
        Reg("symbol.last", "Insérer le dernier symbole", I, "F-03", "Shift+S", _ => InsertRecentSymbol(0), _ => HasFolio(null));
        Reg("view.ortho.toggle", "Mode orthogonal", V, "F-02", "F8", _ => OrthoMode = !OrthoMode);
        Reg("view.zoom.selection", "Zoom sur la sélection", V, "F-02", "Z", _ => ZoomSelection(), HasFolio);
        // Ctrl+1 … Ctrl+9 : le n-ième symbole récent (toute commande du registre reste dans les menus)
        for (int n = 1; n <= QuickSymbolSlots; n++)
        {
            int slot = n - 1;
            Reg($"symbol.recent.{n}", $"Insérer le symbole récent n°{n}", I, "F-03", $"Ctrl+{n}", _ => InsertRecentSymbol(slot), _ => HasFolio(null));
        }
        // 1 … 9 : le n-ième symbole favori de la bibliothèque (ordre des favoris)
        for (int n = 1; n <= QuickSymbolSlots; n++)
        {
            int slot = n - 1;
            Reg($"symbol.favorite.{n}", $"Insérer le symbole favori n°{n}", I, "F-03", $"{n}", _ => InsertFavoriteSymbol(slot), _ => HasFolio(null));
        }
        Registry.Executed += NoteExecuted;
    }

    private void NoteExecuted(string id)
    {
        if (!IsRepeatable(id)) return;
        _lastRepeatable = id;
    }

    private bool CanRepeat() =>
        ActiveFolio is { Tool: SelectTool, Selection.Count: 0 } && _lastRepeatable != null && Registry.Find(_lastRepeatable) != null && Registry.CanExecute(_lastRepeatable);

    /// <summary>Ré-exécute la dernière commande répétable ; un outil de symbole reprend le DERNIER symbole posé (pas la boîte de recherche).</summary>
    private void RepeatLast()
    {
        var id = _lastRepeatable!;
        if (id is "symbol.insert" or "symbol.last" || id.StartsWith("symbol.recent.", StringComparison.Ordinal)) { InsertRecentSymbol(0); return; }
        Registry.Execute(id);
    }

    /// <summary>Pose l'outil d'insertion sur le n-ième symbole récent (0 = le dernier) ; sans récent, ouvre la recherche de symbole.</summary>
    private void InsertRecentSymbol(int index)
    {
        var recent = Library.Recent;
        if (index < recent.Count && Catalog.Find(recent[index]) != null) { SetTool("symbol.insert", recent[index]); return; }
        if (index == 0) { InsertSymbol(null); return; }
        Log(LammeCAD.Application.Localization.Text.Format("keys.recent.none", index + 1));
    }

    /// <summary>Pose l'outil d'insertion sur le n-ième favori de la bibliothèque ; sans favori à ce rang, un message l'explique.</summary>
    private void InsertFavoriteSymbol(int index)
    {
        var fav = Library.Favorites;
        if (index < fav.Count && Catalog.Find(fav[index]) != null) { SetTool("symbol.insert", fav[index]); return; }
        Log(LammeCAD.Application.Localization.Text.Format("keys.favorite.none", index + 1));
    }

    /// <summary>« Symbole » sans clé : recherche au curseur si l'interface la fournit, sinon bibliothèque.</summary>
    private void InsertSymbolSearch()
    {
        if (!Ui.ShowSymbolSearch(this)) ShowLibraryRequested?.Invoke();
    }

    /// <summary>Pose l'outil d'insertion sur le symbole choisi (recherche rapide). Faux si la clé est inconnue ou si aucun folio n'est actif.</summary>
    public bool StartSymbolInsertion(string key)
    {
        if (ActiveFolio == null || Catalog.Find(key) == null) return false;
        SetTool("symbol.insert", key);
        return true;
    }

    private void ZoomSelection()
    {
        var f = ActiveFolio!;
        if (f.Selection.Count == 0) { f.ZoomExtents(); return; }
        Rect2? union = null;
        foreach (var id in f.Selection.Ids)
        {
            var b = Index.BoundsOf(id);
            if (b.IsEmpty) continue;
            union = union is { } u ? u.Union(b) : b;
        }
        if (union is { } r) f.ZoomToBounds(r); else f.ZoomExtents();
    }

    /// <summary>
    /// Acheminement d'une touche de la fenêtre principale (forme de <c>Gestures.From</c>). Vrai si elle est consommée.
    /// Champ de texte : seuls les raccourcis à Ctrl passent (comme avant), sauf Ctrl+A/C/V/X/Y/Z (édition du champ) et Ctrl+1…9 ;
    /// liste ou arbre : les touches nues et Entrée sont laissées au contrôle. Échap vise d'abord l'outil courant ; une commande non exécutable laisse la touche aux outils (Entrée).
    /// </summary>
    public bool HandleKey(string gesture, KeyFocus focus)
    {
        var parts = gesture.Split('+');
        bool ctrl = parts.Contains("Ctrl"), noMods = parts.Length == 1;
        if (focus == KeyFocus.TextInput && !(ctrl && parts[^1] is not ("A" or "C" or "V" or "X" or "Y" or "Z" or "1" or "2" or "3" or "4" or "5" or "6" or "7" or "8" or "9"))) return false;
        // Entrée dans une liste ou un arbre : validation de l'élément (insertion depuis la bibliothèque…), jamais « Répéter la dernière commande »
        if (focus == KeyFocus.ItemList && gesture == "Enter") return false;
        if (gesture == "Escape" && HandleToolKey(gesture)) return true;
        var id = Registry.CommandFor(gesture);
        if (id != null)
        {
            if (gesture == "Alt+F4") return false;
            if (focus == KeyFocus.ItemList && ShortcutRules.IsBare(gesture)) return false;
            if (Registry.Execute(id)) return true;
        }
        return noMods && focus != KeyFocus.ItemList && HandleToolKey(gesture);
    }
}
