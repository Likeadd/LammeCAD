using VoltCAD.Application.Exchange;
using VoltCAD.Application.Printing;
using VoltCAD.Domain.Drawing;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Exchange;
using VoltCAD.Domain.Printing;
using VoltCAD.Infrastructure.Exchange;
using VoltCAD.Infrastructure.Export;
using VoltCAD.Rendering;

namespace VoltCAD.UI.ViewModels;

/// <summary>Paramètres des commandes de sortie (les tests et l'automatisation passent ces valeurs ; sans paramètre, la fenêtre correspondante s'ouvre).</summary>
public sealed record ExportListsArgs(string Path, IReadOnlyCollection<ExchangeKind> Kinds, ListFormat Format, bool Overwrite = true);
public sealed record ExportPdfArgs(string Path, string Selection = "tous", bool UsePrintLayout = false, bool Overwrite = true);
public sealed record ExportDxfArgs(string Folder, string Selection = "tous", bool Monochrome = false, bool Overwrite = false);
public sealed record LayoutDxfArgs(string Path, EntityId? Enclosure = null, LayoutFace Face = LayoutFace.MountingPlate, bool Overwrite = true);

/// <summary>Import de listes, exports (listes, PDF, DXF) et impression (F-14, ADR-0012) : services, commandes et enchaînements utilisés par les fenêtres.</summary>
public sealed partial class MainViewModel
{
    private const string PdfFilter = "Document PDF (*.pdf)|*.pdf";
    private const string DxfLayoutFilter = "Dessin DXF R12 (*.dxf)|*.dxf";

    public ImportService ImportSvc { get; private set; } = null!;
    public ExportService ExportSvc { get; private set; } = null!;
    public PrintService PrintSvc { get; private set; } = null!;

    private void CreateOutputServices()
    {
        ImportSvc = new ImportService(Doc, new TabularFileReader(), Catalog, () => ArticleCatalog, () => ArticleCatalog);
        PrintSvc = new PrintService(Doc, Catalog, () => LayoutSvc);
        ExportSvc = new ExportService(Doc, Catalog, PrintSvc, new ListWorkbookExport(), new DxfFileWriter(), new PdfFolioExport(), new AtomicFileWriter(),
            () => ArticleCatalog, () => LayoutSvc);
    }

    private void RegisterOutputCommands()
    {
        const string F = "Fichier", L = "Implantation";
        Reg("file.import.data", "Importer des données (listes)…", F, "F-14", null, p => RunExchange(() => Ui.ShowImportWindow(this, p as ExchangeKind?)), sep: true);
        Reg("file.export.data", "Exporter les données (listes)…", F, "F-14", null, p => RunExchange(() => ExportData(p as ExportListsArgs)));
        Reg("file.export.pdf", "Exporter en PDF…", F, "F-14", null, p => RunExchange(() => ExportPdf(p as ExportPdfArgs)), _ => Doc.Folios.Any());
        Reg("file.export.dxf", "Exporter en DXF (un fichier par folio)…", F, "F-14", null, p => RunExchange(() => ExportDxf(p as ExportDxfArgs)), _ => Doc.Folios.Any());
        Reg("file.page.setup", "Mise en page…", F, "F-14", null, _ => RunExchange(() => Ui.ShowPageSetupWindow(this, false)), sep: true);
        Reg("file.print.preview", "Aperçu avant impression…", F, "F-14", null, _ => RunExchange(() => Ui.ShowPrintPreviewWindow(this)), _ => Doc.Folios.Any());
        Reg("file.print", "Imprimer…", F, "F-14", null, _ => RunExchange(PrintNow), _ => Doc.Folios.Any());
        Reg("titleblock.settings", "Cartouche…", F, "F-14", null, _ => RunExchange(() => Ui.ShowPageSetupWindow(this, true)));
        Reg("layout.export.dxf", "Exporter le plan d'implantation (DXF)…", L, "F-22", null, p => RunExchange(() => ExportLayoutDxf(p as LayoutDxfArgs ?? new LayoutDxfArgs("", p as EntityId?))),
            _ => LayoutSvc.Enclosures.Count > 0);
    }

    // ---------- listes ----------

    private void ExportData(ExportListsArgs? a)
    {
        if (a == null)
        {
            Ui.ShowExportWindow(this, ExportMode.Lists);
            return;
        }
        var r = ExportSvc.ExportLists(a.Path, a.Kinds, a.Format, a.Overwrite);
        Log($"Export des listes : {string.Join(", ", r.Files)}");
    }

    // ---------- PDF / DXF ----------

    private FolioSelection ParseSelection(string text)
    {
        var (sel, _, error) = FolioSelection.Parse(text);
        if (error != null) throw new ArgumentException($"Sélection de folios : {error}");
        return sel;
    }

    private void ExportPdf(ExportPdfArgs? a)
    {
        if (a == null)
        {
            Ui.ShowExportWindow(this, ExportMode.Pdf);
            return;
        }
        var r = ExportSvc.ExportPdf(a.Path, ParseSelection(a.Selection), a.UsePrintLayout, default, a.Overwrite);
        foreach (var w in r.Notes) Log($"Export PDF : {w}");
        Log($"Export PDF : {a.Path}");
    }

    private void ExportDxf(ExportDxfArgs? a)
    {
        if (a == null)
        {
            Ui.ShowExportWindow(this, ExportMode.Dxf);
            return;
        }
        var r = ExportSvc.ExportDxf(a.Folder, ParseSelection(a.Selection), new DxfOptions(a.Monochrome), a.Overwrite);
        Log($"Export DXF : {r.Files.Count} fichier(s) dans {a.Folder}, {r.Refused.Count} refusé(s).");
        foreach (var x in r.Refused) Log($"Export DXF refusé : {x.File} — {x.Reason}");
        foreach (var n in r.Notes) Log($"Export DXF : {n}");
        if (r.Refused.Count > 0) Ui.Warn($"{r.Refused.Count} fichier(s) DXF refusé(s) : voir le panneau Résultats.");
    }

    private void ExportLayoutDxf(LayoutDxfArgs a)
    {
        var enclosure = a.Enclosure ?? EnclosureFor(null) ?? throw new InvalidOperationException("Aucune armoire choisie.");
        var path = a.Path.Length > 0 ? a.Path : Ui.PickSaveFile(DxfLayoutFilter, "Exporter le plan d'implantation", ".dxf", "implantation");
        if (path == null) return;
        var r = ExportSvc.ExportLayoutDxf(path, enclosure, a.Face, a.Overwrite);
        foreach (var n in r.Notes) Log($"Plan d'implantation : {n}");
        Log($"Plan d'implantation exporté : {path}");
    }

    // ---------- impression ----------

    /// <summary>Plan d'impression du projet pour la sélection (aperçu, impression).</summary>
    public PrintPlan PlanPrint(string selection = "tous") => PrintSvc.Plan(ParseSelection(selection));

    private void PrintNow()
    {
        var plan = PlanPrint();
        Ui.PrintPages(this, plan);
        Log($"Impression : {plan.Job.Pages.Count} page(s).");
    }

    // ---------- import ----------

    /// <summary>Applique un aperçu d'import validé par l'utilisateur ; notifie les services dépendants du catalogue pour les articles.</summary>
    public ImportResult ApplyImport(ImportPreview preview)
    {
        var r = ImportSvc.Apply(preview);
        if (preview.Plan.Kind == ExchangeKind.Articles)
        {
            NavSvc.NotifyCatalogChanged();
            LayoutSvc.InvalidateCatalog();
            Log($"Import d'articles : {r.Articles} article(s) écrit(s) (non annulable ; sauvegarde « .bak » conservée).");
        }
        else Log($"Import : {r.Added} créé(s), {r.Updated} modifié(s), {r.Removed} supprimé(s) ({preview.FileName}).");
        return r;
    }
}
