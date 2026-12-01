using LammeCAD.Application.Articles;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>Arguments de <c>catalog.import.bmecat</c> (scripts, tests) : fichier, règle de fusion, table ETIM (nulle : table livrée si présente).</summary>
public sealed record BmecatImportArgs(string Path, CatalogMergeMode Mode = CatalogMergeMode.Update, string? EtimMappingPath = null);

/// <summary>Aperçu d'un import BMEcat : plan de fusion + informations du fichier (version BMEcat, produits lus).</summary>
public sealed record BmecatPreview(CatalogImportPreview Import, string Version, int Products);

/// <summary>Import de catalogues fabricants BMEcat/ETIM dans la base d'articles (P22). Le catalogue reste hors annulation du projet : l'import est une version réversible.</summary>
public sealed partial class MainViewModel
{
    public CatalogImportService CatalogImportSvc { get; private set; } = null!;

    /// <summary>Table ETIM → familles livrée (<c>assets/etim</c> à côté de l'exécutable) ; remplaçable (tests).</summary>
    public string DefaultEtimMappingPath { get; set; } = Path.Combine(AppContext.BaseDirectory, "assets", "etim", EtimMappingFile.DefaultFileName);

    private void CreateCatalogImportServices() => CatalogImportSvc = new CatalogImportService(() => ArticleCatalog);

    private void RegisterCatalogImportCommands()
    {
        Reg("catalog.import.bmecat", "Importer un catalogue fabricant (BMEcat)…", "Catalogue d'articles", "F-09", null, p => Guard(() => ImportBmecat(p as BmecatImportArgs)), _ => ArticleCatalog != null);
        Reg("catalog.import.etim", "Importer un modèle ETIM…", "Catalogue d'articles", "F-09", null, p => Guard(() => ImportEtim(p as string)), _ => ArticleCatalog != null);
    }

    /// <summary>
    /// Importe le modèle ETIM (CSV) téléchargé par l'utilisateur dans la base d'articles (remplace le modèle précédent, avec confirmation si <paramref name="confirm"/>).
    /// Retourne le nombre de classes écrites (0 : refus, fichier invalide ou aucune classe valide). Aucune donnée ETIM n'est livrée avec LammeCAD.
    /// </summary>
    public int ImportEtimModel(string path, bool confirm = true, EtimCsvOptions? options = null)
    {
        var cat = RequireCatalog();
        EtimModelRead read;
        try { read = EtimModelReader.Read(path, options); }
        catch (InvalidDataException ex) { Report(Text.Format("etim.error", ex.Message)); return 0; }
        Log(Text.Format("etim.summary", read.Model.Source, read.Model.Classes.Count, read.ErrorCount, read.Delimiter == '\t' ? "TAB" : read.Delimiter.ToString(), read.CodeColumn, read.LabelColumn));
        foreach (var w in read.Warnings) Log(Text.Get("etim.warn") + " " + w);
        foreach (var e in read.Errors.Take(100)) Log(Text.Format("etim.line", e.Line, e.Reason));
        if (read.Model.IsEmpty) { Report(Text.Get("etim.nothing")); return 0; }
        if (cat.IsReadOnly) { Report(cat.ReadOnlyReason ?? Text.Get("etim.readonly")); return 0; }
        if (confirm && !cat.Etim.IsEmpty && !Ui.AskYesNo(Text.Format("etim.replace.confirm", cat.Etim.Classes.Count, read.Model.Classes.Count), warning: true)) return 0;
        cat.SetEtimModel(read.Model);
        ArticleCatalogChanged();
        Log(Text.Format("etim.done", read.Model.Classes.Count));
        return read.Model.Classes.Count;
    }

    private void ImportEtim(string? path)
    {
        RequireCatalog();
        bool interactive = path == null;
        path ??= Ui.PickOpenFile(Text.Get("etim.pick.filter"), Text.Get("etim.pick.title"));
        if (path == null) return;
        ImportEtimModel(path, confirm: interactive);
    }

    /// <summary>Table ETIM : chemin donné, sinon table livrée si elle existe, sinon aucune (familles non déterminées). Fichier illisible : exception.</summary>
    public EtimMapping? LoadEtimMapping(string? path)
    {
        var p = string.IsNullOrWhiteSpace(path) ? DefaultEtimMappingPath : path;
        if (string.IsNullOrWhiteSpace(path) && !File.Exists(p)) return null;
        return EtimMappingFile.Read(p);
    }

    /// <summary>Lit le fichier en flux et calcule le plan de fusion (aucune écriture). Fichier invalide : <see cref="InvalidDataException"/>.</summary>
    public BmecatPreview PreviewBmecat(string path, string? etimPath, CatalogMergeMode mode)
    {
        var cat = RequireCatalog();
        var mapping = LoadEtimMapping(etimPath);
        var read = BmecatReader.Read(path, new BmecatOptions(Mapping: mapping, SourceName: System.IO.Path.GetFileName(path), ResolveExternal: id => cat.Find(id)?.Reference, Currency: cat.Currency));
        var warnings = read.Warnings.ToList();
        if (mapping == null) warnings.Insert(0, Text.Get("p22.etim.none"));
        else if (mapping.Classes.Count == 0) warnings.Insert(0, Text.Format("p22.etim.status", mapping.Source.Length > 0 ? System.IO.Path.GetFileName(etimPath ?? DefaultEtimMappingPath) : "", 0, mapping.Status));
        return new BmecatPreview(CatalogImportSvc.Preview(path, read.Articles, read.Rejected, warnings, mode), read.Version, read.Products);
    }

    /// <summary>Résumé d'une ligne pour le journal et la fenêtre.</summary>
    public static string BmecatSummary(BmecatPreview pv) =>
        Text.Format("p22.summary", pv.Import.Source, pv.Version, pv.Products, pv.Import.Plan.Added, pv.Import.Plan.Updated, pv.Import.Plan.Unchanged, pv.Import.Plan.Ignored);

    public static string OutcomeText(MergeOutcome o) => Text.Get("p22.out." + o.ToString().ToLowerInvariant());

    /// <summary>Applique l'aperçu (confirmation si « remplacer »), recharge le catalogue ; retourne le nombre d'articles écrits (0 : refus, rien à faire ou catalogue modifié).</summary>
    public int ApplyBmecat(BmecatPreview pv, bool confirm = true)
    {
        var plan = pv.Import.Plan;
        if (!plan.HasWork) { Log(Text.Get("p22.nothing")); return 0; }
        if (confirm && plan.Mode == CatalogMergeMode.Replace && !Ui.AskYesNo(Text.Format("p22.replace.confirm", plan.Updated), warning: true)) return 0;
        try
        {
            int n = CatalogImportSvc.Apply(pv.Import);
            ArticleCatalogChanged();
            Log(Text.Format("p22.done", n));
            return n;
        }
        catch (StaleCatalogException ex)
        {
            Report(ex.Message);
            return 0;
        }
    }

    /// <summary>
    /// Articles associés (suggérés, jamais comptés d'office) de la référence saisie : proposés en une question ; si oui, ajoutés à la référence
    /// (même transaction d'affectation, donc même étape d'annulation). Sans catalogue, sans associé ou refus : référence inchangée.
    /// </summary>
    private string OfferAssociates(string reference)
    {
        if (ArticleCatalog is not { } cat) return reference;
        var entries = ArticleRefText.Parse(reference).Entries;
        var suggestions = ArticleAssociates.Suggest(entries, cat);
        if (suggestions.Count == 0) return reference;
        var list = string.Concat(suggestions.Select(s => Environment.NewLine + "  - " + ArticleRefText.Quantity(s.Item.Quantity) + " × " + s.Reference
            + (s.Article is { } a && a.Designation.Trim().Length > 0 ? " — " + a.Designation.Trim() : ""))) + Environment.NewLine + Environment.NewLine;
        if (!Ui.AskYesNo(Text.Format("p22.assign.prompt", string.Join(", ", entries.Select(e => e.Reference)), list))) return reference;
        Log(Text.Format("p22.assign.added", suggestions.Count));
        return ArticleAssociates.AppendTo(reference, suggestions);
    }

    private void ImportBmecat(BmecatImportArgs? args)
    {
        RequireCatalog();
        if (args == null && Ui is WpfUiServices)
        {
            new CatalogImportWindow(this) { Owner = System.Windows.Application.Current?.MainWindow }.Show();
            return;
        }
        var path = args?.Path ?? Ui.PickOpenFile(Text.Get("p22.pick.filter"), Text.Get("p22.pick.title"));
        if (path == null) return;
        BmecatPreview pv;
        try { pv = PreviewBmecat(path, args?.EtimMappingPath, args?.Mode ?? CatalogMergeMode.Update); }
        catch (InvalidDataException ex) { Report(Text.Format("p22.error", ex.Message)); return; }
        Log(BmecatSummary(pv));
        foreach (var w in pv.Import.Warnings) Log(Text.Get("p22.warn.head") + " " + w);
        foreach (var l in pv.Import.Plan.Lines.Where(l => l.Outcome == MergeOutcome.Ignored).Take(100)) Log($"  {l.Reference} : {OutcomeText(l.Outcome)} — {l.Reason}");
        ApplyBmecat(pv, confirm: args == null);
    }
}
