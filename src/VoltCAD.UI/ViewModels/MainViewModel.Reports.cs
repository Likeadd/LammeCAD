using System.Data.Common;
using System.Text.Json;
using VoltCAD.Application.Articles;
using VoltCAD.Application.Navigation;
using VoltCAD.Application.Reports;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Navigation;
using VoltCAD.Domain.Reports;
using VoltCAD.Infrastructure.Articles;
using VoltCAD.Infrastructure.Libraries;
using VoltCAD.Infrastructure.Persistence;
using VoltCAD.Infrastructure.Reports;

namespace VoltCAD.UI.ViewModels;

/// <summary>Paramètres de <c>catalog.create</c> (le paramètre nul ouvre la saisie).</summary>
public sealed record CreateCatalogArgs(string Path, string Currency = "");

/// <summary>Rapports, nomenclature, base d'articles, explorateur de données, « Aller à » (F-08, F-09, F-20).</summary>
public sealed partial class MainViewModel
{
    public const string DemoCatalogFile = "articles-demo.vlib";
    private const string ReportExportFilter = "Classeur Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|Document PDF (*.pdf)|*.pdf";
    private const string CatalogFilter = "Base d'articles VoltCAD (*.vlib)|*.vlib";
    private const string ArticlesJsonFilter = "Articles VoltCAD (*.json)|*.json";
    private const string ReportJsonFilter = "Définition de rapport (*.json)|*.json";

    public ReportService ReportSvc { get; private set; } = null!;
    public ArticleService ArticleSvc { get; private set; } = null!;
    public NavigationService NavSvc { get; private set; } = null!;
    public ReportsViewModel ReportPanel { get; private set; } = null!;
    public ExplorerViewModel ExplorerPanel { get; private set; } = null!;
    public GoToViewModel GoToPanel { get; private set; } = null!;
    public CatalogViewModel CatalogPanel { get; private set; } = null!;

    /// <summary>Catalogue d'articles courant (nul = aucun : tous les articles sont « inconnus »).</summary>
    public SqliteArticleCatalog? ArticleCatalog { get; private set; }
    public string ArticleCatalogPath => ArticleCatalog?.Path ?? "";
    public bool IsDemoCatalog => ArticleCatalog != null && string.Equals(Path.GetFileName(ArticleCatalog.Path), DemoCatalogFile, StringComparison.OrdinalIgnoreCase);

    private string ArticleDataDirectory => _opt.LibraryDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoltCAD");
    private string ArticleAssetsDirectory => _opt.ArticleAssetsDirectory ?? Path.Combine(AppContext.BaseDirectory, "assets", "articles");

    private void CreateReportServices()
    {
        ReportSvc = new ReportService(Doc, Catalog, Potentials, () => ArticleCatalog);
        ArticleSvc = new ArticleService(Doc, Catalog, () => ArticleCatalog);
        NavSvc = new NavigationService(Doc, Catalog, Potentials, () => ArticleCatalog);
        ReportPanel ??= new ReportsViewModel(this);
        ExplorerPanel ??= new ExplorerViewModel(this);
        GoToPanel ??= new GoToViewModel(this);
        CatalogPanel ??= new CatalogViewModel(this);
    }

    private void RegisterReportCommands()
    {
        const string R = "Rapports", C = "Catalogue d'articles", W = "Fenêtre";
        Reg("report.run", "Rapports…", R, "F-08", null, p => Guard(() => RunReport(p)));
        Reg("report.bom", "Nomenclature…", R, "F-08", null, _ => Guard(() => RunReport(ReportTemplates.Bom)));
        Reg("report.definition.load", "Charger une définition de rapport…", R, "F-23", null, p => Guard(() => LoadReportDefinition(p as string)));
        Reg("report.export", "Exporter le rapport (Excel, CSV, PDF)…", R, "F-23", null, p => Guard(() => ExportReport(p as string)), sep: true);
        Reg("report.insert", "Insérer le rapport dans des folios", R, "F-08", null, p => Guard(() => InsertReport(p is true)));
        Reg("report.bom.reference", "Mémoriser la nomenclature comme référence", R, "F-08", null, _ => Guard(() => { ReportPanel.StoreReference(); Log(ReportPanel.DiffSummary); }), sep: true);
        Reg("report.bom.compare", "Comparer la nomenclature à la référence", R, "F-08", null, _ => Guard(CompareBom));

        Reg("window.catalog", "Catalogue d'articles…", C, "F-09", null, _ => Guard(() => { CatalogPanel.Refresh(); Ui.ShowCatalogWindow(this); }));
        Reg("catalog.open", "Ouvrir une base d'articles…", C, "F-09", null, p => Guard(() => OpenCatalog(p as string)), sep: true);
        Reg("catalog.create", "Nouvelle base d'articles…", C, "F-09", null, p => Guard(() => CreateCatalog(p as CreateCatalogArgs)));
        Reg("catalog.demo", "Construire la base de démonstration (données fictives)", C, "F-09", null, _ => Guard(() => BuildDemoCatalog(askFirst: false)));
        Reg("catalog.new", "Nouvel article…", C, "F-09", null, p => Guard(() => EditArticle(p, creating: true)), _ => ArticleCatalog != null, sep: true);
        Reg("catalog.edit", "Modifier l'article…", C, "F-09", null, p => Guard(() => EditArticle(p, creating: false)), _ => ArticleCatalog != null);
        Reg("catalog.delete", "Supprimer l'article", C, "F-09", null, p => Guard(() => DeleteArticle(p as string)), _ => ArticleCatalog != null);
        Reg("catalog.import", "Importer des articles (JSON)…", C, "F-09", null, p => Guard(() => ImportArticles(p as string)), _ => ArticleCatalog != null, sep: true);
        Reg("catalog.export", "Exporter les articles (JSON)…", C, "F-09", null, p => Guard(() => ExportArticles(p as string)), _ => ArticleCatalog != null);
        Reg("catalog.check", "Vérifier les articles du projet", C, "F-09", null, _ => Guard(CheckArticles), null, sep: true);
        Reg("library.update", "Mettre à jour depuis le catalogue…", C, "F-09", null, p => Guard(() => UpdateFromCatalog(p is true)), _ => ArticleCatalog != null);
        Reg("catalog.channels", "Lier les symboles aux canaux (lecture seule)", C, "F-09", null, _ => Guard(LinkChannels));

        Reg("component.article.assign", "Affecter un article à la sélection…", "Composants", "F-09", null, p => Guard(() => AssignArticle(p as string)), _ => SelectionIds().Count > 0);

        Reg("window.data.explorer", "Explorateur de données…", W, "F-20", null, _ => Guard(() => { ExplorerPanel.Refresh(); Ui.ShowExplorerWindow(this); }), null, sep: true);
        Reg("window.goto", "Aller à…", W, "F-20", "Ctrl+G", p => Guard(() => GoTo(p as string)));
    }

    // ---------- erreurs ----------

    private void Report(string message)
    {
        Log(message);
        Ui.Warn(message);
    }

    /// <summary>Exécute une action en convertissant toute erreur attendue (fichier, validation, plan périmé) en message français : jamais de plantage.</summary>
    internal bool Guard(Action a)
    {
        try { a(); return true; }
        catch (StalePlanException) { Report(ReportTexts.StalePlan); }
        catch (LibraryValidationException ex) { Report("Fichier ou données refusés. " + ex.Message); }
        catch (ProjectCorruptedException ex) { Report("Fichier corrompu ou illisible : " + ex.Message); }
        catch (JsonException ex) { Report("Fichier JSON invalide : " + ex.Message); }
        catch (FileNotFoundException ex) { Report("Fichier introuvable : " + ex.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report("Erreur de fichier : " + ex.Message); }
        catch (DbException ex) { Report("Erreur de base de données : " + ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { Report(ex.Message); }
        return false;
    }

    private SqliteArticleCatalog RequireCatalog() => ArticleCatalog ?? throw new InvalidOperationException(ReportTexts.NoCatalog);

    /// <summary>Nom lisible d'une entité (repère, désignation de borne…), sinon son identifiant.</summary>
    public string SubjectName(EntityId id) => Doc.Get(id) switch
    {
        SymbolInstance s => s.Tag.Length > 0 ? s.Tag : s.SymbolKey,
        Component c => c.Tag,
        Cable c => c.Tag,
        TerminalStrip s => s.Tag,
        PlcDevice d => d.Tag,
        Terminal t => (Doc.Get<TerminalStrip>(t.StripId)?.Tag ?? "?") + ":" + t.Number,
        { } other => other.GetType().Name + " " + id,
        null => id.ToString(),
    };

    // ---------- rapports ----------

    private void RunReport(object? p)
    {
        switch (p)
        {
            case ReportDefinition d: ReportPanel.Select(d); break;
            case string key: if (!ReportPanel.Select(key)) throw new InvalidOperationException($"modèle de rapport inconnu : {key}"); break;
            default: ReportPanel.Run(); break;
        }
        Ui.ShowReportsWindow(this);
    }

    private void LoadReportDefinition(string? path)
    {
        path ??= Ui.PickOpenFile(ReportJsonFilter, "Charger une définition de rapport");
        if (path == null) return;
        var def = ReportDefinitionStore.Read(path);
        ReportPanel.AddLoaded(def);
        Log($"Définition de rapport chargée : {def.Title} ({def.Key}).");
        Ui.ShowReportsWindow(this);
    }

    private void ExportReport(string? path)
    {
        if (ReportPanel.Table == null) ReportPanel.Run();
        var table = ReportPanel.Table!;
        path ??= Ui.PickSaveFile(ReportExportFilter, "Exporter le rapport", ".xlsx", table.Key);
        if (path == null) return;
        var currency = ArticleCatalog?.Currency ?? "";
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) ReportExport.WriteCsv(table, path, currency);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) ReportExport.WritePdf(table, path, currency);
        else ReportExport.WriteExcel(table, path, currency);
        Log($"Rapport exporté : {path} ({table.Rows.Count} ligne(s)).");
    }

    private void InsertReport(bool confirmed)
    {
        var def = ReportPanel.Definition;
        var plan = ReportSvc.PlanFolios(def);
        if (plan.IsEmpty) { Log($"Rapport « {def.Title} » : folios déjà à jour."); return; }
        if (!confirmed && !Ui.AskYesNo($"Insérer le rapport « {def.Title} » dans des folios ({plan.Added.Count} ajout(s), {plan.Updated.Count} mise(s) à jour, {plan.Removed.Count} suppression(s)) ?"
            + Environment.NewLine + Environment.NewLine + ReportTexts.RegenerationWarning, warning: true)) return;
        int n = ReportSvc.GenerateFolios(def);
        Log($"Rapport « {def.Title} » inséré : {n} entité(s) écrite(s). {ReportTexts.RegenerationWarning}");
    }

    private void CompareBom()
    {
        ReportPanel.Compare();
        Log(ReportPanel.DiffSummary);
        Ui.ShowReportsWindow(this);
    }

    // ---------- base d'articles ----------

    private void SetArticleCatalog(SqliteArticleCatalog catalog)
    {
        ArticleCatalog = catalog;
        Settings.ArticleCatalogPath = catalog.Path;
        SaveSettings();
        ArticleCatalogChanged();
        Log($"Base d'articles : {catalog.Path} ({catalog.Count} articles)." + (IsDemoCatalog ? " " + ReportTexts.DemoNotice : ""));
    }

    /// <summary>À appeler après toute modification du catalogue : l'explorateur et les panneaux sont reconstruits.</summary>
    private void ArticleCatalogChanged()
    {
        NavSvc.NotifyCatalogChanged();
        LayoutSvc?.InvalidateCatalog();
        OnPropertyChanged(nameof(ArticleCatalog));
        OnPropertyChanged(nameof(IsDemoCatalog));
        CatalogPanel.Refresh();
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Démarrage : rouvre la base courante ; sinon propose (une fois) de construire la base de démonstration (données fictives).</summary>
    public void StartArticleCatalog() => Guard(() =>
    {
        var path = Settings.ArticleCatalogPath;
        if (path.Length > 0 && File.Exists(path)) { SetArticleCatalog(SqliteArticleCatalog.Open(path)); return; }
        var demo = Path.Combine(ArticleDataDirectory, DemoCatalogFile);
        if (File.Exists(demo)) { SetArticleCatalog(SqliteArticleCatalog.Open(demo)); return; }
        if (Settings.ArticleDemoDeclined || !Directory.Exists(ArticleAssetsDirectory)) return;
        if (Ui.AskYesNo("Aucune base d'articles n'est ouverte. Construire la base de démonstration ?" + Environment.NewLine + ReportTexts.DemoNotice)) BuildDemoCatalog(askFirst: false);
        else { Settings.ArticleDemoDeclined = true; SaveSettings(); }
    });

    private void BuildDemoCatalog(bool askFirst)
    {
        if (askFirst && !Ui.AskYesNo("Construire la base de démonstration ? " + ReportTexts.DemoNotice)) return;
        Directory.CreateDirectory(ArticleDataDirectory);
        SetArticleCatalog(ArticleLibrary.BuildFromFolder(ArticleAssetsDirectory, Path.Combine(ArticleDataDirectory, DemoCatalogFile)));
    }

    private void OpenCatalog(string? path)
    {
        path ??= Ui.PickOpenFile(CatalogFilter, "Ouvrir une base d'articles");
        if (path == null) return;
        SetArticleCatalog(SqliteArticleCatalog.Open(path));
    }

    private void CreateCatalog(CreateCatalogArgs? args)
    {
        var path = args?.Path ?? Ui.PickSaveFile(CatalogFilter, "Nouvelle base d'articles", ".vlib", "articles");
        if (path == null) return;
        var currency = args?.Currency ?? Ui.PromptText("Nouvelle base d'articles", "Devise (3 lettres majuscules, ex. EUR ; vide = aucune) :", "EUR");
        if (currency == null) return;
        SetArticleCatalog(SqliteArticleCatalog.Create(path, currency.Trim()));
    }

    private void EditArticle(object? p, bool creating)
    {
        var cat = RequireCatalog();
        if (p is Article given)
        {
            cat.Upsert(given);
            ArticleCatalogChanged();
            Log($"Article {given.Reference} enregistré.");
            return;
        }
        var key = creating ? null : p as string ?? CatalogPanel.Selected?.Reference;
        var existing = key != null ? cat.Find(key) : null;
        if (!creating && existing == null) throw new InvalidOperationException("sélectionnez un article du catalogue");
        var draft = ArticleDraft.From(existing);
        if (!Form("Article", draft.Fields, () =>
        {
            var a = draft.Apply(existing);
            if (existing != null && a.Key != existing.Key) throw new ArgumentException("la référence d'un article existant ne se modifie pas : créez un nouvel article.");
            if (existing == null && cat.Find(a.Reference) != null) throw new ArgumentException($"la référence « {a.Reference} » existe déjà : modifiez l'article existant.");
            return a;
        }, out var article)) return;
        cat.Upsert(article);
        ArticleCatalogChanged();
        Log($"Article {article.Reference} enregistré.");
    }

    private void DeleteArticle(string? reference)
    {
        var cat = RequireCatalog();
        reference ??= CatalogPanel.Selected?.Reference ?? throw new InvalidOperationException("sélectionnez un article du catalogue");
        if (cat.Find(reference) == null) throw new InvalidOperationException($"article introuvable : {reference}");
        if (!Ui.AskYesNo($"Supprimer l'article « {reference} » du catalogue ? Les projets qui le référencent le verront « inconnu ».", warning: true)) return;
        cat.Remove(reference);
        ArticleCatalogChanged();
        Log($"Article {reference} supprimé du catalogue.");
    }

    private void ImportArticles(string? path)
    {
        var cat = RequireCatalog();
        path ??= Ui.PickOpenFile(ArticlesJsonFilter, "Importer des articles");
        if (path == null) return;
        var n = cat.Import(ArticleLibrary.ReadJsonFile(path));
        ArticleCatalogChanged();
        Log($"Import : {n} article(s) ajouté(s) ou modifié(s) depuis {path}.");
    }

    private void ExportArticles(string? path)
    {
        var cat = RequireCatalog();
        path ??= Ui.PickSaveFile(ArticlesJsonFilter, "Exporter les articles", ".json", "articles");
        if (path == null) return;
        ArticleLibrary.WriteJsonFile(path, cat.ToFile());
        Log($"Export : {cat.Count} article(s) écrits dans {path}.");
    }

    // ---------- articles du projet ----------

    private void CheckArticles()
    {
        CatalogPanel.Check();
        Log(CatalogPanel.CheckStatus);
        Ui.ShowCatalogWindow(this);
    }

    private void LinkChannels()
    {
        CatalogPanel.LinkChannels();
        Log(CatalogPanel.ChannelStatus);
        Ui.ShowCatalogWindow(this);
    }

    private void UpdateFromCatalog(bool direct)
    {
        CatalogPanel.PlanUpdate();
        var plan = CatalogPanel.Plan!;
        if (plan.IsEmpty) { Log(CatalogPanel.PlanStatus); return; }
        if (!direct)
        {
            var lines = plan.Changes.Take(12).Select(c => $"  {SubjectName(c.Entity)} : {c.Old} → {c.New}").ToList();
            if (plan.Changes.Count > 12) lines.Add($"  … et {plan.Changes.Count - 12} autre(s)");
            if (!Ui.AskYesNo($"{plan.Changes.Count} référence(s) seront mises à jour :" + Environment.NewLine + string.Join(Environment.NewLine, lines)
                + Environment.NewLine + Environment.NewLine + "Appliquer la mise à jour ?")) return;
        }
        int n = CatalogPanel.ApplyUpdate();
        Log($"Mise à jour depuis le catalogue : {n} entité(s) modifiée(s).");
    }

    /// <summary>Entités sélectionnées (folio actif) et objet logique sélectionné (arbres).</summary>
    private List<EntityId> SelectionIds()
    {
        var ids = new List<EntityId>();
        if (ActiveFolio != null) ids.AddRange(ActiveFolio.Selection.Ids);
        if (SelectedLogical is { } l && !ids.Contains(l)) ids.Add(l);
        return ids;
    }

    private void AssignArticle(string? reference)
    {
        var rows = SelectionIds();
        if (rows.Count == 0) throw new InvalidOperationException("sélectionnez un équipement (symbole, composant, borne, câble…)");
        reference ??= Ui.PromptText("Affecter un article", "Référence de l'article (vide = retirer) :", CatalogPanel.Selected?.Reference ?? "");
        if (reference == null) return;
        var plan = NavSvc.PlanBulkEdit(rows, BulkEdit.Article, reference);
        foreach (var w in plan.Warnings) Log("Attention : " + w);
        foreach (var r in plan.Rejected) Log($"Refusé : {SubjectName(r.Entity)} — {ReportTexts.Reason(r.Reason)} {r.Detail}".TrimEnd());
        if (plan.IsEmpty) { Ui.Warn("Aucun changement : " + (plan.Rejected.Count > 0 ? "la sélection ne peut pas porter d'article." : "l'article est déjà affecté.")); return; }
        int n = NavSvc.Apply(plan, "Affecter l'article");
        Log($"Article « {reference} » affecté à {n} objet(s).");
    }

    // ---------- navigation ----------

    private void GoTo(string? text)
    {
        if (text == null) { GoToPanel.Search(); Ui.ShowGoToWindow(this); return; }
        GoToPanel.Text = text;
        GoToPanel.Search();
        switch (GoToPanel.Results.Count)
        {
            case 0: Ui.Warn($"Aucun élément trouvé pour « {text} »."); break;
            case 1: GoToPanel.Open(GoToPanel.Results[0]); break;
            default: Ui.ShowGoToWindow(this); break;
        }
    }

    /// <summary>Active le folio de la cible, sélectionne l'entité et centre la vue sur son emplacement. Faux si le folio n'existe plus.</summary>
    public bool NavigateTo(NavigationTarget target)
    {
        var folio = Folios.FirstOrDefault(f => f.FolioId == target.FolioId);
        if (folio == null) return false;
        ActiveFolio = folio;
        if (target.Entity is { } id && Doc.Get<FolioEntity>(id) != null) folio.Selection.Set(new[] { id });
        if (target.Bounds is { } b) folio.ZoomToBounds(b);
        else if (target.Entity is { } e) folio.ZoomToEntity(e);
        else folio.ZoomExtents();
        return true;
    }

    /// <summary>Explorateur : va à la première représentation dessinée de la ligne, sinon à son folio.</summary>
    public bool NavigateToRow(PreviewRow row)
    {
        foreach (var id in row.Entities)
            if (Doc.Get<FolioEntity>(id) != null) return NavigateTo(id);
        if (row.Folio is { } f && Folios.FirstOrDefault(x => x.FolioId == f) is { } vm) { ActiveFolio = vm; return true; }
        Log("Cette ligne n'a pas de représentation dessinée.");
        return false;
    }
}
