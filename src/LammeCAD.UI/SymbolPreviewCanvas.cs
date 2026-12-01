using System.ComponentModel;
using System.Windows;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Aperçu du symbole sélectionné dans la bibliothèque : même tracé Skia que le folio (<see cref="SceneRenderer.RenderSymbolPreview"/>), fond = papier du thème courant.</summary>
public sealed class SymbolPreviewCanvas : SKElement
{
    private MainViewModel? _vm;

    /// <summary>Vrai si un symbole est actuellement affiché (sinon seul le fond est peint).</summary>
    public bool HasSymbol => _vm?.Library.SelectedKey is { } k && _vm.Catalog.Find(k) != null;

    public void Bind(MainViewModel vm)
    {
        _vm = vm;
        vm.Library.PropertyChanged += OnLibraryChanged;
        vm.ThemeChanged += () => InvalidateVisual();
    }

    private void OnLibraryChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.SelectedKey)) InvalidateVisual();
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        if (_vm == null) { canvas.Clear(SkiaSharp.SKColors.Gray); return; }
        var theme = _vm.Options.Theme;
        if (_vm.Library.SelectedKey is { } key && _vm.Catalog.Find(key) is { } def)
            new SceneRenderer(_vm.Doc, _vm.Index).RenderSymbolPreview(canvas, e.Info.Width, e.Info.Height, def, theme);
        else canvas.Clear(theme.Paper);
    }
}
