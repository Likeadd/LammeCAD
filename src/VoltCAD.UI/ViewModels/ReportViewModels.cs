using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Application.Reports;
using VoltCAD.Domain;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Navigation;
using VoltCAD.Domain.Reports;
using VoltCAD.Infrastructure.Reports;

namespace VoltCAD.UI.ViewModels;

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
    public const string RegenerationWarning = "Le texte ajouté à la main sur un folio de rapport généré est supprimé à la régénération.";
    public const string StalePlan = "Le document a changé depuis le calcul du plan : recalculez le plan. Rien n'a été modifié.";
    public const string DemoNotice = "Données fictives de démonstration : références, fabricants et prix ne sont pas réels.";
    public const string NoCatalog = "Aucune base d'articles ouverte : ouvrez ou créez un catalogue (menu Catalogue d'articles).";
    public const string CatalogChangeNotice = "Les modifications du catalogue sont enregistrées immédiatement dans le fichier .vlib (hors historique d'annulation du projet).";

    public static string Money(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    public static string Qty(decimal v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Reason(BulkEditRejection r) => r switch
    {
        BulkEditRejection.Missing => "entité absente", BulkEditRejection.NotEditable => "non modifiable (contenu généré ou champ inexistant)",
        BulkEditRejection.Locked => "repère verrouillé", BulkEditRejection.InvalidValue => "valeur invalide", BulkEditRejection.AmbiguousTag => "repère ambigu", _ => r.ToString(),
    };

    public static string IssueKind(ArticleIssueKind k) => k switch
    {
        ArticleIssueKind.InvalidArticleRef => "Référence mal formée", ArticleIssueKind.UnknownArticle => "Article inconnu", ArticleIssueKind.ObsoleteArticle => "Article obsolète",
        ArticleIssueKind.UnknownAccessory => "Accessoire inconnu", ArticleIssueKind.ReplacementUnknown => "Remplacement inconnu", ArticleIssueKind.ReplacementCycle => "Remplacements en boucle",
        ArticleIssueKind.ReplacementMissing => "Obsolète sans remplacement", ArticleIssueKind.SymbolWithoutChannel => "Symbole sans canal libre", ArticleIssueKind.ArticleConflict => "Articles en conflit",
        ArticleIssueKind.QuantityOutOfRange => "Quantité hors plage", _ => k.ToString(),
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
    /// <summary>Définitions <c>voltcad-report/1</c> chargées depuis un fichier (session).</summary>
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
        foreach (var r in export.Rows) Rows.Add(new PreviewRow(r.Cells.Select(c => c.Text).ToList(), r.Kind, r.Error, r.Warning, Array.Empty<EntityId>()));
        int errors = Rows.Count(r => r.IsError), warnings = Rows.Count(r => r.IsWarning && !r.IsError);
        Status = $"{table.Title} : {table.Rows.Count} ligne(s)" + (errors > 0 ? $", {errors} en erreur" : "") + (warnings > 0 ? $", {warnings} à vérifier" : "") + ".";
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
        DiffSummary = $"Référence mémorisée : {Reference.Lines.Count} ligne(s), total {ReportTexts.Money(Reference.Total)} {Reference.Currency}.".TrimEnd();
    }

    public void Compare()
    {
        if (Reference == null) throw new InvalidOperationException("mémorisez d'abord une nomenclature de référence");
        var diff = _main.ReportSvc.CompareTo(Reference);
        Diff.Clear();
        foreach (var l in diff.Lines)
            Diff.Add(new DiffRow(l.Reference, l.Kind switch { BomChangeKind.Added => "Ajouté", BomChangeKind.Removed => "Retiré", _ => "Modifié" },
                ReportTexts.Qty(l.OldQuantity), ReportTexts.Qty(l.NewQuantity), ReportTexts.Money(l.DeltaTotal),
                string.Join(" ", l.TagsAdded.Select(t => "+" + t).Concat(l.TagsRemoved.Select(t => "-" + t)))));
        DiffSummary = diff.IsEmpty ? "Aucun écart avec la référence."
            : $"{diff.Lines.Count} écart(s) ; total {ReportTexts.Money(diff.OldTotal)} → {ReportTexts.Money(diff.NewTotal)} (écart {ReportTexts.Money(diff.DeltaTotal)} {Reference.Currency}).";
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
        ExplorerList.Components => "Composants", ExplorerList.Terminals => "Bornes", ExplorerList.Cables => "Câbles", ExplorerList.Wires => "Fils",
        ExplorerList.Signals => "Signaux", ExplorerList.Io => "Entrées/sorties", _ => l.ToString(),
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
            Rows.Add(new PreviewRow(r.Cells.Select(c => c.Text).ToList(), ExportRowKind.Data, (r.Flags & ReportRowFlags.Error) != 0,
                (r.Flags & (ReportRowFlags.Warning | ReportRowFlags.Unknown | ReportRowFlags.Obsolete)) != 0, r.Entities.ToList(), r.Folio));
        Status = $"{Label(_list)} : {Rows.Count} ligne(s).";
    }

    /// <summary>Double-clic : va au folio / à l'entité de la ligne. Faux si rien n'est dessiné.</summary>
    public bool Open(PreviewRow row)
    {
        bool ok = _main.NavigateToRow(row);
        if (!ok) Status = "Cette ligne n'a pas de représentation dessinée.";
        return ok;
    }

    // ---------- modification en masse ----------

    public void PlanBulk()
    {
        Plan = null;
        PlanLines.Clear();
        if (SelectedRows.Count == 0) { Status = "Sélectionnez des lignes à modifier."; return; }
        var field = (_bulkField ?? "").Trim();
        if (BulkEdit.ReservedAttributes.Any(r => string.Equals(BulkEdit.AttributePrefix + r, field, StringComparison.OrdinalIgnoreCase)))
        {
            Status = $"Champ réservé « {field} » : le verrou de repère ne s'efface jamais en masse et la référence d'article passe par le champ « article ».";
            return;
        }
        if (!BulkEdit.IsField(field)) { Status = $"Champ non éditable : « {field} » (attendu : {string.Join(", ", BulkEdit.Fields)} ou attr.<nom>)."; return; }
        var plan = _main.NavSvc.PlanBulkEdit(SelectedRows.Select(r => r.Primary).Where(i => i != null).Select(i => i!.Value), field, _bulkValue ?? "");
        Plan = plan;
        PlanLines.Add($"{plan.Changes.Count} modification(s) du champ « {field} » ; {plan.Rejected.Count} ligne(s) refusée(s).");
        foreach (var c in plan.Changes.Take(50)) PlanLines.Add($"  {_main.SubjectName(c.Entity)} : « {c.Old} » → « {c.New} »");
        if (plan.Changes.Count > 50) PlanLines.Add($"  … et {plan.Changes.Count - 50} autre(s)");
        foreach (var r in plan.Rejected) PlanLines.Add($"  Refusé : {_main.SubjectName(r.Entity)} — {ReportTexts.Reason(r.Reason)} {r.Detail}".TrimEnd());
        foreach (var w in plan.Warnings) PlanLines.Add("  Attention : " + w);
        Status = plan.IsEmpty ? "Aucune modification à appliquer." : "Plan prêt : vérifiez l'aperçu puis appliquez.";
    }

    public void ApplyBulk()
    {
        if (_plan == null || _plan.IsEmpty) { Status = "Aucun plan à appliquer : calculez d'abord l'aperçu."; return; }
        try
        {
            int n = _main.NavSvc.Apply(_plan);
            _main.Log($"Modification en masse « {_plan.Field} » : {n} entité(s) modifiée(s).");
            Plan = null;
            PlanLines.Clear();
            Refresh();
            Status = $"{n} entité(s) modifiée(s) (une étape d'annulation).";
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
    public string Hint => "Folio : /N ou /N.C — repère, borne X1:5, fil, câble, adresse d'E/S, signal.";

    public static string KindLabel(NavigationKind k) => k switch
    {
        NavigationKind.Folio => "Folio", NavigationKind.Device => "Équipement", NavigationKind.Terminal => "Borne", NavigationKind.TerminalStrip => "Bornier", NavigationKind.Wire => "Fil",
        NavigationKind.Cable => "Câble", NavigationKind.IoPoint => "Entrée/sortie", NavigationKind.OffPage => "Renvoi", NavigationKind.Signal => "Signal", _ => k.ToString(),
    };

    public void Search()
    {
        Results.Clear();
        foreach (var t in _main.NavSvc.Resolve(_text)) Results.Add(new TargetRow(t, KindLabel(t.Kind), t.Label));
        Status = string.IsNullOrWhiteSpace(_text) ? "" : Results.Count == 0 ? "Aucun élément trouvé." : $"{Results.Count} élément(s).";
    }

    public bool Open(TargetRow row) => _main.NavigateTo(row.Target);
}

public sealed record ArticleRow(string Reference, string Designation, string Manufacturer, string Family, string Supplier, string Unit, string Price, string State)
{
    public static ArticleRow From(Article a) => new(a.Reference, a.Designation, a.Manufacturer, a.Family, a.Supplier, a.Unit == ArticleUnit.Meter ? "m" : "pièce",
        a.Price is { } p ? ReportTexts.Money(p) : "", a.Obsolete ? "Obsolète" : "");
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
    private ArticleUpdatePlan? _plan;

    public CatalogViewModel(MainViewModel main) { _main = main; }

    public string Text { get => _text; set => SetProperty(ref _text, value); }
    public string Family { get => _family; set => SetProperty(ref _family, value); }
    public string Manufacturer { get => _manufacturer; set => SetProperty(ref _manufacturer, value); }
    public string Supplier { get => _supplier; set => SetProperty(ref _supplier, value); }
    public bool IncludeObsolete { get => _includeObsolete; set => SetProperty(ref _includeObsolete, value); }
    public ObservableCollection<ArticleRow> Articles { get; } = new();
    public ArticleRow? Selected { get; set; }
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
        Search();
    }

    public void Search()
    {
        Articles.Clear();
        var cat = _main.ArticleCatalog;
        if (cat == null) { Status = ReportTexts.NoCatalog; return; }
        foreach (var a in cat.Search(new ArticleQuery(_text ?? "", _family ?? "", _manufacturer ?? "", _supplier ?? "", _includeObsolete)))
            Articles.Add(ArticleRow.From(a));
        Status = $"{Articles.Count} article(s) affiché(s) sur {cat.Count} — {_main.ArticleCatalogPath} {(cat.Currency.Length > 0 ? "(" + cat.Currency + ")" : "")}".TrimEnd();
    }

    private ArticleIssueRow Row(ArticleIssue i) => new(ReportTexts.IssueKind(i.Kind), _main.SubjectName(i.Subject), i.Detail);

    public void Check()
    {
        var issues = _main.ArticleSvc.Check();
        Issues.Clear();
        foreach (var i in issues) Issues.Add(Row(i));
        CheckStatus = issues.Count == 0 ? "Aucun problème d'article." : $"{issues.Count} problème(s) : {issues.Count(i => i.Kind == ArticleIssueKind.ObsoleteArticle)} obsolète(s), {issues.Count(i => i.Kind == ArticleIssueKind.UnknownArticle)} inconnu(s), {issues.Count(i => i.Kind == ArticleIssueKind.ArticleConflict)} conflit(s).";
    }

    public void PlanUpdate()
    {
        var plan = _main.ArticleSvc.PlanUpdate();
        Plan = plan;
        PlanRows.Clear();
        PlanIssues.Clear();
        foreach (var c in plan.Changes) PlanRows.Add(new UpdateRow(_main.SubjectName(c.Entity), c.Old, c.New));
        foreach (var i in plan.Issues) PlanIssues.Add(Row(i));
        PlanStatus = plan.Changes.Count == 0 ? "Aucune mise à jour à appliquer." : $"{plan.Changes.Count} référence(s) à mettre à jour : vérifiez l'aperçu puis appliquez.";
    }

    /// <summary>Applique le plan affiché (UNE étape d'annulation) ; plan périmé : message « recalculez le plan », rien n'est modifié.</summary>
    public int ApplyUpdate()
    {
        if (_plan == null) { PlanStatus = "Aucun plan : calculez d'abord l'aperçu."; return 0; }
        try
        {
            int n = _main.ArticleSvc.Apply(_plan);
            PlanStatus = $"{n} entité(s) mise(s) à jour.";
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
        foreach (var l in report.Links) Channels.Add(new ChannelRow("Lié", _main.SubjectName(l.Symbol), l.Article, l.Channel, "1"));
        foreach (var f in report.Free) Channels.Add(new ChannelRow("Libre", _main.SubjectName(f.Device), f.Article, f.Channel, f.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (var i in report.Issues) Channels.Add(new ChannelRow(ReportTexts.IssueKind(i.Kind), _main.SubjectName(i.Subject), "", "", i.Detail));
        ChannelStatus = $"{report.Links.Count} liaison(s), {report.Free.Count} canal(aux) libre(s), {report.Issues.Count} anomalie(s). Lecture seule : le projet n'est pas modifié.";
    }
}

/// <summary>Brouillon d'article (formulaire) : les champs non affichés (caractéristiques, canaux, accessoires, symboles) sont conservés.</summary>
public sealed class ArticleDraft
{
    private static readonly IReadOnlyList<(string, ArticleUnit)> Units = new[] { ("Pièce", ArticleUnit.Piece), ("Mètre", ArticleUnit.Meter) };
    private static readonly IReadOnlyList<(string, bool)> YesNo = new[] { ("non", false), ("oui", true) };

    public string Reference = "", Manufacturer = "", Family = "", Designation = "", Supplier = "", SupplierReference = "", Unit = "Pièce", Price = "", Weight = "", Url = "", Obsolete = "non", Replacement = "";

    public static ArticleDraft From(Article? a) => a == null ? new ArticleDraft() : new ArticleDraft
    {
        Reference = a.Reference, Manufacturer = a.Manufacturer, Family = a.Family, Designation = a.Designation, Supplier = a.Supplier, SupplierReference = a.SupplierReference,
        Unit = FormParse.TextOf(a.Unit, Units), Price = a.Price is { } p ? p.ToString(CultureInfo.InvariantCulture) : "", Weight = a.Weight is { } w ? FormParse.Num(w) : "",
        Url = a.DatasheetUrl, Obsolete = a.Obsolete ? "oui" : "non", Replacement = a.Replacement,
    };

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField("Référence", () => Reference, v => Reference = v), new FormField("Fabricant", () => Manufacturer, v => Manufacturer = v),
        new FormField("Famille", () => Family, v => Family = v), new FormField("Désignation", () => Designation, v => Designation = v),
        new FormField("Fournisseur", () => Supplier, v => Supplier = v), new FormField("Réf. fournisseur", () => SupplierReference, v => SupplierReference = v),
        new FormField("Unité", () => Unit, v => Unit = v, Units.Select(u => u.Item1).ToList()),
        new FormField("Prix unitaire (vide = inconnu)", () => Price, v => Price = v), new FormField("Poids (kg, vide = inconnu)", () => Weight, v => Weight = v),
        new FormField("Fiche technique (URL http/https)", () => Url, v => Url = v),
        new FormField("Obsolète", () => Obsolete, v => Obsolete = v, YesNo.Select(u => u.Item1).ToList()), new FormField("Remplacement (référence)", () => Replacement, v => Replacement = v),
    };

    /// <summary>Article résultant ; saisie ou article invalide → <see cref="ArgumentException"/> (message en français).</summary>
    public Article Apply(Article? @base)
    {
        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(Price))
        {
            if (!decimal.TryParse(Price.Trim().Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) throw new ArgumentException($"« Prix » : nombre invalide (« {Price} »)");
            price = p;
        }
        var a = (@base ?? new Article { Reference = Reference }) with
        {
            Reference = Reference.Trim(), Manufacturer = Manufacturer.Trim(), Family = Family.Trim(), Designation = Designation.Trim(), Supplier = Supplier.Trim(),
            SupplierReference = SupplierReference.Trim(), Unit = FormParse.Choice("Unité", Unit, Units), Price = price, Weight = FormParse.OptionalNumber("Poids", Weight),
            DatasheetUrl = Url.Trim(), Obsolete = FormParse.Choice("Obsolète", Obsolete, YesNo), Replacement = Replacement.Trim(),
        };
        if (ArticleValidator.Error(a) is { } e) throw new ArgumentException($"Article invalide : {e}");
        return a;
    }
}
