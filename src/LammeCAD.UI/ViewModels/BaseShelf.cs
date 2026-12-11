using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Blocks;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Macros;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Contenu affiché dans la fenêtre des bases.</summary>
public enum BaseContentKind { Symbols, Blocks, Macros }

/// <summary>Élément d'une base, lu sans décoder son dessin. <see cref="Key"/> : clé du symbole, ou nom du bloc ou de la macro.</summary>
public sealed record BaseItem(string Key, string Name, string Category, string Words);

/// <summary>
/// Un type de contenu d'une base (symboles, blocs ou macros) sous une forme commune : la fenêtre copie, compare et supprime de la même façon.
/// Les écritures rendent le motif d'un refus, ou nul. Sans <see cref="Save"/>, le contenu est en lecture seule.
/// </summary>
internal sealed class BaseShelf
{
    public required Func<IReadOnlyList<BaseItem>> List { get; init; }
    public required Func<string, object?> Load { get; init; }
    public Func<object, bool, string?>? Save { get; init; }
    public Func<string, string?>? Delete { get; init; }
    public Func<string, string, string?>? Rename { get; init; }
    public Func<string, (int Count, string? Error)>? Import { get; init; }
    public Func<string, string, string?>? ExportFile { get; init; }

    public static string ExtensionOf(BaseContentKind k) => k == BaseContentKind.Blocks ? BlockLibraryStore.Extension : MacroLibraryStore.Extension;

    /// <summary>Fragment dessiné d'un bloc ou d'une macro ; nul pour un symbole.</summary>
    public static ClipboardFragment? FragmentOf(object item) => item switch { Block b => b.Fragment, Macro m => m.Fragment, _ => null };

    /// <summary>Égalité du contenu ; le jeton de copie, propre à chaque lecture, ne compte pas.</summary>
    public static bool Same(object? a, object? b) => (a, b) switch
    {
        (Block x, Block y) => (x with { Fragment = x.Fragment with { Token = default } }).Equals(y with { Fragment = y.Fragment with { Token = default } }),
        (Macro x, Macro y) => (x with { Fragment = x.Fragment with { Token = default } }).Equals(y with { Fragment = y.Fragment with { Token = default } }),
        _ => Equals(a, b),
    };

    private static BaseItem Item(SymbolDefinition d) => new(d.Key, d.Name.Length > 0 ? d.Name : d.Key, d.Category, string.Join("\n", d.Keywords));
    private static BaseItem Item(MacroHeader h) => new(h.Name, h.Name, h.Category, h.Description);

    /// <summary>Symboles en lecture seule (base livrée, projet).</summary>
    public static BaseShelf Of(Func<IEnumerable<SymbolDefinition>> symbols) => new()
    {
        List = () => symbols().Select(Item).ToList(),
        Load = k => symbols().FirstOrDefault(d => string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase)),
    };

    public static BaseShelf Of(UserSymbolStore store, ISymbolCatalog shipped) => new()
    {
        List = () => store.List().Select(Item).ToList(),
        Load = k => store.List().FirstOrDefault(d => string.Equals(d.Key, k, StringComparison.OrdinalIgnoreCase)),
        Save = (d, overwrite) => store.Save((SymbolDefinition)d, overwrite),
        Delete = store.Delete,
        Import = path => store.Import(path, k => shipped.Find(k) != null) is var r && r.IsOk ? (r.Value!.Count, null) : (0, r.Error),
    };

    public static BaseShelf Of(BlockLibraryStore store) => new()
    {
        List = () => store.List().Select(e => new BaseItem(e.Header.Name, e.Header.Name, e.Header.Category, e.Header.Description)).ToList(),
        Load = k => store.Load(k).Value,
        Save = (b, overwrite) => store.Save((Block)b, overwrite),
        Delete = store.Delete,
        Rename = store.Rename,
        Import = path => store.Import(path) is var r && r.IsOk ? (1, null) : (0, r.Error),
        ExportFile = store.Export,
    };

    public static BaseShelf Of(MacroLibraryStore store) => new()
    {
        List = () => store.List().Select(Item).ToList(),
        Load = k => store.Load(k).Value,
        Save = (m, overwrite) => store.Save((Macro)m, overwrite),
        Delete = store.Delete,
        Rename = store.Rename,
        Import = path => store.Import(path) is var r && r.IsOk ? (1, null) : (0, r.Error),
        ExportFile = store.Export,
    };

    public static BaseShelf Of(ProjectMacroService project) => new() { List = () => project.List().Select(Item).ToList(), Load = k => project.Load(k).Value };

    public static BaseShelf Starters { get; } = new() { List = () => StarterMacros.All.Select(m => Item(m.Header)).ToList(), Load = StarterMacros.Find };

    public static BaseShelf Empty { get; } = new() { List = () => Array.Empty<BaseItem>(), Load = _ => null };

    /// <summary>Vignette d'un symbole, d'un bloc ou d'une macro ; nulle si l'élément ne peut pas être dessiné.</summary>
    public static ImageSource? Draw(object? item, MainViewModel main)
    {
        if (item is SymbolDefinition d) return main.SymbolThumbnail(d);
        try
        {
            var png = item switch
            {
                Block b => FragmentPreview.RenderPng(b.Fragment, main.Catalog, 120, 120, main.Options.Theme),
                Macro m => FragmentPreview.RenderMacroPng(m, main.Catalog, 120, 120, main.Options.Theme),
                _ => null,
            };
            if (png == null) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or NotSupportedException) { return null; }
    }
}
