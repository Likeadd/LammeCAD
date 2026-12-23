using LammeCAD.Application.Localization;
using System.Data.Common;
using System.Text.Json;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètres de <c>catalog.create</c> (le paramètre nul ouvre la saisie).</summary>
public sealed record CreateCatalogArgs(string Path, string Currency = "");

/// <summary>
/// Paramètre de <c>report.custom.create</c> : titre, source, champs des colonnes (identifiants de <see cref="ReportFields"/> ou <c>attr.nom</c>),
/// tri, regroupement, totaux, fichier où enregistrer la définition (nul : non enregistrée).
/// </summary>
public sealed record CustomReportArgs(string Title, ReportSource Source, IReadOnlyList<string> Fields, string SortField = "", bool Descending = false,
    string GroupBy = "", bool Totals = false, string? SavePath = null);

/// <summary>Rapports, nomenclature, base d'articles, explorateur de données, « Aller à » (F-08, F-09, F-20).</summary>
public sealed partial class MainViewModel
{
    public const string DemoCatalogFile = "articles-demo.vlib";
    public const string StarterCatalogFile = "articles.vlib";
    private static string ReportExportFilter => Text.Get("x.filter.ReportExportFilter");
    private static string CatalogFilter => Text.Get("x.filter.CatalogFilter");
    private static string ArticlesJsonFilter => Text.Get("x.filter.ArticlesJsonFilter");
    private static string ReportJsonFilter => Text.Get("x.filter.ReportJsonFilter");

    public ReportService ReportSvc { get; private set; } = null!;
    public ArticleService ArticleSvc { get; private set; } = null!;
    public EndFolioService EndFolioSvc { get; private set; } = null!;
    public NavigationService NavSvc { get; private set; } = null!;
    public ReportsViewModel ReportPanel { get; private set; } = null!;
    public ExplorerViewModel ExplorerPanel { get; private set; } = null!;
    public GoToViewModel GoToPanel { get; private set; } = null!;
    public CatalogViewModel CatalogPanel { get; private set; } = null!;

    /// <summary>Catalogue d'articles courant (nul = aucun : tous les articles sont « inconnus »).</summary>
    public SqliteArticleCatalog? ArticleCatalog { get; private set; }
    public string ArticleCatalogPath => ArticleCatalog?.Path ?? "";
    public bool IsDemoCatalog => ArticleCatalog != null && string.Equals(Path.GetFileName(ArticleCatalog.Path), DemoCatalogFile, StringComparison.OrdinalIgnoreCase);

    private string ArticleDataDirectory => _opt.LibraryDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD");
    private string ArticleAssetsDirectory => _opt.ArticleAssetsDirectory ?? Path.Combine(AppContext.BaseDirectory, "assets", "articles");
    private string ArticleStartDirectory => _opt.ArticleStartDirectory ?? Path.Combine(AppContext.BaseDirectory, "assets", "articles-start");

    /// <summary>Catalogue de matériel placé à côté de l'exe ; aucun n'est livré (droits des fabricants), l'utilisateur importe les siens. Nul quand la base de départ est imposée (tests) sans catalogue.</summary>
    private string? ArticleCatalogueDirectory => _opt.ArticleCatalogueDirectory
        ?? (_opt.ArticleStartDirectory == null ? Path.Combine(AppContext.BaseDirectory, "assets", "articles-catalogue") : null);
    /// <summary>
    /// À augmenter si un catalogue livrable (accord écrit du fabricant) entre dans <c>assets/articles-catalogue</c> : il est ajouté une fois aux bases
    /// existantes. Dossier absent (cas normal) : rien n'est ajouté ni mémorisé. <c>ShippedAssetsTests</c> interdit tout autre contenu.
    /// </summary>
    private const int ShippedCatalogVersion = 1;

    private void CreateReportServices()
    {
        ReportSvc = new ReportService(Doc, Catalog, Potentials, () => ArticleCatalog);
        ArticleSvc = new ArticleService(Doc, Catalog, () => ArticleCatalog);
        EndFolioSvc = new EndFolioService(Doc, Catalog, Potentials, () => ArticleCatalog);
        CreateDossierServices();
        NavSvc = new NavigationService(Doc, Catalog, Potentials, () => ArticleCatalog);
        CreateCatalogVersionServices();
        CreateCatalogImportServices();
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
        Reg("report.custom.create", "Créer un rapport personnalisé…", R, "F-23", null, p => Guard(() => CreateCustomReport(p)));
        Reg("report.definition.load", "Charger une définition de rapport…", R, "F-23", null, p => Guard(() => LoadReportDefinition(p as string)));
        Reg("report.export", "Exporter le rapport (Excel, CSV, PDF)…", R, "F-23", null, p => Guard(() => ExportReport(p as string)), sep: true);
        Reg("report.insert", "Insérer le rapport dans des folios", R, "F-08", null, p => Guard(() => InsertReport(p is true)));
        Reg("report.endfolios.generate", "Générer les folios de fin de dossier…", R, "F-08", null, p => Guard(() => GenerateEndFolios(p, update: false)), sep: true);
        Reg("report.endfolios.update", "Mettre à jour les folios générés", R, "F-08", null, p => Guard(() => GenerateEndFolios(p, update: true)),
            _ => Doc.Folios.Any(EndFolioGenerator.IsGeneratedFolio));
        Reg("report.bom.reference", "Mémoriser la nomenclature comme référence", R, "F-08", null, _ => Guard(() => { ReportPanel.StoreReference(); Log(ReportPanel.DiffSummary); }), sep: true);
        Reg("report.bom.compare", "Comparer la nomenclature à la référence", R, "F-08", null, _ => Guard(CompareBom));

        Reg("window.catalog", "Catalogue d'articles…", C, "F-09", null, _ => Guard(() => { CatalogPanel.Refresh(); Ui.ShowCatalogWindow(this); }));
        Reg("catalog.open", "Ouvrir une base d'articles…", C, "F-09", null, p => Guard(() => OpenCatalog(p as string)), sep: true);
        Reg("catalog.create", "Nouvelle base d'articles…", C, "F-09", null, p => Guard(() => CreateCatalog(p as CreateCatalogArgs)));
        Reg("catalog.demo", "Construire la base de démonstration (données fictives)", C, "F-09", null, _ => Guard(() => BuildDemoCatalog(askFirst: false)));
        Reg("catalog.starter", "Charger la base d'articles de départ", C, "F-09", null, _ => Guard(() => BuildStarterCatalog(addMissing: true)));
        Reg("catalog.new", "Nouvel article…", C, "F-09", null, p => Guard(() => EditArticle(p, creating: true)), _ => ArticleCatalog != null, sep: true);
        Reg("catalog.edit", "Modifier l'article…", C, "F-09", null, p => Guard(() => EditArticle(p, creating: false)), _ => ArticleCatalog != null);
        Reg("catalog.delete", "Supprimer l'article", C, "F-09", null, p => Guard(() => DeleteArticle(p as string)), _ => ArticleCatalog != null);
        Reg("catalog.duplicate", "Dupliquer l'article", C, "F-09", null, p => Guard(() => DuplicateArticle(p as string)), _ => ArticleCatalog != null);
        Reg("catalog.import", "Importer des articles (JSON)…", C, "F-09", null, p => Guard(() => ImportArticles(p as string)), _ => ArticleCatalog != null, sep: true);
        Reg("catalog.export", "Exporter les articles (JSON)…", C, "F-09", null, p => Guard(() => ExportArticles(p as string)), _ => ArticleCatalog != null);
        Reg("catalog.check", "Vérifier les articles du projet", C, "F-09", null, _ => Guard(CheckArticles), null, sep: true);
        Reg("library.update", "Mettre à jour depuis le catalogue…", C, "F-09", null, p => Guard(() => UpdateFromCatalog(p is true)), _ => ArticleCatalog != null);
        Reg("catalog.channels", "Lier les symboles aux canaux (lecture seule)", C, "F-09", null, _ => Guard(LinkChannels));

        Reg("component.article.assign", "Affecter un article à la sélection…", "Composants", "F-09", null, p => Guard(() => AssignArticle(p as string)), _ => SelectionIds().Count > 0);

        Reg("window.data.explorer", "Explorateur de données…", W, "F-20", null, _ => Guard(() => { ExplorerPanel.Refresh(); Ui.ShowExplorerWindow(this); }), null, sep: true);
        Reg("window.goto", "Aller à…", W, "F-20", "Ctrl+G", p => Guard(() => GoTo(p as string)));
        RegisterCatalogVersionCommands();
        RegisterCatalogImportCommands();
        RegisterConnectivityCommands();
        RegisterCoherenceCommands();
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
        catch (LibraryValidationException ex) { Report(Text.Get("mvm-reports.046") + ex.Message); }
        catch (ProjectCorruptedException ex) { Report(Text.Get("mvm-reports.045") + ex.Message); }
        catch (JsonException ex) { Report(Text.Get("mvm-reports.044") + ex.Message); }
        catch (FileNotFoundException ex) { Report(Text.Get("mvm-reports.043") + ex.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report(Text.Get("mvm-reports.042") + ex.Message); }
        catch (DbException ex) { Report(Text.Get("mvm-reports.041") + ex.Message); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException) { Report(ex.Message); }
        Registry.MarkFailed();   // la commande a échoué : relecture arrêtée, rien d'enregistré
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
            case string key: if (!ReportPanel.Select(key)) throw new InvalidOperationException(Text.Format("mvm-reports.040", key)); break;
            default: ReportPanel.Run(); break;
        }
        Ui.ShowReportsWindow(this);
    }

    /// <summary>Clé d'une définition personnalisée : « custom. » + titre en minuscules ASCII (autres caractères → « - »).</summary>
    internal static string CustomReportKey(string title)
    {
        var folded = new string(title.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        var slug = new string(folded.ToLowerInvariant().Select(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) ? c : '-').ToArray()).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        if (slug.Length > 50) slug = slug[..50].TrimEnd('-');
        return "custom." + (slug.Length > 0 ? slug : "rapport");
    }

    /// <summary>Définition construite d'après <paramref name="a"/> ; invalide → <see cref="ArgumentException"/> (message de <see cref="ReportDefinition.Error"/>).</summary>
    public static ReportDefinition BuildCustomReport(CustomReportArgs a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var def = new ReportDefinition
        {
            Key = CustomReportKey(a.Title), Title = a.Title.Trim(), Source = a.Source,
            Columns = a.Fields.Where(f => f.Trim().Length > 0).Select(f => new ReportColumn(f.Trim(),
                Aggregate: a.Totals && ReportFields.Kind(a.Source, f.Trim()) is FieldKind.Quantity or FieldKind.Currency or FieldKind.Integer or FieldKind.Decimal ? ReportAggregate.Sum : ReportAggregate.None)).ToValueList(),
            Sort = a.SortField.Trim().Length > 0 ? ValueList.Of(new ReportSort(a.SortField.Trim(), a.Descending)) : default,
            GroupBy = a.GroupBy.Trim(), Totals = a.Totals,
        };
        return def.Error() is { } e ? throw new ArgumentException(Text.Format("customreport.invalid", e)) : def;
    }

    private void CreateCustomReport(object? p)
    {
        var args = p as CustomReportArgs;
        if (args == null)
        {
            // 1) titre et source
            var sources = Enum.GetValues<ReportSource>().ToList();
            string SourceLabel(ReportSource s) => Text.Get("customreport.source." + s.ToString().ToLowerInvariant());
            string title = Text.Get("customreport.defaulttitle"), source = SourceLabel(ReportSource.Components);
            var first = new List<FormField>
            {
                new(Text.Get("customreport.f.title"), () => title, v => title = v),
                new(Text.Get("customreport.f.source"), () => source, v => source = v, sources.Select(SourceLabel).ToList()),
            };
            if (!Ui.EditForm(Text.Get("cmd.report.custom.create"), first, () => title.Trim().Length == 0 ? Text.Get("customreport.f.title") : null)) return;
            var src = sources.FirstOrDefault(s => SourceLabel(s) == source);
            // 2) colonnes, tri, regroupement, totaux
            var fields = ReportFields.For(src);
            string FieldLabel(ReportField f) => $"{f.Header} ({f.Id})";
            var none = Text.Get("customreport.none");
            var choices = new[] { none }.Concat(fields.Select(FieldLabel)).ToList();
            string cols = string.Join(", ", fields.Select(f => f.Id)), sort = none, group = none, desc = Text.Get("customreport.no"), totals = Text.Get("customreport.no");
            var yesNo = new[] { Text.Get("customreport.no"), Text.Get("customreport.yes") };
            var second = new List<FormField>
            {
                new(Text.Get("customreport.f.columns"), () => cols, v => cols = v),
                new(Text.Get("customreport.f.sort"), () => sort, v => sort = v, choices),
                new(Text.Get("customreport.f.desc"), () => desc, v => desc = v, yesNo),
                new(Text.Get("customreport.f.group"), () => group, v => group = v, choices),
                new(Text.Get("customreport.f.totals"), () => totals, v => totals = v, yesNo),
            };
            string Id(string label) => fields.FirstOrDefault(f => FieldLabel(f) == label)?.Id ?? "";
            CustomReportArgs Make() => new(title, src, cols.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Id(sort),
                desc == yesNo[1], Id(group), totals == yesNo[1]);
            string? Validate()
            {
                try { BuildCustomReport(Make()); return null; }
                catch (ArgumentException ex) { return ex.Message; }
            }
            if (!Ui.EditForm(Text.Get("cmd.report.custom.create"), second, Validate)) return;
            var save = Ui.AskYesNo(Text.Get("customreport.ask.save")) ? Ui.PickSaveFile(ReportJsonFilter, Text.Get("customreport.save.title"), ".json", CustomReportKey(title)) : null;
            args = Make() with { SavePath = save };
        }
        var def = BuildCustomReport(args);
        if (args.SavePath != null)
        {
            ReportDefinitionStore.Write(args.SavePath, def);
            Log(Text.Format("customreport.saved", args.SavePath));
        }
        ReportPanel.AddLoaded(def);
        Log(Text.Format("customreport.done", def.Title, def.Columns.Count, ReportPanel.Table?.Rows.Count ?? 0));
        Ui.ShowReportsWindow(this);
    }

    private void LoadReportDefinition(string? path)
    {
        path ??= Ui.PickOpenFile(ReportJsonFilter, Text.Get("mvm-reports.039"));
        if (path == null) return;
        var def = ReportDefinitionStore.Read(path);
        ReportPanel.AddLoaded(def);
        Log(Text.Format("mvm-reports.038", def.Title, def.Key));
        Ui.ShowReportsWindow(this);
    }

    private void ExportReport(string? path)
    {
        if (ReportPanel.Table == null) ReportPanel.Run();
        var table = ReportPanel.Table!;
        path ??= Ui.PickSaveFile(ReportExportFilter, Text.Get("mvm-reports.037"), ".xlsx", table.Key);
        if (path == null) return;
        var currency = ArticleCatalog?.Currency ?? "";
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) ReportExport.WriteCsv(table, path, currency);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) ReportExport.WritePdf(table, path, currency);
        else ReportExport.WriteExcel(table, path, currency);
        Log(Text.Format("mvm-reports.036", path, table.Rows.Count));
    }

    private void InsertReport(bool confirmed)
    {
        var def = ReportPanel.Definition;
        var plan = ReportSvc.PlanFolios(def);
        if (plan.IsEmpty) { Log(Text.Format("mvm-reports.035", def.Title)); return; }
        if (!confirmed && !Ui.AskYesNo(Text.Format("mvm-reports.034", def.Title, plan.Added.Count, plan.Updated.Count, plan.Removed.Count)
            + Environment.NewLine + Environment.NewLine + ReportTexts.RegenerationWarning, warning: true)) return;
        int n = ReportSvc.GenerateFolios(def);
        Log(Text.Format("mvm-reports.033", def.Title, n, ReportTexts.RegenerationWarning));
    }

    // ---------- folios de fin de dossier (P20/b) ----------

    private string EndGroupLabel(string group)
    {
        var l = EndFolioService.Labels();
        return EndFolioMarks.KindOf(group) switch
        {
            EndFolioKind.Cover => l.Cover,
            EndFolioKind.Summary => l.Summary,
            EndFolioKind.Bom => l.Bom,
            EndFolioKind.Cables => l.Cables,
            EndFolioKind.Wires => l.Wires,
            _ => EndFolioMarks.BaseOf(group).StartsWith("terminal:", StringComparison.Ordinal) && Guid.TryParse(EndFolioMarks.BaseOf(group)["terminal:".Length..], out var g)
                 && Doc.Get<TerminalStrip>(new EntityId(g)) is { } strip ? $"{l.TerminalPlan} {strip.Tag}".TrimEnd() : l.TerminalPlan,
        };
    }

    /// <summary>Génération (formulaire si aucun paramètre) ou mise à jour ; refus explicite des folios modifiés à la main, détachement sur confirmation.</summary>
    private void GenerateEndFolios(object? p, bool update)
    {
        EndFolioRequest request;
        if (p is EndFolioRequest given) request = given with { Update = update };
        else if (update)
        {
            if (!Doc.Folios.Any(EndFolioGenerator.IsGeneratedFolio)) { Log(Text.Get("p20b.log.none")); return; }
            request = new EndFolioRequest(EndFolioRequest.AllKinds, Update: true);
        }
        else
        {
            var draft = new EndFolioDraft(Doc);
            if (!Form(Text.Get("p20b.form.title"), draft.Fields, draft.Apply, out request)) return;
        }

        var outcome = EndFolioSvc.Generate(request);
        if (outcome.Result.IsRefused)
        {
            var lines = string.Join(Environment.NewLine, outcome.Result.Blocked.Select(m =>
                Text.Format("p20b.modified.line", m.Number, EndGroupLabel(m.Group), Text.Get("p20b.reason." + m.Reason))));
            if (request.Detach || !Ui.AskYesNo(Text.Format("p20b.detach.ask", lines), warning: true))
            {
                Report(Text.Get("p20b.refuse") + Environment.NewLine + lines);
                return;
            }
            outcome = EndFolioSvc.Generate(request with { Detach = true });
        }
        if (outcome.Result.Detached.Count > 0) Log(Text.Format("p20b.log.detached", outcome.Result.Detached.Count));
        if (outcome.Result.PlacedAtEnd) Log(Text.Get("p20b.log.atend"));
        if (outcome.Result.Skipped.Count > 0) Log(Text.Format("p20b.log.skipped", string.Join(", ", outcome.Result.Skipped.Select(EndGroupLabel))));
        Log(outcome.Changes == 0
            ? Text.Format("p20b.log.uptodate", outcome.Result.Folios.Count)
            : Text.Format("p20b.log.done", outcome.Changes, outcome.Result.Folios.Count));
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
        Log(Text.Format("mvm-reports.032", catalog.Path, catalog.Count) + (IsDemoCatalog ? " " + ReportTexts.DemoNotice : ""));
        if (catalog.EtimWarning.Length > 0) Log(Text.Format("etim.warn.db", catalog.EtimWarning));
        if (catalog.ReadOnlyReason is { } why) Report(why);   // méta de schéma illisible : consultation seule, refus explicite
    }

    /// <summary>À appeler après toute modification du catalogue : l'explorateur et les panneaux sont reconstruits.</summary>
    private void ArticleCatalogChanged()
    {
        _equipment = null;
        _equipmentSelector = null;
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
        if (path.Length > 0 && File.Exists(path))
        {
            var current = SqliteArticleCatalog.Open(path);
            bool starter = string.Equals(Path.GetFullPath(path), Path.GetFullPath(Path.Combine(ArticleDataDirectory, StarterCatalogFile)), StringComparison.OrdinalIgnoreCase);
            if (starter && Settings.ShippedCatalogVersion < ShippedCatalogVersion) AddMissingArticles(current, start: false);
            SetArticleCatalog(current);
            return;
        }
        var demo = Path.Combine(ArticleDataDirectory, DemoCatalogFile);
        if (File.Exists(demo)) { SetArticleCatalog(SqliteArticleCatalog.Open(demo)); return; }
        if (File.Exists(Path.Combine(ArticleDataDirectory, StarterCatalogFile)) || Directory.Exists(ArticleStartDirectory)) { BuildStarterCatalog(); return; }
        if (Settings.ArticleDemoDeclined || !Directory.Exists(ArticleAssetsDirectory)) return;
        if (Ui.AskYesNo(Text.Get("mvm-reports.031") + Environment.NewLine + ReportTexts.DemoNotice)) BuildDemoCatalog(askFirst: false);
        else { Settings.ArticleDemoDeclined = true; SaveSettings(); }
    });

    /// <summary>Ouvre la base de départ (<c>articles.vlib</c>) ; elle est construite une fois depuis assets/articles-start (livré vide), jamais écrasée ensuite.</summary>
    private void BuildStarterCatalog() => BuildStarterCatalog(addMissing: false);

    /// <param name="addMissing">
    /// Commande explicite : une base déjà construite reçoit les références de départ qu'elle n'a pas encore (nouvelles versions de l'application),
    /// sans jamais modifier un article existant ; au démarrage, rien n'est ajouté (un article supprimé par l'utilisateur ne revient pas).
    /// </param>
    private void BuildStarterCatalog(bool addMissing)
    {
        var vlib = Path.Combine(ArticleDataDirectory, StarterCatalogFile);
        if (File.Exists(vlib))
        {
            var existing = SqliteArticleCatalog.Open(vlib);
            if (addMissing || Settings.ShippedCatalogVersion < ShippedCatalogVersion) AddMissingArticles(existing, start: addMissing);
            SetArticleCatalog(existing);
            return;
        }
        if (!Directory.Exists(ArticleStartDirectory)) throw new InvalidOperationException(Text.Format("p19.db.starter.missing", ArticleStartDirectory));
        Directory.CreateDirectory(ArticleDataDirectory);
        // construite à côté puis déplacée sans écrasement : deux premiers lancements simultanés n'écrasent jamais la base de l'autre
        var building = vlib + "." + Guid.NewGuid().ToString("N") + ".building";
        try
        {
            ArticleLibrary.BuildFromFolder(ArticleStartDirectory, building);
            try { File.Move(building, vlib, overwrite: false); }
            catch (IOException) when (File.Exists(vlib)) { /* l'autre instance l'a construite la première : sa base est gardée */ }
        }
        finally { if (File.Exists(building)) File.Delete(building); }
        var built = SqliteArticleCatalog.Open(vlib);
        AddMissingArticles(built, start: false);
        SetArticleCatalog(built);
        Log(ArticleCatalog!.Count == 0 ? Text.Get("p19.db.starter.empty") : Text.Format("p19.db.starter.built", ArticleCatalog.Count));
    }

    /// <summary>
    /// Ajoute à la base les références livrées qu'elle n'a pas encore (catalogue de matériel, et base de départ si <paramref name="start"/>),
    /// en une seule version annulable du catalogue. Aucun article existant n'est modifié.
    /// </summary>
    private void AddMissingArticles(SqliteArticleCatalog catalog, bool start)
    {
        var folders = new[] { start ? ArticleStartDirectory : null, ArticleCatalogueDirectory }.Where(Directory.Exists).ToList();
        if (folders.Count == 0 || catalog.IsReadOnly) return;
        var missing = folders.SelectMany(d => Directory.EnumerateFiles(d!, "*.json").Where(f => !f.EndsWith(".mapping.json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            .SelectMany(f => ArticleLibrary.ReadJsonFile(f).Articles)
            .Where(a => catalog.Find(a.Reference) == null).GroupBy(a => a.Key).Select(g => g.First()).ToList();
        if (missing.Count > 0)
            catalog.UpsertMany(missing, missing.Select(_ => (Article?)null).ToList(), new CatalogVersionInfo(CatalogChangeKind.ImportJson, Text.Get("p19.db.starter.merge.label")));
        if (Directory.Exists(ArticleCatalogueDirectory)) Settings.ShippedCatalogVersion = ShippedCatalogVersion;
        Log(Text.Format("p19.db.starter.merged", missing.Count));
    }

    private void BuildDemoCatalog(bool askFirst)
    {
        if (askFirst && !Ui.AskYesNo(Text.Get("mvm-reports.030") + ReportTexts.DemoNotice)) return;
        Directory.CreateDirectory(ArticleDataDirectory);
        SetArticleCatalog(ArticleLibrary.BuildFromFolder(ArticleAssetsDirectory, Path.Combine(ArticleDataDirectory, DemoCatalogFile)));
    }

    private void OpenCatalog(string? path)
    {
        path ??= Ui.PickOpenFile(CatalogFilter, Text.Get("mvm-reports.029"));
        if (path == null) return;
        SetArticleCatalog(SqliteArticleCatalog.Open(path));
    }

    private void CreateCatalog(CreateCatalogArgs? args)
    {
        var path = args?.Path ?? Ui.PickSaveFile(CatalogFilter, Text.Get("mvm-reports.028"), ".vlib", "articles");
        if (path == null) return;
        var currency = args?.Currency ?? Ui.PromptText(Text.Get("mvm-reports.028"), Text.Get("mvm-reports.027"), "EUR");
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
            Log(Text.Format("mvm-reports.024", given.Reference));
            return;
        }
        var key = creating ? null : p as string ?? CatalogPanel.Selected?.Reference;
        var existing = key != null ? cat.Find(key) : null;
        if (!creating && existing == null) throw new InvalidOperationException(Text.Get("mvm-reports.023"));
        var draft = ArticleDraft.From(existing);
        if (!Form(Text.Get("reportwindows.010"), draft.Fields, () =>
        {
            var a = draft.Apply(existing);
            if (existing != null && a.Key != existing.Key) throw new ArgumentException(Text.Get("mvm-reports.026"));
            if (existing == null && cat.Find(a.Reference) != null) throw new ArgumentException(Text.Format("mvm-reports.025", a.Reference));
            return a;
        }, out var article)) return;
        cat.Upsert(article);
        ArticleCatalogChanged();
        Log(Text.Format("mvm-reports.024", article.Reference));
    }

    private void DeleteArticle(string? reference)
    {
        var cat = RequireCatalog();
        reference ??= CatalogPanel.Selected?.Reference ?? throw new InvalidOperationException(Text.Get("mvm-reports.023"));
        if (cat.Find(reference) == null) throw new InvalidOperationException(Text.Format("mvm-reports.022", reference));
        if (!Ui.AskYesNo(Text.Format("mvm-reports.021", reference), warning: true)) return;
        cat.Remove(reference);
        ArticleCatalogChanged();
        Log(Text.Format("mvm-reports.020", reference));
    }

    /// <summary>Duplique l'article (sélection du catalogue ou référence donnée) sous une référence libre ; retourne la nouvelle référence.</summary>
    internal string DuplicateArticle(string? reference)
    {
        var cat = RequireCatalog();
        reference ??= CatalogPanel.Selected?.Reference ?? throw new InvalidOperationException(Text.Get("mvm-reports.023"));
        var source = cat.Find(reference) ?? throw new InvalidOperationException(Text.Format("mvm-reports.022", reference));
        var copy = cat.Upsert(ArticleCopies.Next(cat, source));
        ArticleCatalogChanged();
        Log(Text.Format("p19.db.duplicated", source.Reference, copy.Reference));
        return copy.Reference;
    }

    private void ImportArticles(string? path)
    {
        RequireCatalog();
        path ??= Ui.PickOpenFile(ArticlesJsonFilter, Text.Get("mvm-reports.019"));
        if (path == null) return;
        ImportArticlesPreview(path);
    }

    private void ExportArticles(string? path)
    {
        var cat = RequireCatalog();
        path ??= Ui.PickSaveFile(ArticlesJsonFilter, Text.Get("mvm-reports.017"), ".json", "articles");
        if (path == null) return;
        ArticleLibrary.WriteJsonFile(path, cat.ToFile());
        Log(Text.Format("mvm-reports.016", cat.Count, path));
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
            if (plan.Changes.Count > 12) lines.Add(Text.Format("mvm-power.011", plan.Changes.Count - 12));
            if (!Ui.AskYesNo(Text.Format("mvm-reports.015", plan.Changes.Count) + Environment.NewLine + string.Join(Environment.NewLine, lines)
                + Environment.NewLine + Environment.NewLine + Text.Get("mvm-reports.014"))) return;
        }
        int n = CatalogPanel.ApplyUpdate();
        Log(Text.Format("mvm-reports.013", n));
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
        if (rows.Count == 0) throw new InvalidOperationException(Text.Get("mvm-reports.012"));
        var initial = CatalogPanel.Selected?.Reference ?? "";
        if (reference == null && CompatibleArticles(rows) is { Count: > 0 } compatible
            && Ui.AskYesNo(Text.Format("p15.l5b.assign.compatible", compatible.Count, string.Join(", ", compatible.Take(8).Select(a => a.Reference)))))
            initial = compatible[0].Reference;
        reference ??= Ui.PromptText(Text.Get("mvm-reports.011"), Text.Get("mvm-reports.010"), initial);
        if (reference == null) return;
        reference = OfferAssociates(reference);
        var plan = NavSvc.PlanBulkEdit(rows, BulkEdit.Article, reference);
        foreach (var w in plan.Warnings) Log(Text.Get("mvm-reports.009") + w);
        foreach (var r in plan.Rejected) Log(Text.Format("mvm-reports.008", SubjectName(r.Entity), ReportTexts.Reason(r.Reason), r.Detail).TrimEnd());
        if (plan.IsEmpty) { Ui.Warn(Text.Get("mvm-reports.007") + (plan.Rejected.Count > 0 ? Text.Get("mvm-reports.006") : Text.Get("mvm-reports.005"))); return; }
        int n;
        using (var tx = Doc.Begin(Text.Get("mvm-reports.004")))
        {
            n = NavSvc.Apply(plan, Text.Get("mvm-reports.004"));
            Automation.SyncReferences(plan.Changes.Select(c => c.Entity).ToHashSet());
            tx.Commit();
        }
        Log(Text.Format("mvm-reports.003", reference, n));
    }

    // ---------- navigation ----------

    private void GoTo(string? text)
    {
        if (text == null) { GoToPanel.Search(); Ui.ShowGoToWindow(this); return; }
        GoToPanel.Text = text;
        GoToPanel.Search();
        switch (GoToPanel.Results.Count)
        {
            case 0: Ui.Warn(Text.Format("mvm-reports.002", text)); break;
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
        Log(Text.Get("mvm-reports.001"));
        return false;
    }
}
