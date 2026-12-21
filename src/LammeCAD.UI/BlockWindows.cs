using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Blocks;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Aperçu d'un bloc : tracé Skia du folio (même moteur que l'écran) dans un projet temporaire, jamais le projet courant (<see cref="FragmentPreview"/>).</summary>
public static class BlockPreview
{
    /// <summary>PNG de l'aperçu (fond = papier du thème) ; le bloc est cadré dans <paramref name="widthPx"/> × <paramref name="heightPx"/>.</summary>
    public static byte[] RenderPng(Block block, ISymbolCatalog catalog, int widthPx, int heightPx, Theme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        return FragmentPreview.RenderPng(block.Fragment, catalog, widthPx, heightPx, theme, block.Header.Name);
    }
}

/// <summary>Ouverture de la fenêtre de la bibliothèque de blocs.</summary>
public static class BlockWindows
{
    private static BlockLibraryWindow? _open;

    public static void Show(MainViewModel vm, bool insertMode)
    {
        if (_open is { IsLoaded: true }) _open.Close();
        _open = new BlockLibraryWindow(vm, insertMode);
        _open.Show();
    }
}

/// <summary>
/// Bibliothèque de blocs : liste, aperçu Skia, insertion (outil de collage), renommage, suppression, import, export. Aucune logique propre :
/// chaque bouton exécute les commandes <c>block.insert</c> / <c>block.library</c> (mêmes règles que par le menu).
/// </summary>
public sealed class BlockLibraryWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ListBox _list = new() { MinWidth = 220 };
    private readonly Image _image = new() { Stretch = Stretch.Uniform, Width = 360, Height = 260 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) };
    private IReadOnlyList<(SymbolBase Base, BlockEntry Entry)> _entries = Array.Empty<(SymbolBase, BlockEntry)>();

    public BlockLibraryWindow(MainViewModel vm, bool insertMode)
    {
        _vm = vm;
        Title = Text.Get("cmd.block.library");
        Width = 700; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        GridKit.Named(_list, Text.Get("cmd.block.library"));
        _list.SelectionChanged += (_, _) => ShowSelected();

        var insert = GridKit.Btn(Text.Get("cmd.block.insert"), () =>
        {
            if (Selected() is { } n) { Close(); _vm.Registry.Execute("block.insert", new BlockInsertArgs(n)); }
        });
        if (insertMode) insert.IsDefault = true;
        var bar = new WrapPanel
        {
            Children =
            {
                insert,
                GridKit.Btn(Text.Get("p14.l4c.window.rename"), () => Act(BlockLibraryAction.Rename)),
                GridKit.Btn(Text.Get("p14.l4c.window.delete"), () => Act(BlockLibraryAction.Delete)),
                GridKit.Btn(Text.Get("p14.l4c.window.import"), () => Act(BlockLibraryAction.Import, needsSelection: false)),
                GridKit.Btn(Text.Get("p14.l4c.window.export"), () => Act(BlockLibraryAction.Export)),
            },
        };
        var right = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom); DockPanel.SetDock(_info, Dock.Bottom);
        right.Children.Add(bar); right.Children.Add(_info); right.Children.Add(_image);
        var grid = new Grid { Margin = new Thickness(8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(_list); grid.Children.Add(right);
        Content = grid;
        Reload(null);
    }

    private string? Selected() => _list.SelectedIndex >= 0 && _list.SelectedIndex < _entries.Count ? _entries[_list.SelectedIndex].Entry.Header.Name : null;

    private void Act(BlockLibraryAction action, bool needsSelection = true)
    {
        var name = Selected();
        if (needsSelection && name == null) return;
        _vm.Registry.Execute("block.library", new BlockLibraryArgs(action, name ?? ""));
        Reload(null);
    }

    private void Reload(string? keep)
    {
        _entries = _vm.BlockEntries().OrderBy(e => e.Entry.Header.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        bool names = _vm.ShowBaseNames;
        _list.ItemsSource = _entries.Select(e => e.Entry.Header.Name + (e.Entry.Header.Category.Length > 0 ? $"  ({e.Entry.Header.Category})" : "") + (names ? " — " + e.Base.Name : "")).ToList();
        if (keep != null) _list.SelectedIndex = _entries.ToList().FindIndex(e => e.Entry.Header.Name == keep);
        if (_list.SelectedIndex < 0 && _entries.Count > 0) _list.SelectedIndex = 0;
        if (_entries.Count == 0) { _image.Source = null; _info.Text = Text.Get("p14.l4c.window.empty"); }
    }

    private void ShowSelected()
    {
        _image.Source = null;
        if (Selected() is not { } name) return;
        var r = _vm.BlocksOf(_entries[_list.SelectedIndex].Base).Load(name);
        if (!r.IsOk) { _info.Text = r.Error; return; }
        var b = r.Value!;
        _info.Text = Text.Format("p14.l4c.window.info", b.Header.Description, b.Fragment.Items.Count, b.Header.CreatedUtc.ToLocalTime().ToString("g"));
        try
        {
            var png = BlockPreview.RenderPng(b, _vm.Catalog, 360, 260, _vm.Options.Theme);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.EndInit();
            bmp.Freeze();
            _image.Source = bmp;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or NotSupportedException)
        {
            _info.Text += Environment.NewLine + Text.Get("p14.l4c.window.nopreview");
        }
    }
}
