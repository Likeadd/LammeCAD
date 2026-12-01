using System.Globalization;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>Versions, retour arrière, doublons et import tableur du catalogue d'articles (P15 / L5-b, F-09). Le catalogue reste hors projet et hors annulation du document.</summary>
public sealed partial class MainViewModel
{
    public CatalogVersionService CatalogVersionSvc { get; private set; } = null!;

    /// <summary>Profils de correspondance de colonnes (défaut : <c>%APPDATA%\LammeCAD\import-mappings</c>) ; remplaçable (tests).</summary>
    public ImportMappingStore MappingStore { get; set; } = new();

    private void CreateCatalogVersionServices() => CatalogVersionSvc = new CatalogVersionService(() => ArticleCatalog, () => Catalog);

    private void RegisterCatalogVersionCommands()
    {
        const string C = "Catalogue d'articles";
        Reg("catalog.import.table", "Importer un catalogue (CSV, Excel)…", C, "F-09", null, _ => RunExchange(() => Ui.ShowImportWindow(this, ExchangeKind.Articles)), _ => ArticleCatalog != null);
        Reg("catalog.versions", "Versions du catalogue…", C, "F-09", null, _ => Guard(ShowCatalogVersions), _ => ArticleCatalog != null);
        Reg("catalog.rollback", "Revenir à une version du catalogue…", C, "F-09", null, p => Guard(() => RollbackCatalog(p)), _ => ArticleCatalog != null);
        Reg("catalog.duplicates", "Doublons probables du catalogue", C, "F-09", null, _ => Guard(ShowCatalogDuplicates), _ => ArticleCatalog != null);
    }

    public static string KindText(CatalogChangeKind k) => Text.Get("p15.l5b.kind." + k);

    private void ShowCatalogVersions()
    {
        RequireCatalog();
        var versions = CatalogVersionSvc.Versions();
        Log(Text.Format("p15.l5b.versions.count", versions.Count));
        if (Ui is WpfUiServices) { new CatalogVersionsWindow(this) { Owner = System.Windows.Application.Current?.MainWindow }.Show(); return; }
        foreach (var v in versions.Reverse().Take(20))
            Log(string.Format(CultureInfo.CurrentCulture, "#{0} {1:g} {2} — {3} (+{4} ~{5} !{6} -{7})", v.Id, v.CreatedUtc.ToLocalTime(), KindText(v.Kind), v.Label, v.Added, v.Changed, v.Obsoleted, v.Removed));
        if (versions.Count == 0) Ui.Info(Text.Get("p15.l5b.versions.none"));
    }

    /// <summary>Retour à une version : <paramref name="p"/> = numéro (long/int/texte) ; nul = saisie. Aperçu, confirmation, puis nouvelle version « Retour ».</summary>
    private void RollbackCatalog(object? p)
    {
        RequireCatalog();
        long target;
        switch (p)
        {
            case long l: target = l; break;
            case int i: target = i; break;
            default:
                var text = p as string ?? Ui.PromptText(Text.Get("cmd.catalog.rollback"), Text.Get("p15.l5b.rollback.prompt"), "");
                if (text == null) return;
                if (!long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out target)) { Report(Text.Format("p15.l5b.rollback.invalid", text)); return; }
                break;
        }
        var preview = CatalogVersionSvc.PreviewRollback(target);
        if (preview.Plan.IsRefused) { Report(preview.Plan.Refusals[0]); return; }
        if (preview.IsNoop) { Log(Text.Format("p15.l5b.rollback.noop", target)); return; }
        if (!Ui.AskYesNo(Text.Format("p15.l5b.rollback.confirm", target, preview.Restored, preview.Deleted), warning: true)) return;
        CatalogVersionSvc.ApplyRollback(preview);
        ArticleCatalogChanged();
        Log(Text.Format("p15.l5b.rollback.done", target, preview.Restored, preview.Deleted));
    }

    private void ShowCatalogDuplicates()
    {
        RequireCatalog();
        var groups = CatalogVersionSvc.Duplicates();
        Log(groups.Count == 0 ? Text.Get("p15.l5b.duplicates.none") : Text.Format("p15.l5b.duplicates.count", groups.Count));
        foreach (var g in groups.Take(100)) Log("  " + DuplicateText(g));
        if (groups.Count == 0) { Ui.Info(Text.Get("p15.l5b.duplicates.none")); return; }
        if (Ui is WpfUiServices) new CatalogDuplicatesWindow(groups) { Owner = System.Windows.Application.Current?.MainWindow }.Show();
    }

    public static string DuplicateText(DuplicateGroup g) =>
        $"{Text.Get(g.Reason == DuplicateReason.CompactReference ? "p15.l5b.reason.compact" : "p15.l5b.reason.supplier")} « {g.Signature} » : {string.Join(", ", g.Keys)}";

    /// <summary>Import JSON versionné : lecture validée, aperçu (compteurs, doublons, avertissements), confirmation, une version <c>ImportJson</c>.</summary>
    private void ImportArticlesPreview(string path)
    {
        RequireCatalog();
        var pv = CatalogVersionSvc.PreviewJson(path, ArticleLibrary.ReadJsonFile(path), obsoleteMissing: false);
        if (pv.Diff.HasErrors)
        {
            foreach (var e in pv.Diff.Errors.Take(10)) Log(e);
            Report(Text.Format("p15.l5b.import.errors", pv.Diff.Errors.Count, pv.Diff.Errors[0]));
            return;
        }
        foreach (var g in pv.Diff.Duplicates) Log(Text.Get("p15.l5b.import.duplicate") + DuplicateText(g));
        foreach (var w in pv.SymbolWarnings.Take(50)) Log(Text.Get("p15.l5b.import.warning") + w);
        if (!pv.CanApply) { Log(Text.Format("p15.l5b.import.nothing", pv.FileName, pv.Diff.Unchanged)); return; }
        var d = pv.Diff;
        if (!Ui.AskYesNo(Text.Format("p15.l5b.import.confirm", pv.FileName, d.Added.Count, d.Changed.Count, d.Obsoleted.Count, d.Unchanged, d.Duplicates.Count))) return;
        var n = CatalogVersionSvc.ApplyJson(pv);
        ArticleCatalogChanged();
        Log(Text.Format("mvm-reports.018", n, path));
    }

    /// <summary>Articles compatibles avec le symbole des objets sélectionnés (clé de symbole ou de canal commune), triés par référence.</summary>
    private IReadOnlyList<Article> CompatibleArticles(IReadOnlyList<EntityId> rows)
    {
        var cat = ArticleCatalog;
        if (cat == null) return [];
        var keys = rows.Select(id => Doc.Get<SymbolInstance>(id)?.SymbolKey).ToList();
        if (keys.Count == 0 || keys.Any(k => string.IsNullOrEmpty(k)) || keys.Distinct(StringComparer.Ordinal).Count() != 1) return [];
        return cat.Search(new ArticleQuery(IncludeObsolete: false, Limit: 50, SymbolKey: keys[0]!));
    }
}
