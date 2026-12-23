using System.Globalization;
using System.Text;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Generation;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Projects;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Generation;

/// <summary>Message de génération : ligne du fichier (0 = fichier entier) et texte localisé.</summary>
public sealed record GenerationMessage(int Line, string Text);

/// <summary>Ligne du tableau planifiée : macro, valeurs des variables, folio (1-based) et décalage d'insertion ; <see cref="Error"/> non nul = ligne ignorée.</summary>
public sealed record GenerationRow(int Line, string Macro, IReadOnlyDictionary<string, string> Values, int FolioIndex, Vector2 Offset, string? Error);

/// <summary>Plan de génération : lignes (dans l'ordre du fichier) et messages de fichier. Aucune écriture dans le document.</summary>
public sealed record GenerationPlan(IReadOnlyList<GenerationRow> Rows, IReadOnlyList<GenerationMessage> Messages)
{
    public int ValidRows => Rows.Count(r => r.Error == null);

    /// <summary>Nombre de folios que le plan remplit (hors refus à l'insertion, connus seulement après <see cref="FolioGenerationService.Preview"/>).</summary>
    public int FolioCount => Rows.Where(r => r.Error == null).Select(r => r.FolioIndex).Distinct().Count();

    public bool CanApply => ValidRows > 0;
}

/// <summary>Issue d'une ligne : folio créé, repères attribués, nombre d'objets dessinés ; <see cref="Error"/> non nul = refusée.</summary>
public sealed record GenerationRowResult(int Line, string Macro, string Folio, IReadOnlyList<string> Tags, int Items, string? Error)
{
    /// <summary>Entités dessinées par la ligne (composants exclus).</summary>
    public IReadOnlyList<EntityId> Pasted { get; init; } = Array.Empty<EntityId>();
}

/// <summary>Résultat d'une exécution (<see cref="FolioGenerationService.Preview"/> : rien n'est conservé ; <see cref="FolioGenerationService.Apply"/> : une étape d'annulation).</summary>
public sealed record GenerationResult(bool Applied, IReadOnlyList<string> Folios, IReadOnlyList<GenerationRowResult> Rows, IReadOnlyList<GenerationMessage> Messages)
{
    public int Inserted => Rows.Count(r => r.Error == null);
    public int Errors => Rows.Count(r => r.Error != null);

    /// <summary>Aperçu lisible : folios et repères à créer, erreurs par ligne.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Text.Format("gen.summary", Folios.Count, Inserted, Errors));
        foreach (var f in Folios)
        {
            sb.AppendLine(Text.Format("gen.preview.folio", f));
            foreach (var r in Rows.Where(r => r.Error == null && r.Folio == f))
                sb.AppendLine(Text.Format("gen.preview.row", r.Line, r.Macro, string.Join(", ", r.Tags)));
        }
        foreach (var r in Rows.Where(r => r.Error != null)) sb.AppendLine(Text.Format("gen.preview.error", r.Line, r.Error));
        foreach (var m in Messages) sb.AppendLine(m.Line > 0 ? Text.Format("gen.preview.error", m.Line, m.Text) : m.Text);
        return sb.ToString().TrimEnd();
    }
}

/// <summary>Options de génération : macro des lignes dont la colonne « macro » est vide ; numérotation automatique des fils.</summary>
public sealed record GenerationOptions(string? DefaultMacro = null, bool AutoNumberWires = false);

/// <summary>
/// Génération de folios depuis un tableau (Excel/CSV déjà lu en <see cref="TabularTable"/>) : une ligne = une insertion de macro. La colonne
/// « macro » (ou <see cref="GenerationOptions.DefaultMacro"/>) choisit la macro ; les autres colonnes dont l'en-tête (casse, accents, espaces et
/// accolades ignorés) porte le nom d'une variable de la macro la renseignent (cellule vide = défaut de la macro). Placement automatique et non
/// configurable : macros côte à côte de gauche à droite dans la zone libre du folio (hors cadre et réserve du cartouche), nouveau folio quand la
/// suivante ne tient plus ; le nombre de macros par folio en découle. Repérage par <see cref="MacroService.Insert"/> (règles du projet).
/// Tout est écrit dans UNE transaction (<see cref="Apply"/>) ; <see cref="Preview"/> exécute la même chose puis annule.
/// </summary>
public sealed class FolioGenerationService
{
    /// <summary>Lignes maximales par génération (chaque insertion reconstruit le modèle d'équipements : coût borné).</summary>
    public const int MaxRows = 500;

    /// <summary>Espace laissé entre deux macros, hauteur réservée au cartouche en bas du folio et marge intérieure (mm).</summary>
    public const double Gap = 10, TitleBlockReserve = 50, Padding = 5, TopPadding = 10;

    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly MacroService _macros;
    private readonly Func<string, Result<Macro, string>> _find;

    /// <param name="doc">Document modifié.</param>
    /// <param name="catalog">Catalogue de symboles (encombrement des macros).</param>
    /// <param name="macros">Service d'insertion des macros.</param>
    /// <param name="find">Résolution d'une macro par son nom (bibliothèque utilisateur puis macros de départ).</param>
    public FolioGenerationService(ProjectDocument doc, ISymbolCatalog catalog, MacroService macros, Func<string, Result<Macro, string>> find)
    {
        _doc = doc; _catalog = catalog; _macros = macros; _find = find;
    }

    /// <summary>Nom des colonnes reconnues pour le choix de la macro.</summary>
    public static readonly IReadOnlyList<string> MacroColumnNames = new[] { "macro", "modele", "model", "template" };

    // ---------- plan ----------

    public GenerationPlan Plan(TabularTable table, GenerationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        options ??= new GenerationOptions();
        var messages = new List<GenerationMessage>();
        if (table.Rows.Count > MaxRows)
            return new GenerationPlan(Array.Empty<GenerationRow>(), new[] { new GenerationMessage(0, Text.Format("gen.err.toomany", table.Rows.Count, MaxRows)) });

        var headers = table.Header.Select(Fold).ToList();
        int cMacro = headers.FindIndex(h => MacroColumnNames.Contains(h));
        if (cMacro < 0 && string.IsNullOrWhiteSpace(options.DefaultMacro))
            return new GenerationPlan(Array.Empty<GenerationRow>(), new[] { new GenerationMessage(0, Text.Get("gen.err.nomacrocolumn")) });

        var template = ProjectDefaults.NewFolio(_doc.Info, EntityId.New(), "", 1);
        double grid = template.GridSpacing > 0 ? template.GridSpacing : 5;
        var frame = FolioFrame.Of(template);
        double left = frame.Inner.X + Padding, right = frame.Inner.Right - Padding;
        double top = frame.Inner.Y + TopPadding, bottom = frame.Inner.Bottom - TitleBlockReserve;

        var rows = new List<GenerationRow>();
        int folio = 1;
        double cursor = left;
        bool folioHasRows = false;
        var cache = new Dictionary<string, Result<Macro, string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in table.Rows)
        {
            string Cell(int c) => c >= 0 && c < line.Cells.Count ? line.Cells[c].Trim() : "";
            GenerationRow Fail(string macro, string error) => new(line.Line, macro, new Dictionary<string, string>(), 0, default, error);

            var name = Cell(cMacro);
            if (name.Length == 0) name = options.DefaultMacro?.Trim() ?? "";
            if (name.Length == 0) { rows.Add(Fail("", Text.Get("gen.err.nomacro"))); continue; }
            if (!cache.TryGetValue(name, out var found)) cache[name] = found = _find(name);
            if (!found.IsOk) { rows.Add(Fail(name, found.Error ?? Text.Format("gen.err.unknownmacro", name))); continue; }
            var macro = found.Value!;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            string? bad = null;
            foreach (var v in macro.Header.Variables)
            {
                int c = headers.FindIndex(h => h == Fold(v.Name));
                if (c < 0 || c == cMacro) continue;
                var value = Cell(c);
                if (value.Length == 0) continue;   // cellule vide : défaut de la macro
                if (MacroRules.ValidateValue(value) is { } refusal) { bad = $"{v.Name} : {refusal}"; break; }
                values[v.Name] = value;
            }
            if (bad != null) { rows.Add(Fail(name, bad)); continue; }

            var applied = MacroRules.ApplyVariables(macro, values);
            if (!applied.IsOk) { rows.Add(Fail(name, applied.Error!)); continue; }
            if (macro.Fragment.Items.Count == 0) { rows.Add(Fail(name, Text.Get("p20.insert.empty"))); continue; }
            var m = applied.Value!;
            var box = Rect2.Empty;
            foreach (var e in m.Fragment.Items) box = box.Union(EntityGeometry.Bounds(e, _catalog));
            if (box.IsEmpty || box.Width > right - left || box.Height > bottom - top)
            {
                rows.Add(Fail(name, Text.Format("gen.err.toolarge", Math.Round(box.Width), Math.Round(box.Height), Math.Round(right - left), Math.Round(bottom - top))));
                continue;
            }

            double dx = Math.Ceiling((cursor - box.X) / grid) * grid;
            if (box.X + dx + box.Width > right && folioHasRows)
            {
                folio++;
                cursor = left;
                dx = Math.Ceiling((cursor - box.X) / grid) * grid;
            }
            double dy = Math.Ceiling((top - box.Y) / grid) * grid;
            cursor = box.X + dx + box.Width + Gap;
            folioHasRows = true;
            rows.Add(new GenerationRow(line.Line, name, values, folio, new Vector2(dx, dy), null));
        }

        var known = headers.Where((h, i) => i != cMacro && h.Length > 0).Where(h => !cache.Values.Any(r => r.IsOk && r.Value!.Header.Variables.Any(v => Fold(v.Name) == h))).ToList();
        if (known.Count > 0)
            messages.Add(new GenerationMessage(0, Text.Format("gen.info.ignoredcolumns", string.Join(", ", table.Header.Where(h => known.Contains(Fold(h)) && h.Trim().Length > 0)))));
        // Lignes écartées à la lecture (formule, valeur d'erreur…) : comptées en erreur, jamais perdues en silence.
        foreach (var m in table.Source.ReadMessages.Where(m => m.Severity == ImportSeverity.Error))
        {
            var text = m.Column.Length > 0 ? $"{m.Column} : {m.Text}" : m.Text;
            if (m.Line > 0) rows.Add(new GenerationRow(m.Line, "", new Dictionary<string, string>(), -1, default, text));
            else messages.Add(new GenerationMessage(0, text));
        }
        rows.Sort((x, y) => x.Line.CompareTo(y.Line));
        return new GenerationPlan(rows, messages);
    }

    // ---------- exécution ----------

    /// <summary>Exécute le plan dans une transaction puis l'annule : mêmes folios, repères et refus que <see cref="Apply"/>, document inchangé.</summary>
    public GenerationResult Preview(GenerationPlan plan, GenerationOptions? options = null) => Run(plan, options, commit: false);

    /// <summary>Crée les folios et insère les macros en UNE transaction annulable (« Générer des folios depuis un tableau »). Lignes refusées ignorées et listées.</summary>
    public GenerationResult Apply(GenerationPlan plan, GenerationOptions? options = null) => Run(plan, options, commit: true);

    /// <summary>Nom de la transaction.</summary>
    public static string TransactionName => Text.Get("gen.tx");

    private GenerationResult Run(GenerationPlan plan, GenerationOptions? options, bool commit)
    {
        ArgumentNullException.ThrowIfNull(plan);
        options ??= new GenerationOptions();
        var results = new List<GenerationRowResult>();
        foreach (var r in plan.Rows.Where(r => r.Error != null)) results.Add(new GenerationRowResult(r.Line, r.Macro, "", Array.Empty<string>(), 0, r.Error));
        if (_doc.InTransaction || !plan.CanApply)
            return new GenerationResult(false, Array.Empty<string>(), results.OrderBy(r => r.Line).ToList(), plan.Messages);

        var created = new Dictionary<int, Folio>();
        var folioNames = new List<string>();
        using var tx = _doc.Begin(TransactionName);
        try
        {
            foreach (var row in plan.Rows.Where(r => r.Error == null))
            {
                var macro = _find(row.Macro);
                if (!macro.IsOk) { results.Add(Refused(row, macro.Error!)); continue; }
                bool fresh = !created.TryGetValue(row.FolioIndex, out var folio);
                if (fresh)
                {
                    int number = _doc.Folios.Select(f => f.Number).DefaultIfEmpty(0).Max() + 1;
                    folio = ProjectDefaults.NewFolio(_doc.Info, EntityId.New(), Text.Format("gen.folio.name", row.FolioIndex), number);
                    tx.Add(folio);
                }
                var pasted = _macros.Insert(macro.Value!, folio!.Id, row.Offset, 0, false, row.Values, options.AutoNumberWires, allowNested: true);
                if (!pasted.Ok)
                {
                    if (fresh) tx.Remove(folio.Id);
                    results.Add(Refused(row, pasted.Message));
                    continue;
                }
                if (fresh) { created[row.FolioIndex] = folio; folioNames.Add(folio.Name); }
                results.Add(new GenerationRowResult(row.Line, row.Macro, folio.Name, pasted.Renamed.Select(x => x.New).Where(t => t.Length > 0).ToList(), pasted.Pasted.Count, null));
            }
            bool any = results.Any(r => r.Error == null);
            if (commit && any) { tx.Commit(); return new GenerationResult(true, folioNames, results.OrderBy(r => r.Line).ToList(), plan.Messages); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            tx.Rollback();
            return new GenerationResult(false, Array.Empty<string>(),
                results.Where(r => r.Error != null).Append(new GenerationRowResult(0, "", "", Array.Empty<string>(), 0, ex.Message)).ToList(), plan.Messages);
        }
        tx.Rollback();   // aperçu, ou aucune ligne insérée
        return new GenerationResult(false, folioNames, results.OrderBy(r => r.Line).ToList(), plan.Messages);
    }

    private static GenerationRowResult Refused(GenerationRow row, string error) => new(row.Line, row.Macro, "", Array.Empty<string>(), 0, error);

    // ---------- description de projet (V6) ----------

    /// <summary>Nom de l'étape d'annulation d'une génération depuis une description de projet.</summary>
    public static string RecipeTransactionName => Text.Get("v6.gen.tx");

    /// <summary>Aperçu : mêmes folios, repères et refus que <see cref="ApplyRecipe"/>, document inchangé.</summary>
    public GenerationResult PreviewRecipe(ProjectRecipe recipe, IEnumerable<string> options, bool autoNumberWires = false) => RunRecipe(recipe, options, autoNumberWires, commit: false);

    /// <summary>
    /// Génère le projet décrit (V6), réduit au standard et aux <paramref name="options"/> choisies : propriétés du dossier, folios (groupe =
    /// section du dossier), macros posées côte à côte (folio de suite créé si besoin), sous-macros sur leurs points d'option. Une seule étape
    /// d'annulation ; une macro refusée est signalée avec sa ligne et les autres sont générées.
    /// </summary>
    public GenerationResult ApplyRecipe(ProjectRecipe recipe, IEnumerable<string> options, bool autoNumberWires = false) => RunRecipe(recipe, options, autoNumberWires, commit: true);

    /// <summary>Comme <see cref="ApplyRecipe"/>, dans la transaction déjà ouverte par l'appelant.</summary>
    internal GenerationResult ApplyRecipeNested(ProjectRecipe recipe, bool autoNumberWires) => RunRecipe(recipe, Array.Empty<string>(), autoNumberWires, commit: true, nested: true);

    private GenerationResult RunRecipe(ProjectRecipe recipe, IEnumerable<string> options, bool autoNumberWires, bool commit, bool nested = false)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var results = new List<GenerationRowResult>();
        var messages = new List<GenerationMessage>();
        var chosen = (options ?? Array.Empty<string>()).ToList();
        var unknown = chosen.Where(o => !recipe.Options().Contains(o, StringComparer.OrdinalIgnoreCase)).ToList();
        if (unknown.Count > 0) messages.Add(new GenerationMessage(0, Text.Format("v6.gen.unknownoptions", string.Join(", ", unknown))));
        var plan = recipe.Filter(chosen);
        if ((_doc.InTransaction && !nested) || plan.Folios.Count == 0) return new GenerationResult(false, Array.Empty<string>(), results, messages);

        var template = ProjectDefaults.NewFolio(_doc.Info, EntityId.New(), "", 1);
        double grid = template.GridSpacing > 0 ? template.GridSpacing : 5;
        var frame = FolioFrame.Of(template);
        double left = frame.Inner.X + Padding, right = frame.Inner.Right - Padding;
        double top = frame.Inner.Y + TopPadding, bottom = frame.Inner.Bottom - TitleBlockReserve;
        var cache = new Dictionary<string, Result<Macro, string>>(StringComparer.OrdinalIgnoreCase);
        Result<Macro, string> Find(string n) => cache.TryGetValue(n, out var r) ? r : cache[n] = _find(n);
        var folioNames = new List<string>();

        using var tx = _doc.Begin(RecipeTransactionName);
        try
        {
            if (plan.Properties.Count > 0 && _doc.Info is { } info)
                tx.Update(info with
                {
                    Name = plan.Properties.TryGetValue("name", out var pn) && pn.Length > 0 ? pn : info.Name,
                    Client = plan.Properties.TryGetValue("client", out var pc) ? pc : info.Client,
                    Job = plan.Properties.TryGetValue("job", out var pj) ? pj : info.Job,
                });
            foreach (var rf in plan.Folios)
            {
                int part = 1;
                Folio NewFolio()
                {
                    int number = _doc.Folios.Select(f => f.Number).DefaultIfEmpty(0).Max() + 1;
                    var name = part == 1 ? rf.Name : Text.Format("v6.gen.folio.next", rf.Name, part);
                    var f = ProjectDefaults.NewFolio(_doc.Info, EntityId.New(), name, number) with { Title = rf.Title };
                    if (rf.Group.Length > 0) f = f with { Properties = f.Properties.With(FolioProps.Section, rf.Group) };
                    tx.Add(f);
                    folioNames.Add(f.Name);
                    return f;
                }
                var folio = NewFolio();
                double cursor = left;
                bool hasRows = false;
                foreach (var rm in rf.Macros)
                {
                    GenerationRowResult Fail(string macro, string error) => new(rm.Line, macro, folio.Name, Array.Empty<string>(), 0, error);
                    var found = Find(rm.Name);
                    if (!found.IsOk) { results.Add(Fail(rm.Name, found.Error ?? Text.Format("gen.err.unknownmacro", rm.Name))); continue; }
                    var macro = found.Value!;
                    var values = rm.Values.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                    var applied = MacroRules.ApplyVariables(macro, values);
                    if (!applied.IsOk) { results.Add(Fail(rm.Name, applied.Error!)); continue; }
                    if (macro.Fragment.Items.Count == 0 || macro.IsMultiFolio) { results.Add(Fail(rm.Name, Text.Get("v6.gen.err.macro"))); continue; }
                    var box = Rect2.Empty;
                    foreach (var e in applied.Value!.Fragment.Items) box = box.Union(EntityGeometry.Bounds(e, _catalog));
                    // macro haute : elle remonte dans la marge intérieure plutôt que d'être refusée pour quelques millimètres
                    bool tall = box.Height > bottom - top;
                    if (box.IsEmpty || box.Width > right - left || box.Height > bottom - top + TopPadding - Padding)
                    {
                        results.Add(Fail(rm.Name, Text.Format("gen.err.toolarge", Math.Round(box.Width), Math.Round(box.Height), Math.Round(right - left), Math.Round(bottom - top))));
                        continue;
                    }
                    double dx = Math.Ceiling((cursor - box.X) / grid) * grid;
                    if (box.X + dx + box.Width > right && hasRows)
                    {
                        part++;
                        folio = NewFolio();
                        cursor = left;
                        dx = Math.Ceiling((cursor - box.X) / grid) * grid;
                    }
                    double dy = tall ? Math.Floor((top - TopPadding + Padding - box.Y) / grid) * grid : Math.Ceiling((top - box.Y) / grid) * grid;
                    var offset = new Vector2(dx, dy);
                    var outcome = _macros.InsertCore(macro, folio.Id, offset, 0, false, values, autoNumberWires, allowNested: true, new MacroInsertOptions { Link = true });
                    if (!outcome.Result.Ok) { results.Add(Fail(rm.Name, outcome.Result.Message)); continue; }
                    cursor = box.X + dx + box.Width + Gap;
                    hasRows = true;
                    results.Add(new GenerationRowResult(rm.Line, rm.Name, folio.Name, outcome.Result.Renamed.Select(x => x.New).Where(t => t.Length > 0).ToList(), outcome.Result.Pasted.Count, null) { Pasted = outcome.Result.Pasted });
                    foreach (var fill in rm.Fills)
                    {
                        var label = rm.Name + " › " + fill.Point;
                        GenerationRowResult FailFill(string error) => new(fill.Line, label, folio.Name, Array.Empty<string>(), 0, error);
                        if (macro.Options.FirstOrDefault(o => string.Equals(o.Name, fill.Point, StringComparison.OrdinalIgnoreCase)) is not { } point)
                        { results.Add(FailFill(Text.Format("v6.mac.nooption", fill.Point, macro.Header.Name))); continue; }
                        var sub = Find(fill.Macro);
                        if (!sub.IsOk) { results.Add(FailFill(sub.Error ?? Text.Format("gen.err.unknownmacro", fill.Macro))); continue; }
                        if (!MacroRules.HasFilter(sub.Value!.Header, point.Filter)) { results.Add(FailFill(Text.Format("v6.mac.filtered", fill.Macro, point.Filter))); continue; }
                        if (sub.Value!.IsMultiFolio) { results.Add(FailFill(Text.Get("v6.gen.err.macro"))); continue; }
                        var at = MacroRules.OptionPosition(macro, point, offset, 0, false);
                        var subOffset = new Vector2(at.X - sub.Value.Header.InsertionPoint.X, at.Y - sub.Value.Header.InsertionPoint.Y);
                        var fv = fill.Values.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                        var so = _macros.InsertCore(sub.Value, folio.Id, subOffset, 0, false, fv, autoNumberWires, allowNested: true, new MacroInsertOptions { Link = true });
                        results.Add(so.Result.Ok
                            ? new GenerationRowResult(fill.Line, label + " : " + fill.Macro, folio.Name, so.Result.Renamed.Select(x => x.New).Where(t => t.Length > 0).ToList(), so.Result.Pasted.Count, null)
                            : FailFill(so.Result.Message));
                    }
                }
            }
            if (commit) { tx.Commit(); return new GenerationResult(true, folioNames, results.OrderBy(r => r.Line).ToList(), messages); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InvalidDataException)
        {
            tx.Rollback();
            return new GenerationResult(false, Array.Empty<string>(), results.Append(new GenerationRowResult(0, "", "", Array.Empty<string>(), 0, ex.Message)).ToList(), messages);
        }
        tx.Rollback();   // aperçu
        return new GenerationResult(false, folioNames, results.OrderBy(r => r.Line).ToList(), messages);
    }

    /// <summary>Comparaison d'en-têtes : sans casse, accents, espaces ni accolades (« {Puissance} » = « puissance »).</summary>
    internal static string Fold(string s)
    {
        var d = (s ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark || char.IsWhiteSpace(ch) || ch is '{' or '}') continue;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }
}
