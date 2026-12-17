using System.IO;
using LammeCAD.Application.Generation;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Generation;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>folio.generate.table</c> (tests, scripts) : chemin du tableau (vide = demandé), macro des lignes sans colonne « macro »
/// (vide = demandée si le tableau n'a pas de colonne « macro »), <see cref="Confirmed"/> : applique sans demander confirmation de l'aperçu.
/// </summary>
public sealed record FolioGenerationArgs(string Path = "", string Macro = "", bool Confirmed = false);

/// <summary>Paramètre de <c>project.recipe.run</c> : description XML, options retenues (nul = demandées), application sans confirmation.</summary>
public sealed record ProjectRecipeArgs(string Path = "", IReadOnlyList<string>? Options = null, bool Confirmed = false);

/// <summary>Génération de folios depuis un tableau Excel/CSV : une ligne = une macro paramétrée ; aperçu puis une seule étape d'annulation.</summary>
public sealed partial class MainViewModel
{
    private const int GenerationPreviewLines = 30;

    private FolioGenerationService NewGenerationService() => new(Doc, Catalog, MacroSvc, FindMacro);

    private const string RecipeFilter = "Description de projet (*.xml)|*.xml";

    private void RegisterGenerationCommands()
    {
        Reg("folio.generate.table", "Générer des folios depuis un tableau…", "Insertion", "F-13", null, p => RunExchange(() => GenerateFromTable(p as FolioGenerationArgs)), _ => Doc != null);
        Reg("project.recipe.run", "Générer le projet depuis une description XML…", "Insertion", "F-13", null, p => RunExchange(() => GenerateFromRecipe(p as ProjectRecipeArgs)), _ => Doc != null);
        Reg("project.recipe.template", "Enregistrer un modèle de description XML…", "Insertion", "F-13", null, p => RunExchange(() => SaveRecipeTemplate(p as string)));
    }

    /// <summary>Dernier résultat de génération depuis une description (tests, journal).</summary>
    public GenerationResult? LastRecipeResult { get; private set; }

    private void GenerateFromRecipe(ProjectRecipeArgs? args)
    {
        var path = args is { Path.Length: > 0 } ? args.Path : Ui.PickOpenFile(RecipeFilter, Text.Get("cmd.project.recipe.run"));
        if (string.IsNullOrEmpty(path)) return;
        if (new FileInfo(path).Length > ProjectRecipeXml.MaxChars * 4L) { Refuse(Text.Format("v6.gen.toolarge", ProjectRecipeXml.MaxChars)); return; }
        var parsed = ProjectRecipeXml.Parse(File.ReadAllText(path));
        if (!parsed.IsOk) { Refuse(Text.Format("v6.gen.invalid", parsed.Error)); return; }
        var recipe = parsed.Value!;
        var chosen = args?.Options?.ToList();
        if (chosen == null)
        {
            chosen = new List<string>();
            var all = recipe.Options();
            if (all.Count > 0)
            {
                var yesNo = new[] { Text.Get("p20.yes"), Text.Get("p20.no") };
                var picks = all.ToDictionary(o => o, _ => yesNo[1], StringComparer.OrdinalIgnoreCase);
                var fields = all.Select(o => new FormField(Text.Format("v6.gen.f.option", o), () => picks[o], v => picks[o] = v, yesNo)).ToList();
                if (!Ui.EditForm(Text.Get("cmd.project.recipe.run"), fields, () => null)) return;
                chosen = all.Where(o => picks[o] == yesNo[0]).ToList();
            }
        }
        var svc = NewGenerationService();
        var preview = svc.PreviewRecipe(recipe, chosen, AutoNumberWires);
        var text = Text.Format("v6.gen.options", chosen.Count == 0 ? Text.Get("v6.gen.standard") : string.Join(", ", chosen)) + Environment.NewLine + preview.Describe();
        foreach (var line in text.Split('\n')) Log(line.TrimEnd());
        if (preview.Inserted == 0) { Ui.Warn(Text.Get("gen.nothing") + Environment.NewLine + Truncate(text)); return; }
        if (args?.Confirmed != true && !Ui.AskYesNo(Truncate(text) + Environment.NewLine + Environment.NewLine + Text.Get("gen.confirm"))) return;
        var result = svc.ApplyRecipe(recipe, chosen, AutoNumberWires);
        LastRecipeResult = result;
        Log(result.Applied ? Text.Format("gen.done", result.Folios.Count, result.Inserted, result.Errors) : Text.Get("gen.nothing"));
    }

    /// <summary>Modèle de description : un groupe, un folio standard (alimentation, voyant) et un folio d'option (départ moteur).</summary>
    internal static ProjectRecipe RecipeTemplate() => new(
        ValueMap.Empty.With("name", "Projet généré").With("client", "").With("job", ""),
        ValueList.Of(
            new RecipeFolio("Alimentation", "Alimentation et signalisation", "Puissance", "", ValueList.Of(
                new RecipeMacro(StarterMacros.Supply24V, ValueMap.Empty, "", ValueList<RecipeFill>.Empty, 0),
                new RecipeMacro(StarterMacros.PilotLight, ValueMap.Empty.With("LIBELLE", "Sous tension"), "", ValueList<RecipeFill>.Empty, 0)), 0),
            new RecipeFolio("Départs", "Départs moteurs", "Puissance", "option1", ValueList.Of(
                new RecipeMacro(StarterMacros.DirectStarter, ValueMap.Empty.With("DEPART", "M1"), "", ValueList<RecipeFill>.Empty, 0)), 0)));

    private void SaveRecipeTemplate(string? given)
    {
        var path = given ?? Ui.PickSaveFile(RecipeFilter, Text.Get("cmd.project.recipe.template"), ".xml", "description-projet.xml");
        if (string.IsNullOrEmpty(path)) return;
        var bytes = new System.Text.UTF8Encoding(false).GetBytes(ProjectRecipeXml.Write(RecipeTemplate()));
        new AtomicFileWriter().Write(path, s => s.Write(bytes), given == null);
        Log(Text.Format("v6.gen.template", path));
    }

    private void GenerateFromTable(FolioGenerationArgs? args)
    {
        var path = args is { Path.Length: > 0 } ? args.Path : Ui.PickOpenFile(TableOpenFilter, Text.Get("gen.pick.title"));
        if (string.IsNullOrEmpty(path)) return;
        var table = TabularReader.ReadTable(path);
        var svc = NewGenerationService();
        var options = new GenerationOptions(args is { Macro.Length: > 0 } ? args.Macro : null, AutoNumberWires);
        var plan = svc.Plan(table, options);
        if (plan.Rows.Count == 0 && plan.Messages.Any(m => m.Text == Text.Get("gen.err.nomacrocolumn")))
        {
            var name = Ui.PromptText(Text.Get("gen.pick.title"), Text.Get("gen.macro.prompt"), "");
            if (string.IsNullOrWhiteSpace(name)) return;
            options = options with { DefaultMacro = name.Trim() };
            plan = svc.Plan(table, options);
        }
        var preview = svc.Preview(plan, options);
        var text = preview.Describe();
        foreach (var line in text.Split('\n')) Log(line.TrimEnd());
        if (preview.Inserted == 0) { Ui.Warn(Text.Get("gen.nothing") + Environment.NewLine + Truncate(text)); return; }
        if (args?.Confirmed != true && !Ui.AskYesNo(Truncate(text) + Environment.NewLine + Environment.NewLine + Text.Get("gen.confirm"))) return;
        var result = svc.Apply(plan, options);
        Log(result.Applied ? Text.Format("gen.done", result.Folios.Count, result.Inserted, result.Errors) : Text.Get("gen.nothing"));
    }

    private static string Truncate(string text)
    {
        var lines = text.Split('\n');
        return lines.Length <= GenerationPreviewLines ? text : string.Join('\n', lines.Take(GenerationPreviewLines)) + Environment.NewLine + Text.Format("gen.more", lines.Length - GenerationPreviewLines);
    }
}
