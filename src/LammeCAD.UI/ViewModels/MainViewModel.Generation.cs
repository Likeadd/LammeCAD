using LammeCAD.Application.Generation;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Paramètre de <c>folio.generate.table</c> (tests, scripts) : chemin du tableau (vide = demandé), macro des lignes sans colonne « macro »
/// (vide = demandée si le tableau n'a pas de colonne « macro »), <see cref="Confirmed"/> : applique sans demander confirmation de l'aperçu.
/// </summary>
public sealed record FolioGenerationArgs(string Path = "", string Macro = "", bool Confirmed = false);

/// <summary>Génération de folios depuis un tableau Excel/CSV : une ligne = une macro paramétrée ; aperçu puis une seule étape d'annulation.</summary>
public sealed partial class MainViewModel
{
    private const int GenerationPreviewLines = 30;

    private FolioGenerationService NewGenerationService() => new(Doc, Catalog, MacroSvc, FindMacro);

    private void RegisterGenerationCommands() =>
        Reg("folio.generate.table", "Générer des folios depuis un tableau…", "Insertion", "F-13", null, p => RunExchange(() => GenerateFromTable(p as FolioGenerationArgs)), _ => Doc != null);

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
