using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>file.import.dxf</c> (tests, scripts) : <see cref="Options"/> renseignées = aperçu puis application directe (une étape d'annulation) ;
/// absentes = la fenêtre d'aperçu s'ouvre sur le fichier. Sans paramètre, un sélecteur de fichier est proposé.
/// </summary>
public sealed record DxfImportArgs(string Path, DxfImportOptions? Options = null);

/// <summary>Import d'un dessin DXF ASCII ou DWG (spec P15 L5-c, menu « Fichier », F-14) : géométrie seulement, jamais d'objet électrique (I20).</summary>
public sealed partial class MainViewModel
{
    /// <summary>Service d'import DXF sur le document courant (sans état : recréé à la demande).</summary>
    public DxfImportService DxfImportSvc => new(Doc, new DxfFileSource());

    private void RegisterDxfImportCommands()
    {
        Reg("file.import.dxf", "Importer un dessin DXF ou DWG…", "Fichier", "F-14", null, p => RunDxfImport(p as DxfImportArgs));
    }

    private void RunDxfImport(DxfImportArgs? args)
    {
        try
        {
            var path = args?.Path ?? Ui.PickOpenFile(Text.Get("p15.l5c.filter"), Text.Get("p15.l5c.pick"));
            if (string.IsNullOrEmpty(path)) return;
            if (args?.Options == null)
            {
                Ui.ShowDxfImportWindow(this, path);
                return;
            }
            ApplyDxfImport(DxfImportSvc.Preview(path, args.Options));
        }
        catch (StalePlanException) { Refuse(Text.Get("reporttexts.StalePlan")); }
        catch (Exception ex) when (ex is ImportException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Refuse(ex.Message);
        }
    }

    /// <summary>Applique l'aperçu (une transaction) et journalise le résultat, les éléments ignorés et les avertissements.</summary>
    public void ApplyDxfImport(DxfImportPreview preview)
    {
        DxfImportSvc.Apply(preview);
        var plan = preview.Plan;
        Log(Text.Format("p15.l5c.log", preview.FileName, plan.ShapeCount, plan.TextCount, plan.NewLayerCount));
        if (plan.IgnoredCounts.Count > 0)
            Log(Text.Format("p15.l5c.log.ignored", plan.IgnoredCounts.Sum(kv => long.TryParse(kv.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0L),
                string.Join(", ", plan.IgnoredCounts.Select(kv => $"{kv.Key} × {kv.Value}"))));
        foreach (var w in plan.Warnings) Log(Text.Format("p15.l5c.log.warning", w));
    }
}
