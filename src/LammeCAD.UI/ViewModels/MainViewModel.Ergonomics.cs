using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Ergonomie du canevas : historique de vue (Alt+← / Alt+→), mini-carte, menu du clic droit selon l'objet visé, aide-mémoire des raccourcis au premier
/// lancement. État de vue et préférences seulement : aucune transaction.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Préférences de cette partie (hors <see cref="PrefKeys"/> : propres à l'interface, jamais exportées dans un projet).</summary>
    public const string MiniMapPref = "view.minimap", ShortcutSheetSeenPref = "help.shortcuts.seen";

    /// <summary>Marqueur, dans <see cref="ContextCommands"/>, du sous-menu des symboles récents.</summary>
    public const string RecentSymbolsMarker = "@recent.symbols";

    private bool? _miniMap;

    /// <summary>Mini-carte affichée en bas à droite du canevas (préférence, vraie par défaut).</summary>
    public bool MiniMapVisible
    {
        get => _miniMap ??= UiPrefs.PrefBool(MiniMapPref, true);
        set
        {
            if (MiniMapVisible == value) return;
            _miniMap = value;
            StorePref(MiniMapPref, value);
            OnPropertyChanged();
        }
    }

    private void RegisterErgonomicCommands()
    {
        const string V = "Affichage", W = "Fenêtre";
        Reg("view.back", "Vue précédente", V, "F-02", "Alt+Left", _ => ActiveFolio!.ViewBack(), _ => ActiveFolio?.CanViewBack == true);
        Reg("view.forward", "Vue suivante", V, "F-02", "Alt+Right", _ => ActiveFolio!.ViewForward(), _ => ActiveFolio?.CanViewForward == true);
        Reg("view.minimap.toggle", "Mini-carte", V, "F-02", "Ctrl+M", _ => MiniMapVisible = !MiniMapVisible);
        Reg("window.canvas.menu", "Menu contextuel du canevas", W, "F-02", "Shift+F10", _ => CanvasMenuRequested?.Invoke(), HasFolio);
    }

    /// <summary>Demande d'ouverture du menu contextuel au clavier (Maj+F10) : le canevas actif l'ouvre au centre de la vue.</summary>
    public event Action? CanvasMenuRequested;

    /// <summary>
    /// Commandes du menu du clic droit, dans l'ordre (« - » : séparateur, <see cref="RecentSymbolsMarker"/> : sous-menu des symboles récents).
    /// <paramref name="hit"/> : entité sous le pointeur (nulle : emplacement vide). Seules les commandes connues du registre sont rendues.
    /// </summary>
    public IReadOnlyList<string> ContextCommands(FolioViewModel folio, EntityId? hit)
    {
        string[] items;
        if (folio.Tool is not SelectTool)
            items = new[] { "draw.select", "-", "edit.rotate", "edit.rotate.ccw", "edit.mirror", "-", "view.zoom.fit", "view.back" };
        else if (hit is { } id && Doc.Get<Entity>(id) is { } e)
            items = e switch
            {
                SymbolInstance => new[]
                {
                    "component.edit.properties", "component.article.choose", "variant.article", "variant.assign", "component.tag.assign", "component.rename", "window.goto.related", "component.link.set", "component.link.open", "component.datasheet.open", "-",
                    "edit.rotate", "edit.rotate.ccw", "edit.mirror", "symbol.replace", "symbol.edit.drawing", "-",
                    "edit.cut", "edit.copy", "edit.duplicate", "edit.repeat.array", "edit.delete", "-", "view.zoom.selection",
                },
                Wire => new[]
                {
                    "wire.number.manual", "wire.color.assign", "wire.break", "wire.trace", "wire.length.calc", "variant.assign", "-",
                    "edit.copy", "edit.delete", "-", "view.zoom.selection",
                },
                LayoutItem => new[]
                {
                    "layout.item.rotate", "layout.item.mount", "layout.handle.add", "layout.item.sheet", "-",
                    "layout.pebar.add", "layout.handle.align", "layout.check", "-", "layout.item.delete", "-", "view.zoom.selection",
                },
                _ => new[] { "edit.rotate", "edit.mirror", "variant.assign", "-", "edit.cut", "edit.copy", "edit.duplicate", "edit.repeat.array", "edit.delete", "-", "view.zoom.selection" },
            };
        else
            items = new[]
            {
                "edit.paste", "edit.paste.in.place", "edit.repeat", "-",
                "symbol.last", RecentSymbolsMarker, "symbol.insert", "draw.wire", "-",
                "view.zoom.fit", "view.back", "view.forward", "view.grid.toggle", "view.minimap.toggle", "-",
                "folio.properties", "window.folio.explorer",
            };
        if (hit is { } sym && folio.Tool is SelectTool && TerminalSvc.IsTerminalSymbol(sym))
            items = new[] { "terminal.designate", "terminal.strip.rename", "cable.terminals.connect", "-" }.Concat(items).ToArray();
        var list = items.Where(i => i == "-" || i == RecentSymbolsMarker || Registry.Find(i) != null).ToList();
        // pas de séparateur en tête, en fin ni en double
        var clean = new List<string>();
        foreach (var i in list)
            if (i != "-" || (clean.Count > 0 && clean[^1] != "-")) clean.Add(i);
        while (clean.Count > 0 && clean[^1] == "-") clean.RemoveAt(clean.Count - 1);
        return clean;
    }

    /// <summary>Symboles récents (au plus <see cref="QuickSymbolSlots"/>) : commande à exécuter et nom affiché.</summary>
    public IReadOnlyList<(string CommandId, string Name)> RecentSymbolEntries() =>
        Library.Recent.Take(QuickSymbolSlots)
            .Select((key, i) => (Id: $"symbol.recent.{i + 1}", Def: Catalog.Find(key)))
            .Where(x => x.Def != null)
            .Select(x => (x.Id, string.IsNullOrWhiteSpace(x.Def!.Name) ? x.Def.Key : x.Def.Name))
            .ToList();

    /// <summary>Vrai au premier lancement : l'aide-mémoire des raccourcis n'a encore jamais été montré. L'appel le marque comme vu.</summary>
    public bool TakeFirstRunShortcutSheet()
    {
        if (UiPrefs.PrefBool(ShortcutSheetSeenPref, false)) return false;
        StorePref(ShortcutSheetSeenPref, true);
        return true;
    }
}
