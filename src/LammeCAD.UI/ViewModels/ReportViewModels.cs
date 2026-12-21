using L10n = LammeCAD.Application.Localization.Text;
using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne d'aperçu (rapport ou explorateur) : textes affichés, nature (groupe, sous-total, total), drapeaux et entités citées.</summary>
public sealed record PreviewRow(IReadOnlyList<string> Cells, ExportRowKind Kind, bool IsError, bool IsWarning, IReadOnlyList<EntityId> Entities, EntityId? Folio = null)
{
    public bool IsSummary => Kind != ExportRowKind.Data;
    public EntityId? Primary => Entities.Count > 0 ? Entities[0] : null;
}

public sealed record DiffRow(string Reference, string Kind, string OldQuantity, string NewQuantity, string DeltaTotal, string Tags);

/// <summary>Textes partagés (l'interface est en français).</summary>
public static class ReportTexts
{
    public static string RegenerationWarning => L10n.Get("reporttexts.RegenerationWarning");
    public static string StalePlan => L10n.Get("reporttexts.StalePlan");
    public static string DemoNotice => L10n.Get("reporttexts.DemoNotice");
    public static string NoCatalog => L10n.Get("reporttexts.NoCatalog");
    public static string CatalogChangeNotice => L10n.Get("reporttexts.CatalogChangeNotice");

    // Affichage à l'écran : culture de l'interface (« 0,00 » en français) ; les exports gardent leur format invariant.
    public static string Money(decimal v) => v.ToString("0.00", L10n.Current);
    public static string Qty(decimal v) => v.ToString("0.###", L10n.Current);

    /// <summary>Texte d'une cellule à l'écran : un nombre (écrit au format invariant par le rapport) prend le séparateur décimal de l'interface.</summary>
    public static string Cell(string text, decimal? number) =>
        number == null ? text : text.Replace(".", L10n.Current.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);

    public static string Reason(BulkEditRejection r) => r switch
    {
        BulkEditRejection.Missing => L10n.Get("reportvms.071"), BulkEditRejection.NotEditable => L10n.Get("reportvms.070"),
        BulkEditRejection.Locked => L10n.Get("reportvms.069"), BulkEditRejection.InvalidValue => L10n.Get("reportvms.068"), BulkEditRejection.AmbiguousTag => L10n.Get("reportvms.067"), _ => r.ToString(),
    };

    public static string IssueKind(ArticleIssueKind k) => k switch
    {
        ArticleIssueKind.InvalidArticleRef => L10n.Get("reportvms.066"), ArticleIssueKind.UnknownArticle => L10n.Get("reportvms.065"), ArticleIssueKind.ObsoleteArticle => L10n.Get("reportvms.064"),
        ArticleIssueKind.UnknownAccessory => L10n.Get("reportvms.063"), ArticleIssueKind.ReplacementUnknown => L10n.Get("reportvms.062"), ArticleIssueKind.ReplacementCycle => L10n.Get("reportvms.061"),
        ArticleIssueKind.ReplacementMissing => L10n.Get("reportvms.060"), ArticleIssueKind.SymbolWithoutChannel => L10n.Get("reportvms.059"), ArticleIssueKind.ArticleConflict => L10n.Get("reportvms.058"),
        ArticleIssueKind.QuantityOutOfRange => L10n.Get("reportvms.057"), _ => k.ToString(),
    };
}

/// <summary>Panneau « Rapports » : modèle ou définition chargée, aperçu en grille, comparaison de nomenclature.</summary>
public sealed class ReportsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private ReportDefinition _definition = ReportTemplates.Bom;
    private ReportTable? _table;
    private string _status = "";
    private string _diffSummary = "";
    private IReadOnlyList<string> _headers = Array.Empty<string>();

    public ReportsViewModel(MainViewModel main) { _main = main; }

    public IReadOnlyList<ReportDefinition> Templates => ReportTemplates.All;
    /// <summary>Définitions <c>lammecad-report/1</c> chargées depuis un fichier (session).</summary>
    public ObservableCollection<ReportDefinition> Loaded { get; } = new();
    public ReportDefinition Definition { get => _definition; private set => SetProperty(ref _definition, value); }
    public ReportTable? Table { get => _table; private set => SetProperty(ref _table, value); }
    public IReadOnlyList<string> Headers { get => _headers; private set => SetProperty(ref _headers, value); }
    public ObservableCollection<PreviewRow> Rows { get; } = new();
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Notice => _main.IsDemoCatalog ? ReportTexts.DemoNotice : _main.ArticleCatalog == null ? ReportTexts.NoCatalog : "";
    public string Warning => ReportTexts.RegenerationWarning;

    // ---------- rapport ----------

    public bool Select(string key)
    {
        var d = ReportTemplates.Find(key) ?? Loaded.FirstOrDefault(x => x.Key == key);
        if (d == null) return false;
        Select(d);
        return true;
    }

    public void Select(ReportDefinition d)
    {
        Definition = d;
        Run();
    }

    public void AddLoaded(ReportDefinition d)
    {
        var old = Loaded.FirstOrDefault(x => x.Key == d.Key);
        if (old != null) Loaded.Remove(old);
        Loaded.Add(d);
        Select(d);
    }

    /// <summary>Recalcule le rapport sur l'état courant du document.</summary>
    public void Run()
    {
        var table = _main.ReportSvc.Run(_definition);
        var export = ReportExport.From(table, _main.ArticleCatalog?.Currency ?? "");
        Table = table;
        Headers = export.Headers;
        Rows.Clear();
        foreach (var r in export.Rows) Rows.Add(new PreviewRow(r.Cells.Select(c => ReportTexts.Cell(c.Text, c.Number)).ToList(), r.Kind, r.Error, r.Warning, Array.Empty<EntityId>()));
        int errors = Rows.Count(r => r.IsError), warnings = Rows.Count(r => r.IsWarning && !r.IsError);
        Status = L10n.Format("reportvms.056", table.Title, table.Rows.Count) + (errors > 0 ? L10n.Format("reportvms.055", errors) : "") + (warnings > 0 ? L10n.Format("reportvms.054", warnings) : "") + ".";
        OnPropertyChanged(nameof(Notice));
    }

    // ---------- comparaison de nomenclature ----------

    public Bom? Reference { get; private set; }
    public ObservableCollection<DiffRow> Diff { get; } = new();
    public string DiffSummary { get => _diffSummary; private set => SetProperty(ref _diffSummary, value); }

    public void StoreReference()
    {
        Reference = _main.ReportSvc.BuildBom();
        Diff.Clear();
        DiffSummary = L10n.Format("reportvms.053", Reference.Lines.Count, ReportTexts.Money(Reference.Total), Reference.Currency).TrimEnd();
    }

    public void Compare()
    {
        if (Reference == null) throw new InvalidOperationException(L10n.Get("reportvms.052"));
        var diff = _main.ReportSvc.CompareTo(Reference);
        Diff.Clear();
        foreach (var l in diff.Lines)
            Diff.Add(new DiffRow(l.Reference, l.Kind switch { BomChangeKind.Added => L10n.Get("reportvms.051"), BomChangeKind.Removed => L10n.Get("reportvms.050"), _ => L10n.Get("reportvms.049") },
                ReportTexts.Qty(l.OldQuantity), ReportTexts.Qty(l.NewQuantity), ReportTexts.Money(l.DeltaTotal),
                string.Join(" ", l.TagsAdded.Select(t => "+" + t).Concat(l.TagsRemoved.Select(t => "-" + t)))));
        DiffSummary = diff.IsEmpty ? L10n.Get("reportvms.048")
            : L10n.Format("reportvms.047", diff.Lines.Count, ReportTexts.Money(diff.OldTotal), ReportTexts.Money(diff.NewTotal), ReportTexts.Money(diff.DeltaTotal), Reference.Currency);
    }
}

/// <summary>Explorateur de données : listes, recherche, tri, navigation et modification en masse (aperçu puis application).</summary>
public sealed class ExplorerViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private ExplorerList _list = ExplorerList.Components;
    private string _search = "", _status = "", _bulkField = BulkEdit.Tag, _bulkValue = "";
    private string? _sortField;
    private bool _sortDescending;
    private IReadOnlyList<string> _headers = Array.Empty<string>();
    private BulkEditPlan? _plan;

    public ExplorerViewModel(MainViewModel main) { _main = main; }

    public static IReadOnlyList<ExplorerList> Lists { get; } = Enum.GetValues<ExplorerList>();
    public static string Label(ExplorerList l) => l switch
    {
        ExplorerList.Components => L10n.Get("reportvms.046"), ExplorerList.Terminals => L10n.Get("importwindow.036"), ExplorerList.Cables => L10n.Get("importwindow.035"), ExplorerList.Wires => L10n.Get("reportvms.045"),
        ExplorerList.Signals => L10n.Get("reportvms.044"), ExplorerList.Io => L10n.Get("reportvms.043"), _ => l.ToString(),
    };

    public IReadOnlyList<string> BulkFields { get; } = BulkEdit.Fields;
    public ExplorerList SelectedList { get => _list; set { if (SetProperty(ref _list, value)) { _sortField = null; Refresh(); } } }
    public string Search { get => _search; set { if (SetProperty(ref _search, value)) Refresh(); } }
    public IReadOnlyList<string> Headers { get => _headers; private set => SetProperty(ref _headers, value); }
    public ObservableCollection<PreviewRow> Rows { get; } = new();
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public IReadOnlyList<PreviewRow> SelectedRows { get; set; } = Array.Empty<PreviewRow>();

    public string BulkField { get => _bulkField; set => SetProperty(ref _bulkField, value); }
    public string BulkValue { get => _bulkValue; set => SetProperty(ref _bulkValue, value); }
    public BulkEditPlan? Plan { get => _plan; private set => SetProperty(ref _plan, value); }
    public ObservableCollection<string> PlanLines { get; } = new();

    /// <summary>Trie par la colonne <paramref name="column"/> (un second appel inverse l'ordre).</summary>
    public void SortBy(int column)
    {
        var view = DataExplorerModel.DefaultView(_list);
        if (column < 0 || column >= view.Columns.Count) return;
        var field = view.Columns[column].Field;
        _sortDescending = _sortField == field && !_sortDescending;
        _sortField = field;
        Refresh();
    }

    public void Refresh()
    {
        var view = DataExplorerModel.DefaultView(_list);
        if (_sortField != null) view = view with { Sort = ValueList.Of(new ReportSort(_sortField, _sortDescending)) };
        var table = _main.NavSvc.Explorer.View(_list, view, _search);
        Headers = table.Columns.Select(c => c.Header).ToList();
        Rows.Clear();
        foreach (var r in table.Rows)
            Rows.Add(new PreviewRow(r.Cells.Select(c => ReportTexts.Cell(c.Text, c.Number)).ToList(), ExportRowKind.Data, (r.Flags & ReportRowFlags.Error) != 0,
                (r.Flags & (ReportRowFlags.Warning | ReportRowFlags.Unknown | ReportRowFlags.Obsolete)) != 0, r.Entities.ToList(), r.Folio));
        Status = L10n.Format("reportvms.042", Label(_list), Rows.Count);
    }

    /// <summary>Double-clic : va au folio / à l'entité de la ligne. Faux si rien n'est dessiné.</summary>
    public bool Open(PreviewRow row)
    {
        bool ok = _main.NavigateToRow(row);
        if (!ok) Status = L10n.Get("mvm-reports.001");
        return ok;
    }

    // ---------- modification en masse ----------

    public void PlanBulk()
    {
        Plan = null;
        PlanLines.Clear();
        if (SelectedRows.Count == 0) { Status = L10n.Get("reportvms.041"); return; }
        var field = (_bulkField ?? "").Trim();
        if (BulkEdit.ReservedAttributes.Any(r => string.Equals(BulkEdit.AttributePrefix + r, field, StringComparison.OrdinalIgnoreCase)))
        {
            Status = L10n.Format("reportvms.040", field);
            return;
        }
        if (!BulkEdit.IsField(field)) { Status = L10n.Format("reportvms.039", field, string.Join(", ", BulkEdit.Fields)); return; }
        var plan = _main.NavSvc.PlanBulkEdit(SelectedRows.Select(r => r.Primary).Where(i => i != null).Select(i => i!.Value), field, _bulkValue ?? "");
        Plan = plan;
        PlanLines.Add(L10n.Format("reportvms.038", plan.Changes.Count, field, plan.Rejected.Count));
        foreach (var c in plan.Changes.Take(50)) PlanLines.Add($"  {_main.SubjectName(c.Entity)} : « {c.Old} » → « {c.New} »");
        if (plan.Changes.Count > 50) PlanLines.Add(L10n.Format("mvm-power.011", plan.Changes.Count - 50));
        foreach (var r in plan.Rejected) PlanLines.Add(L10n.Format("reportvms.037", _main.SubjectName(r.Entity), ReportTexts.Reason(r.Reason), r.Detail).TrimEnd());
        foreach (var w in plan.Warnings) PlanLines.Add(L10n.Get("reportvms.036") + w);
        Status = plan.IsEmpty ? L10n.Get("reportvms.035") : L10n.Get("reportvms.034");
    }

    public void ApplyBulk()
    {
        if (_plan == null || _plan.IsEmpty) { Status = L10n.Get("reportvms.033"); return; }
        try
        {
            int n = _main.NavSvc.Apply(_plan);
            _main.Log(L10n.Format("reportvms.032", _plan.Field, n));
            Plan = null;
            PlanLines.Clear();
            Refresh();
            Status = L10n.Format("reportvms.031", n);
        }
        catch (StalePlanException)
        {
            Plan = null;
            PlanLines.Clear();
            Status = ReportTexts.StalePlan;
            _main.Ui.Warn(ReportTexts.StalePlan);
        }
    }
}

public sealed record TargetRow(NavigationTarget Target, string Kind, string Label);

/// <summary>« Aller à » : saisie, liste de cibles, ouverture.</summary>
public sealed class GoToViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _text = "", _status = "";

    public GoToViewModel(MainViewModel main) { _main = main; }

    public string Text { get => _text; set => SetProperty(ref _text, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public ObservableCollection<TargetRow> Results { get; } = new();
    public string Hint => L10n.Get("reportvms.030");

    public static string KindLabel(NavigationKind k) => k switch
    {
        NavigationKind.Folio => L10n.Get("revisionwindow.006"), NavigationKind.Device => L10n.Get("reportvms.029"), NavigationKind.Terminal => L10n.Get("reportvms.028"), NavigationKind.TerminalStrip => L10n.Get("mvm-electrical.028"), NavigationKind.Wire => L10n.Get("electricalvms.002"),
        NavigationKind.Cable => L10n.Get("mvm-electrical.027"), NavigationKind.IoPoint => L10n.Get("reportvms.027"), NavigationKind.OffPage => L10n.Get("reportvms.026"), NavigationKind.Signal => L10n.Get("reportvms.025"), _ => k.ToString(),
    };

    public void Search()
    {
        Results.Clear();
        foreach (var t in _main.NavSvc.Resolve(_text)) Results.Add(new TargetRow(t, KindLabel(t.Kind), t.Label));
        Status = string.IsNullOrWhiteSpace(_text) ? "" : Results.Count == 0 ? L10n.Get("reportvms.024") : L10n.Format("reportvms.023", Results.Count);
    }

    public bool Open(TargetRow row) => _main.NavigateTo(row.Target);
}

public sealed record ArticleRow(string Reference, string Designation, string Manufacturer, string Family, string Supplier, string Unit, string Price, string State, string EtimClass = "")
{
    /// <summary><paramref name="etim"/> : modèle ETIM importé (libellé de la classe) ; nul ou classe inconnue : code seul.</summary>
    public static ArticleRow From(Article a, EtimModel? etim = null) => new(a.Reference, a.Designation, a.Manufacturer, a.Family, a.Supplier, a.Unit == ArticleUnit.Meter ? "m" : L10n.Get("reportvms.022"),
        a.Price is { } p ? ReportTexts.Money(p) : "", a.Obsolete ? L10n.Get("reportvms.002") : "", CatalogViewModel.EtimClassOf(a) is { } c ? (etim ?? EtimModel.Empty).Describe(c) : "");
}

public sealed record ArticleIssueRow(string Kind, string Subject, string Detail);
public sealed record UpdateRow(string Subject, string Old, string New);
public sealed record ChannelRow(string Kind, string Subject, string Article, string Channel, string Count);

/// <summary>Panneau « Catalogue d'articles » : recherche, vérification, plan de mise à jour, liaison des canaux (lecture seule).</summary>
public sealed class CatalogViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _text = "", _family = "", _manufacturer = "", _supplier = "", _status = "", _channelStatus = "", _checkStatus = "", _planStatus = "";
    private bool _includeObsolete = true;
    private string _etimClass = "";
    private ArticleUpdatePlan? _plan;

    public CatalogViewModel(MainViewModel main) { _main = main; }

    // Recherche instantanée : chaque frappe ou changement de filtre relance la recherche (balayage mémoire, pas de bouton).
    public string Text { get => _text; set { if (SetProperty(ref _text, value ?? "")) Search(); } }
    public string Family { get => _family; set { if (SetProperty(ref _family, value ?? "")) Search(); } }
    public string Manufacturer { get => _manufacturer; set { if (SetProperty(ref _manufacturer, value ?? "")) Search(); } }
    public string Supplier { get => _supplier; set { if (SetProperty(ref _supplier, value ?? "")) Search(); } }
    public bool IncludeObsolete { get => _includeObsolete; set { if (SetProperty(ref _includeObsolete, value)) Search(); } }
    /// <summary>Familles et fabricants présents dans la base (valeur vide en tête : tous), pour les filtres.</summary>
    public ObservableCollection<string> Families { get; } = new();
    public ObservableCollection<string> Manufacturers { get; } = new();
    /// <summary>Classe ETIM filtrée (code, ou « code — libellé » tel que proposé par <see cref="EtimClasses"/>) ; vide : toutes.</summary>
    public string EtimClass { get => _etimClass; set { if (SetProperty(ref _etimClass, value ?? "")) Search(); } }
    /// <summary>Classes ETIM présentes dans les articles (« code — libellé » si le modèle importé la connaît ; vide en tête).</summary>
    public ObservableCollection<string> EtimClasses { get; } = new();
    /// <summary>Message d'état du modèle ETIM : « aucun modèle importé » ou effectif et fichier.</summary>
    public string EtimNotice => _main.ArticleCatalog is not { } c ? "" : c.Etim.IsEmpty ? L10n.Get("etim.none") : L10n.Format("etim.model", c.Etim.Classes.Count, c.Etim.Source);

    /// <summary>Classe ETIM (code normalisé) lue dans les caractéristiques de l'article (import BMEcat), nulle si absente.</summary>
    public static string? EtimClassOf(Article a) =>
        a.Characteristics.TryGetValue(BmecatReader.EtimClassKey, out var v) ? EtimMapping.ExtractClass(v) : null;
    public ObservableCollection<ArticleRow> Articles { get; } = new();
    private ArticleRow? _selected;
    public ArticleRow? Selected { get => _selected; set { _selected = value; OnPropertyChanged(nameof(Detail)); } }
    /// <summary>Fiche de l'article sélectionné : caractéristiques, accessoires, articles associés.</summary>
    public string Detail => _selected == null ? "" : ArticleSheet.Describe(_main.ArticleCatalog?.Find(_selected.Reference), _main.ArticleCatalog);
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Notice => _main.IsDemoCatalog ? ReportTexts.DemoNotice : _main.ArticleCatalog == null ? ReportTexts.NoCatalog : ReportTexts.CatalogChangeNotice;

    public ObservableCollection<ArticleIssueRow> Issues { get; } = new();
    public string CheckStatus { get => _checkStatus; private set => SetProperty(ref _checkStatus, value); }
    public ArticleUpdatePlan? Plan { get => _plan; private set => SetProperty(ref _plan, value); }
    public ObservableCollection<UpdateRow> PlanRows { get; } = new();
    public ObservableCollection<ArticleIssueRow> PlanIssues { get; } = new();
    public string PlanStatus { get => _planStatus; private set => SetProperty(ref _planStatus, value); }
    public ObservableCollection<ChannelRow> Channels { get; } = new();
    public string ChannelStatus { get => _channelStatus; private set => SetProperty(ref _channelStatus, value); }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(EtimNotice));
        FillFilters(Families, a => a.Family, _family);
        FillFilters(Manufacturers, a => a.Manufacturer, _manufacturer);
        var etim = _main.ArticleCatalog?.Etim ?? EtimModel.Empty;
        FillFilters(EtimClasses, a => EtimClassOf(a) is { } c ? etim.Describe(c) : "", _etimClass);
        Search();
    }

    private void FillFilters(ObservableCollection<string> target, Func<Article, string> pick, string current)
    {
        var values = (_main.ArticleCatalog?.All ?? Enumerable.Empty<Article>()).Select(pick).Select(v => v.Trim()).Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (current.Length > 0 && !values.Contains(current, StringComparer.OrdinalIgnoreCase)) values.Add(current);
        values.Insert(0, "");
        if (target.SequenceEqual(values)) return;
        target.Clear();
        foreach (var v in values) target.Add(v);
    }

    public void Search()
    {
        Articles.Clear();
        var cat = _main.ArticleCatalog;
        if (cat == null) { Status = ReportTexts.NoCatalog; return; }
        var wanted = EtimMapping.ExtractClass(_etimClass);
        // filtre de classe : la recherche est élargie (limite maximale) puis filtrée, pour ne pas perdre d'articles au-delà des 200 premiers
        var found = wanted == null ? cat.Search(new ArticleQuery(_text ?? "", _family ?? "", _manufacturer ?? "", _supplier ?? "", _includeObsolete))
            : cat.Search(new ArticleQuery(_text ?? "", _family ?? "", _manufacturer ?? "", _supplier ?? "", _includeObsolete, Limit: 10_000)).Where(a => EtimClassOf(a) == wanted).Take(200).ToList();
        foreach (var a in found)
            Articles.Add(ArticleRow.From(a, cat.Etim));
        Status = L10n.Format("reportvms.021", Articles.Count, cat.Count, _main.ArticleCatalogPath, (cat.Currency.Length > 0 ? "(" + cat.Currency + ")" : "")).TrimEnd();
    }

    private ArticleIssueRow Row(ArticleIssue i) => new(ReportTexts.IssueKind(i.Kind), _main.SubjectName(i.Subject), i.Detail);

    public void Check()
    {
        var issues = _main.ArticleSvc.Check();
        Issues.Clear();
        foreach (var i in issues) Issues.Add(Row(i));
        CheckStatus = issues.Count == 0 ? L10n.Get("reportvms.020") : L10n.Format("reportvms.019", issues.Count, issues.Count(i => i.Kind == ArticleIssueKind.ObsoleteArticle), issues.Count(i => i.Kind == ArticleIssueKind.UnknownArticle), issues.Count(i => i.Kind == ArticleIssueKind.ArticleConflict));
    }

    public void PlanUpdate()
    {
        var plan = _main.ArticleSvc.PlanUpdate();
        Plan = plan;
        PlanRows.Clear();
        PlanIssues.Clear();
        foreach (var c in plan.Changes) PlanRows.Add(new UpdateRow(_main.SubjectName(c.Entity), c.Old, c.New));
        foreach (var i in plan.Issues) PlanIssues.Add(Row(i));
        PlanStatus = plan.Changes.Count == 0 ? L10n.Get("reportvms.018") : L10n.Format("reportvms.017", plan.Changes.Count);
    }

    /// <summary>Applique le plan affiché (UNE étape d'annulation) ; plan périmé : message « recalculez le plan », rien n'est modifié.</summary>
    public int ApplyUpdate()
    {
        if (_plan == null) { PlanStatus = L10n.Get("reportvms.016"); return 0; }
        try
        {
            int n = _main.ArticleSvc.Apply(_plan);
            PlanStatus = L10n.Format("reportvms.015", n);
            Plan = null;
            PlanRows.Clear();
            return n;
        }
        catch (StalePlanException)
        {
            Plan = null;
            PlanRows.Clear();
            PlanStatus = ReportTexts.StalePlan;
            _main.Ui.Warn(ReportTexts.StalePlan);
            return 0;
        }
    }

    public void LinkChannels()
    {
        var report = _main.ArticleSvc.LinkChannels();
        Channels.Clear();
        foreach (var l in report.Links) Channels.Add(new ChannelRow(L10n.Get("reportvms.014"), _main.SubjectName(l.Symbol), l.Article, l.Channel, "1"));
        foreach (var f in report.Free) Channels.Add(new ChannelRow(L10n.Get("reportvms.013"), _main.SubjectName(f.Device), f.Article, f.Channel, f.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (var i in report.Issues) Channels.Add(new ChannelRow(ReportTexts.IssueKind(i.Kind), _main.SubjectName(i.Subject), "", "", i.Detail));
        ChannelStatus = L10n.Format("reportvms.012", report.Links.Count, report.Free.Count, report.Issues.Count);
    }
}

/// <summary>Brouillon d'article (formulaire) : les champs non affichés (caractéristiques, canaux, accessoires, symboles) sont conservés.</summary>
public sealed class ArticleDraft
{
    private static IReadOnlyList<(string, ArticleUnit)> Units => new[] { (L10n.Get("reportvms.010"), ArticleUnit.Piece), (L10n.Get("reportvms.011"), ArticleUnit.Meter) };
    private static IReadOnlyList<(string, bool)> YesNo => new[] { (L10n.Get("x.no"), false), (L10n.Get("x.yes"), true) };

    public string Reference = "", Manufacturer = "", Family = "", Designation = "", Supplier = "", SupplierReference = "", Unit = L10n.Get("reportvms.010"), Price = "", Weight = "", Url = "", Obsolete = L10n.Get("x.no"), Replacement = "";

    /// <summary>Encombrement (mm) : largeur, hauteur, profondeur — utilisé par l'implantation d'armoire ; les trois vides = aucune dimension.</summary>
    public string SizeWidth = "", SizeHeight = "", SizeDepth = "";

    public static ArticleDraft From(Article? a) => a == null ? new ArticleDraft() : new ArticleDraft
    {
        Reference = a.Reference, Manufacturer = a.Manufacturer, Family = a.Family, Designation = a.Designation, Supplier = a.Supplier, SupplierReference = a.SupplierReference,
        Unit = FormParse.TextOf(a.Unit, Units), Price = a.Price is { } p ? p.ToString(CultureInfo.InvariantCulture) : "", Weight = a.Weight is { } w ? FormParse.Num(w) : "",
        Url = a.DatasheetUrl, Obsolete = a.Obsolete ? L10n.Get("x.yes") : L10n.Get("x.no"), Replacement = a.Replacement,
        SizeWidth = a.Size is { } s1 ? FormParse.Num(s1.Width) : "", SizeHeight = a.Size is { } s2 ? FormParse.Num(s2.Height) : "", SizeDepth = a.Size is { } s3 ? FormParse.Num(s3.Depth) : "",
    };

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(L10n.Get("reportwindows.024"), () => Reference, v => Reference = v), new FormField(L10n.Get("reportwindows.022"), () => Manufacturer, v => Manufacturer = v),
        new FormField(L10n.Get("reportwindows.021"), () => Family, v => Family = v), new FormField(L10n.Get("reportwindows.023"), () => Designation, v => Designation = v),
        new FormField(L10n.Get("reportwindows.020"), () => Supplier, v => Supplier = v), new FormField(L10n.Get("reportvms.009"), () => SupplierReference, v => SupplierReference = v),
        new FormField(L10n.Get("reportwindows.019"), () => Unit, v => Unit = v, Units.Select(u => u.Item1).ToList()),
        new FormField(L10n.Get("reportvms.008"), () => Price, v => Price = v), new FormField(L10n.Get("reportvms.007"), () => Weight, v => Weight = v),
        new FormField(L10n.Get("reportvms.006"), () => Url, v => Url = v),
        new FormField(L10n.Get("reportvms.002"), () => Obsolete, v => Obsolete = v, YesNo.Select(u => u.Item1).ToList()), new FormField(L10n.Get("reportvms.005"), () => Replacement, v => Replacement = v),
        new FormField(L10n.Get("article.size.width"), () => SizeWidth, v => SizeWidth = v), new FormField(L10n.Get("article.size.height"), () => SizeHeight, v => SizeHeight = v),
        new FormField(L10n.Get("article.size.depth"), () => SizeDepth, v => SizeDepth = v),
    };

    /// <summary>Encombrement saisi : les trois vides = aucun ; sinon trois nombres strictement positifs, faute de quoi <see cref="ArgumentException"/>.</summary>
    private Dimensions? ParseSize()
    {
        if (string.IsNullOrWhiteSpace(SizeWidth) && string.IsNullOrWhiteSpace(SizeHeight) && string.IsNullOrWhiteSpace(SizeDepth)) return null;
        double w = FormParse.OptionalNumber(L10n.Get("article.size.width"), SizeWidth) ?? 0, h = FormParse.OptionalNumber(L10n.Get("article.size.height"), SizeHeight) ?? 0,
            d = FormParse.OptionalNumber(L10n.Get("article.size.depth"), SizeDepth) ?? 0;
        if (!(w > 0 && h > 0 && d > 0)) throw new ArgumentException(L10n.Get("article.size.invalid"));
        return new Dimensions(w, h, d);
    }

    /// <summary>Article résultant ; saisie ou article invalide → <see cref="ArgumentException"/> (message en français).</summary>
    public Article Apply(Article? @base)
    {
        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(Price))
        {
            if (!decimal.TryParse(Price.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) throw new ArgumentException(L10n.Format("reportvms.004", Price));
            price = p;
        }
        var a = (@base ?? new Article { Reference = Reference }) with
        {
            Reference = Reference.Trim(), Manufacturer = Manufacturer.Trim(), Family = Family.Trim(), Designation = Designation.Trim(), Supplier = Supplier.Trim(),
            SupplierReference = SupplierReference.Trim(), Unit = FormParse.Choice(L10n.Get("reportwindows.019"), Unit, Units), Price = price, Weight = FormParse.OptionalNumber(L10n.Get("reportvms.003"), Weight),
            DatasheetUrl = Url.Trim(), Obsolete = FormParse.Choice(L10n.Get("reportvms.002"), Obsolete, YesNo), Replacement = Replacement.Trim(),
            Size = ParseSize(),
        };
        if (ArticleValidator.Error(a) is { } e) throw new ArgumentException(L10n.Format("reportvms.001", e));
        return a;
    }
}

/// <summary>Formulaire « Générer les folios de fin de dossier » : types (oui/non), emplacement, numéro du folio, format.</summary>
public sealed class EndFolioDraft
{
    private readonly LammeCAD.Application.Documents.ProjectDocument _doc;
    private static string Yes => LammeCAD.Application.Localization.Text.Get("p20b.form.yes");
    private static string No => LammeCAD.Application.Localization.Text.Get("p20b.form.no");
    private static string T(string key) => LammeCAD.Application.Localization.Text.Get(key);

    private readonly string[] _kinds = { Yes, Yes, Yes, Yes, Yes };
    private string _placement = T("p20b.form.placement.end"), _after = "";
    private string _format = T("p20b.form.format.a3");

    public EndFolioDraft(LammeCAD.Application.Documents.ProjectDocument doc) { _doc = doc; }

    private static IReadOnlyList<(string Label, double W, double H)> Formats => new[]
    {
        (T("p20b.form.format.a3"), 420.0, 297.0), (T("p20b.form.format.a4"), 297.0, 210.0), (T("p20b.form.format.a2"), 594.0, 420.0),
    };

    public IReadOnlyList<FormField> Fields
    {
        get
        {
            var yesNo = new[] { Yes, No };
            var labels = new[] { "p20b.label.summary", "p20b.label.terminal", "p20b.label.bom", "p20b.label.cables", "p20b.label.wires" };
            var fields = labels.Select((key, i) => new FormField(T(key), () => _kinds[i], v => _kinds[i] = v, yesNo)).ToList();
            fields.Add(new FormField(T("p20b.form.placement"), () => _placement, v => _placement = v, new[] { T("p20b.form.placement.end"), T("p20b.form.placement.after") }));
            fields.Add(new FormField(T("p20b.form.after"), () => _after, v => _after = v));
            fields.Add(new FormField(T("p20b.form.format"), () => _format, v => _format = v, Formats.Select(f => f.Label).ToList()));
            return fields;
        }
    }

    /// <summary>Requête résultante ; saisie invalide → <see cref="ArgumentException"/>.</summary>
    public LammeCAD.Application.Reports.EndFolioRequest Apply()
    {
        var kinds = new HashSet<LammeCAD.Domain.Reports.EndFolioKind>();
        var all = new[] { LammeCAD.Domain.Reports.EndFolioKind.Summary, LammeCAD.Domain.Reports.EndFolioKind.TerminalPlan, LammeCAD.Domain.Reports.EndFolioKind.Bom,
            LammeCAD.Domain.Reports.EndFolioKind.Cables, LammeCAD.Domain.Reports.EndFolioKind.Wires };
        for (int i = 0; i < all.Length; i++) if (_kinds[i] == Yes) kinds.Add(all[i]);
        if (kinds.Count == 0) throw new ArgumentException(T("p20b.form.error.none"));
        LammeCAD.Domain.Entities.EntityId? after = null;
        if (_placement == T("p20b.form.placement.after"))
        {
            var text = _after.Trim();
            var folio = int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? _doc.Folios.FirstOrDefault(f => f.Number == n) : null;
            if (folio == null) throw new ArgumentException(LammeCAD.Application.Localization.Text.Format("p20b.form.error.after", text));
            after = folio.Id;
        }
        var format = Formats.First(f => f.Label == _format);
        return new LammeCAD.Application.Reports.EndFolioRequest(kinds, after, Format: new LammeCAD.Domain.Terminals.GeneratedFolioOptions(format.W, format.H));
    }
}
