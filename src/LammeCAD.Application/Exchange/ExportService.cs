using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Printing;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Printing;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Exchange;

/// <summary>Fichier refusé lors d'un export par lot (nom et raison).</summary>
public sealed record ExportRefusal(string File, string Reason);

/// <summary>Rapport d'export : fichiers écrits, refus, notes (pertes DXF…). Un échec n'efface pas les fichiers déjà écrits.</summary>
public sealed record ExportReport(IReadOnlyList<string> Files, IReadOnlyList<ExportRefusal> Refused, IReadOnlyList<string> Notes);

/// <summary>
/// Exports (F-14) : listes Excel/CSV, PDF des folios, DXF des folios (un fichier par folio) et d'une face d'armoire. Aucune transaction : le document
/// n'est jamais modifié. Les dessins viennent de <see cref="PrintService"/> (potentiels et renvois recalculés pour la révision courante).
/// </summary>
public sealed class ExportService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly PrintService _print;
    private readonly IListExporter _lists;
    private readonly IDxfWriter _dxf;
    private readonly IFolioPdfWriter _pdf;
    private readonly IAtomicFileWriter _files;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly Func<LayoutService?> _layout;
    private readonly TimeProvider _clock;

    public ExportService(ProjectDocument doc, ISymbolCatalog symbols, PrintService print, IListExporter lists, IDxfWriter dxf, IFolioPdfWriter pdf,
        IAtomicFileWriter files, Func<IArticleCatalog?>? articles = null, Func<LayoutService?>? layout = null, TimeProvider? clock = null)
    {
        _doc = doc; _symbols = symbols; _print = print; _lists = lists; _dxf = dxf; _pdf = pdf; _files = files;
        _articles = articles ?? (() => null); _layout = layout ?? (() => null); _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Listes au schéma d'échange (aller-retour sans perte avec l'import). Excel : un classeur ; CSV : un fichier par nature.</summary>
    /// <remarks><paramref name="only"/> (V6) : lignes restreintes aux objets choisis et aux objets logiques qui les portent ; une sélection vide est refusée.</remarks>
    public ExportReport ExportLists(string path, IReadOnlyCollection<ExchangeKind> kinds, ListFormat format, bool overwrite = false, IReadOnlyCollection<EntityId>? only = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(kinds);
        if (kinds.Count == 0) throw new ArgumentException("aucune nature de liste choisie", nameof(kinds));
        if (only is { Count: 0 }) throw new ArgumentException("sélection vide", nameof(only));
        var entities = VariantProjection.Current(_doc).Entities.ToList();
        var tables = kinds.Distinct().OrderBy(k => k).Select(k => ExchangeTables.Build(k, entities, _articles(), _symbols)).ToList();
        if (only != null)
        {
            var ids = ExchangeSelection.Expand(entities, only);
            tables = tables.Select(t => ExchangeSelection.Restrict(t, ids)).ToList();
        }
        var files = _lists.Write(path, tables, format, overwrite);
        return new ExportReport(files, [], []);
    }

    /// <summary>PDF vectoriel des folios retenus ; <paramref name="usePrintLayout"/> faux : un folio par page à sa taille (<see cref="PaperKind.FolioSize"/>).</summary>
    /// <remarks>Options (signets, liens internes, PDF/A) : nul ou vide = PDF simple. Les renvois vers un folio non exporté ne sont pas liés.</remarks>
    public ExportReport ExportPdf(string path, FolioSelection selection, bool usePrintLayout, CancellationToken cancel = default, bool overwrite = false, PdfExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var settings = usePrintLayout ? _print.Settings.Settings : new PrintSettings { Paper = PaperKind.FolioSize };
        var plan = _print.Plan(selection, settings);
        var info = _doc.Info;
        string Setting(string key) => info != null && info.Settings.TryGetValue(key, out var v) ? v.Trim() : "";
        var meta = new PdfMetadata(info?.Name ?? "LammeCAD", "LammeCAD", _clock.GetUtcNow(), Setting("project.author"),
            string.Join(" – ", new[] { info?.Client.Trim() ?? "", info?.Job.Trim() ?? "" }.Where(t => t.Length > 0)));
        if (options is { IsPlain: false })
        {
            var byId = VariantProjection.Current(_doc).Folios.ToDictionary(f => f.Id);
            var numbering = LammeCAD.Domain.Dossier.FolioNumbering.Of(info);
            var exported = plan.Pages.Select(p => p.Page.FolioId).Distinct().Where(byId.ContainsKey).Select(id => byId[id]).ToList();
            var refs = LammeCAD.Domain.Dossier.FolioSections.Sorted(exported)
                .Select(f => new PdfFolioRef(f.Id, f.Number, $"{numbering.Label(f)} – {(f.Title.Trim().Length > 0 ? f.Title.Trim() : f.Name)}", f.Columns,
                    LammeCAD.Application.Reports.EndFolioService.SectionName(LammeCAD.Domain.Dossier.FolioSections.Of(f)), numbering.Label(f))).ToList();
            var navWarnings = new List<string>();
            var files = new List<PdfEmbeddedFile>();
            if (options.Attachments)
            {
                var attached = _doc.Entities.OfType<ProjectAttachment>().OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
                if (options.PdfA && attached.Count > 0)
                    navWarnings.Add($"PDF/A : {attached.Count} document(s) joint(s) non incorporé(s) (le PDF/A-2 n'admet que des fichiers PDF/A)");
                else files.AddRange(attached.Select(a => new PdfEmbeddedFile(a.Name, a.Description, a.Data)));
            }
            var nav = new PdfNavigation(options, refs, CrossRefFormats.Of(_doc.Entities)) { Warn = navWarnings.Add, Files = files };
            _files.Write(path, s => _pdf.Write(s, plan.Pages, meta, cancel, settings.Monochrome, nav), overwrite);
            return new ExportReport([path], [], plan.Warnings.Concat(navWarnings).ToList());
        }
        _files.Write(path, s => _pdf.Write(s, plan.Pages, meta, cancel, settings.Monochrome), overwrite);
        return new ExportReport([path], [], plan.Warnings);
    }

    /// <summary>Un fichier DXF (ou DWG avec <paramref name="dwg"/>) par folio dans <paramref name="folder"/> ; chaque fichier est atomique, un échec est rapporté sans effacer les précédents.</summary>
    public ExportReport ExportDxf(string folder, FolioSelection selection, DxfOptions options, bool overwrite = false, bool dwg = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var (folios, warnings, error) = selection.Check(VariantProjection.Current(_doc).Folios);
        if (error != null) throw new InvalidOperationException(error);
        var root = Path.GetFullPath(folder);
        Directory.CreateDirectory(root);
        var taken = new HashSet<string>();
        var files = new List<string>();
        var refused = new List<ExportRefusal>();
        var notes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var f in folios)
        {
            var name = ExportFileNames.ForFolio(f, dwg ? ".dwg" : ".dxf", taken);
            var full = Path.GetFullPath(Path.Combine(root, name));
            try
            {
                if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("chemin hors du dossier cible");
                var report = _dxf.WriteFile(_print.Drawing(f), full, options, overwrite);
                files.Add(full);
                foreach (var n in report.Notes) notes.Add(n);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                refused.Add(new ExportRefusal(name, ex.Message));
            }
        }
        return new ExportReport(files, refused, notes.Concat(warnings).ToList());
    }

    /// <summary>Face d'armoire à l'échelle 1:1 en DXF (mm réels de face, calque <c>VC_LAYOUT</c>), par le projecteur d'implantation et une vue virtuelle.</summary>
    public ExportReport ExportLayoutDxf(string path, EntityId enclosure, LayoutFace face, bool overwrite = false, int sheet = 1)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var svc = _layout() ?? throw new InvalidOperationException("implantation indisponible");
        var ctx = svc.OutputContext;
        if (ctx.Entities.GetValueOrDefault(enclosure) is not Enclosure enc) throw new InvalidOperationException("armoire introuvable");
        var view = new LayoutView { Id = EntityId.New(), FolioId = default, EnclosureId = enclosure, Face = face, Sheet = sheet, Origin = new Point2(0, 0), ScaleDenominator = 1 };
        if (view.Error() is { } e) throw new InvalidOperationException(e);
        var scene = LayoutProjector.Project(view, ctx, null, svc.OutputDuctFill);
        if (scene.Primitives.Count == 0) throw new InvalidOperationException($"armoire « {enc.Location} » : face sans contenu à exporter");
        var items = FolioDrawingBuilder.Primitives(scene.Primitives, DrawPlacement.LayerLayout);
        double maxY = scene.Hits.Select(h => h.PaperBounds.Bottom).DefaultIfEmpty(0).Max();
        var allY = scene.Primitives.SelectMany(p => p switch
        {
            GraphicShape s => s.Points.Select(q => q.Y).Concat(new[] { s.Points.Count > 0 ? s.Points[0].Y + s.Radius : 0 }),
            TextItem t => new[] { t.Position.Y },
            _ => Array.Empty<double>(),
        });
        maxY = Math.Max(maxY, allY.DefaultIfEmpty(0).Max());
        var allX = scene.Primitives.SelectMany(p => p switch
        {
            GraphicShape s => s.Points.Select(q => q.X),
            TextItem t => new[] { t.Position.X },
            _ => Array.Empty<double>(),
        });
        var drawing = new FolioDrawing(view.Id, Math.Max(1, allX.DefaultIfEmpty(0).Max()), Math.Max(1, maxY), items);
        var report = _dxf.WriteFile(drawing, path, new DxfOptions(), overwrite);
        return new ExportReport([path], [], report.Notes);
    }

    // ---------- configurations d'export nommées (V6) ----------

    /// <summary>Configurations du projet (valeurs illisibles ignorées).</summary>
    public IReadOnlyList<ExportConfig> Configs() => ExportConfig.All(_doc.Info?.Settings ?? LammeCAD.Domain.ValueMap.Empty);

    /// <summary>Enregistre ou remplace une configuration (une étape d'annulation ; aucune si identique). Refus = <see cref="ArgumentException"/>.</summary>
    public void SaveConfig(ExportConfig config)
    {
        var value = ExportConfig.Format(config);
        UpdateSettings("Configuration d'export", s => s.With(ExportConfig.Prefix + config.Name, value));
    }

    public void RemoveConfig(string name) => UpdateSettings("Supprimer la configuration d'export", s => s.Without(ExportConfig.Prefix + (name ?? "")));

    private void UpdateSettings(string name, Func<LammeCAD.Domain.ValueMap, LammeCAD.Domain.ValueMap> change)
    {
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var settings = change(info.Settings);
        if (settings == info.Settings) return;
        using var tx = _doc.Begin(name);
        tx.Update(info with { Settings = settings });
        tx.Commit();
    }
}
