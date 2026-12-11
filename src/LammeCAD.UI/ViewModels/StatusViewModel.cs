using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Barre d'état (spec 18 § 4) : position (mm, 2 décimales), zoom, échelle d'implantation, pas et affichage de la grille, accrochage, calque courant,
/// outil, sélection. Lecture seule : les bascules passent par <c>view.grid.toggle</c> et <c>view.snap.toggle</c>.
/// </summary>
public sealed class StatusViewModel : ObservableObject
{
    private const string None = "—";

    private readonly MainViewModel _main;
    private FolioViewModel? _folio;
    private Point2? _cursor;

    public StatusViewModel(MainViewModel main)
    {
        _main = main;
        main.PropertyChanged += OnMainChanged;
        main.Registry.Executed += _ => Refresh();
        Attach();
    }

    public string CursorText => _cursor is { } p
        ? string.Format(Text.Current, Text.Get("shell.status.cursor"), p.X.ToString("0.00", CultureInfo.InvariantCulture), p.Y.ToString("0.00", CultureInfo.InvariantCulture))
        : Text.Format("shell.status.cursor", None, None);

    public string ZoomText => Text.Format("shell.status.zoom",
        _folio == null ? None : Math.Round(_folio.ZoomPercent).ToString("0", CultureInfo.InvariantCulture) + " %");

    /// <summary>« 1:n » quand le folio porte des vues d'implantation de même échelle, sinon « — ».</summary>
    public string ScaleText
    {
        get
        {
            var scales = _folio == null ? new List<int>() : _main.Doc.EntitiesOf(_folio.FolioId).OfType<LayoutView>().Select(v => v.ScaleDenominator).Distinct().ToList();
            return Text.Format("shell.status.scale", scales.Count == 1 ? "1:" + scales[0].ToString(CultureInfo.InvariantCulture) : None);
        }
    }

    public string GridStepText => Text.Format("shell.status.gridstep",
        _folio != null && _main.Doc.Get<Folio>(_folio.FolioId) is { } f ? f.GridSpacing.ToString("0.##", CultureInfo.InvariantCulture) + " mm" : None);

    public string GridText => Text.Get(_main.Options.ShowGrid ? "shell.status.grid.on" : "shell.status.grid.off");
    public string SnapText => Text.Get(_main.Snapper.GridEnabled ? "shell.status.snap.on" : "shell.status.snap.off");
    public string LayerText => Text.Format("shell.status.layer", _main.CurrentLayers.Current);
    /// <summary>Variante affichée et exportée ; le bouton n'existe que dans un projet à variantes.</summary>
    public bool HasVariants => _main.Doc != null && LammeCAD.Application.Variants.VariantTable.Of(_main.Doc.Info).Variants.Count > 0;
    public string VariantText => Text.Format("variant.status",
        _main.Doc == null ? None : LammeCAD.Application.Variants.VariantTable.Of(_main.Doc.Info).Active?.Name ?? Text.Get("variant.all"));
    public string ToolText => Text.Format("mainwindowui.028", _folio?.ToolName ?? None);
    public string SelectionText => _main.SelectionText;

    /// <summary>Position du pointeur sur le folio actif, en mm ; ignorée pour un autre folio.</summary>
    public void SetCursor(FolioViewModel folio, Point2 world)
    {
        if (!ReferenceEquals(folio, _folio)) return;
        _cursor = world;
        OnPropertyChanged(nameof(CursorText));
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.ActiveFolio): Attach(); Refresh(); break;
            case nameof(MainViewModel.Title):             // levé à chaque changement du document
            case nameof(MainViewModel.SelectionText):
            case nameof(MainViewModel.SnapStatusText): Refresh(); break;
        }
    }

    private void Attach()
    {
        if (ReferenceEquals(_folio, _main.ActiveFolio)) return;
        if (_folio != null)
        {
            _folio.PropertyChanged -= OnFolioChanged;
            _folio.Camera.Changed -= OnCameraChanged;
        }
        _folio = _main.ActiveFolio;
        _cursor = null;
        if (_folio != null)
        {
            _folio.PropertyChanged += OnFolioChanged;
            _folio.Camera.Changed += OnCameraChanged;
        }
    }

    private void OnFolioChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FolioViewModel.ToolName)) OnPropertyChanged(nameof(ToolText));
    }

    private void OnCameraChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(ZoomText));

    /// <summary>Toutes les valeurs sont recalculées à la lecture : une notification globale suffit.</summary>
    private void Refresh()
    {
        if (_main.Doc != null) OnPropertyChanged(string.Empty);
    }
}
