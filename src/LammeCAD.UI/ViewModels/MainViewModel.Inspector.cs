using LammeCAD.Application.Documents;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Inspecteur et bibliothèque visuelle (spec 18 § 6, L7-e). Aucune commande nouvelle ; favoris et historique restent hors document.</summary>
public sealed partial class MainViewModel
{
    private ProjectDocument? _insertWatch;

    partial void RegisterInspectorCommands()
    {
        var cache = new SymbolThumbnailCache((def, theme, size) => SymbolThumbnailCache.Render(new SceneRenderer(Doc, Index), def, theme, size));
        Library.Attach(new LibraryPrefsStore(_opt.SettingsDirectory), cache, Thumbnail, Log);
        ThemeChanged += Library.InvalidateThumbnails;
        // le crochet précède le premier document : le suivi s'attache à la première notification du titre, puis à chaque nouveau document
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Title)) WatchInsertions(); };
    }

    /// <summary>Rapport pixels / DIP de la fenêtre, posé par le panneau bibliothèque.</summary>
    internal double ThumbnailDpi
    {
        get => _thumbnailDpi;
        set
        {
            if (value <= 0 || value == _thumbnailDpi) return;
            _thumbnailDpi = value;
            Library.InvalidateThumbnails();
        }
    }
    private double _thumbnailDpi = 1;

    private System.Windows.Media.ImageSource? Thumbnail(SymbolDefinition def) => Library.Thumbnails?.Get(def, Options.Theme, _thumbnailDpi);

    private void WatchInsertions()
    {
        if (ReferenceEquals(_insertWatch, Doc)) return;
        if (_insertWatch != null) _insertWatch.Changed -= RecordInsertions;
        _insertWatch = Doc;
        _insertWatch.Changed += RecordInsertions;
    }

    /// <summary>« Inséré » = ajouté par l'outil d'insertion (clic ou dépôt) ; un collage, une annulation ou un chargement ne comptent pas.</summary>
    private void RecordInsertions(object? sender, DocumentChangedEventArgs e)
    {
        if (e.Kind != ChangeKind.Commit || ActiveFolio?.Tool is not InsertSymbolTool tool) return;
        if (e.Effective.Changes.Any(c => c.Before == null && c.After is SymbolInstance s && s.SymbolKey == tool.SymbolKey))
            Library.RecordInsert(tool.SymbolKey);
    }
}
