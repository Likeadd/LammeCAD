using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>titleblock.insert</c> : folios visés (nul = folio actif) et identifiant du cartouche (vide = suivre le projet).</summary>
public sealed record TitleBlockAssignArgs(string TemplateId, IReadOnlyList<EntityId>? Folios = null);

/// <summary>Paramètre de <c>titleblock.export</c> : identifiant du cartouche et chemin du fichier (vide = demandé à l'utilisateur).</summary>
public sealed record TitleBlockExportArgs(string Id, string Path = "", bool Overwrite = false);

/// <summary>Paramètre de <c>titleblock.variables</c> : folio (nul = projet) et variables sans préfixe <c>var.</c> (valeur blanche = retirée).</summary>
public sealed record TitleBlockVariablesArgs(EntityId? Folio, IReadOnlyDictionary<string, string> Values);

/// <summary>Cartouches du projet (spec P14 L4-b, menus Fichier et Insertion, F-13/F-14) : affectation par folio, import, export, suppression, variables.</summary>
public sealed partial class MainViewModel
{
    private const string TitleBlockFilter = "Cartouche LammeCAD (*.vtb)|*.vtb|JSON (*.json)|*.json";

    private void RegisterTitleBlockCommands()
    {
        const string I = "Insertion", F = "Fichier", M = "F-13";
        Reg("titleblock.insert", "Affecter un cartouche aux folios", I, M, null, p => RunExchange(() => AssignTitleBlock(p as TitleBlockAssignArgs)), HasFolio, sep: true);
        Reg("titleblock.variables", "Variables du cartouche", I, M, null, p => RunExchange(() => TitleBlockVariables(p as TitleBlockVariablesArgs)), HasFolio);
        Reg("titleblock.import", "Importer un cartouche", F, "F-14", null, p => RunExchange(() => ImportTitleBlock(p as string)));
        Reg("titleblock.export", "Exporter le cartouche", F, "F-14", null, p => RunExchange(() => ExportTitleBlock(p as TitleBlockExportArgs)));
        Reg("titleblock.delete", "Supprimer un cartouche du projet", F, "F-14", null, p => RunExchange(() => DeleteTitleBlock(p as string)),
            _ => PrintSvc.Definitions.Count > 0);
        RegisterTitleBlockEditingCommands();
        RegisterFolioAppearanceCommands();
    }

    private static readonly string[] BuiltInTitleBlocks = TitleBlocks.BuiltIns.Select(t => t.Id).ToArray();

    private List<string> TitleBlockIds() => BuiltInTitleBlocks.Concat(PrintSvc.Definitions.Select(d => d.Template.Id)).ToList();

    /// <summary>Applique un plan : refus = message (exception interceptée par <c>RunExchange</c>), avertissements au journal.</summary>
    private int ApplyTitleBlockPlan(TitleBlockPlan plan)
    {
        foreach (var w in plan.Warnings) Log(w);
        return PrintSvc.ApplyTitleBlock(plan);
    }

    private void AssignTitleBlock(TitleBlockAssignArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var follow = Text.Get("p14.l4b.follow");
            var scopes = new[] { Text.Get("p14.l4b.scope.active"), Text.Get("p14.l4b.scope.all") };
            string current = Doc.Get<Folio>(ActiveFolio!.FolioId) is { } af
                && af.Properties.TryGetValue(TitleBlocks.FolioSettingTemplate, out var cur) && cur.Trim().Length > 0 ? cur.Trim() : follow;
            string chosen = current, scope = scopes[0];
            var choices = new[] { follow }.Concat(TitleBlockIds()).ToList();
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4b.f.template"), () => chosen, v => chosen = v, choices),
                new(Text.Get("p14.l4b.f.scope"), () => scope, v => scope = v, scopes),
            };
            if (!Ui.EditForm(Text.Get("cmd.titleblock.insert"), fields, () => choices.Contains(chosen) && scopes.Contains(scope) ? null : Text.Get("p14.l4b.bad.choice"))) return;
            args = new TitleBlockAssignArgs(chosen == follow ? "" : chosen,
                scope == scopes[1] ? Doc.Folios.Select(f => f.Id).ToList() : new[] { ActiveFolio!.FolioId });
        }
        var ids = args.Folios ?? new[] { ActiveFolio?.FolioId ?? throw new InvalidOperationException(Text.Get("p14.l4b.nofolio")) };
        var n = ApplyTitleBlockPlan(PrintSvc.PlanFolioTitleBlock(ids, args.TemplateId));
        Log(Text.Format("p14.l4b.assign.done", n, args.TemplateId.Length == 0 ? Text.Get("p14.l4b.follow") : args.TemplateId));
    }

    private void TitleBlockVariables(TitleBlockVariablesArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var scopes = new[] { Text.Get("p14.l4b.scope.project"), Text.Get("p14.l4b.scope.active") };
            string scope = scopes[0], name = "", value = "";
            var fields = new List<FormField>
            {
                new(Text.Get("p14.l4b.f.varscope"), () => scope, v => scope = v, scopes),
                new(Text.Get("p14.l4b.f.varname"), () => name, v => name = v.Trim()),
                new(Text.Get("p14.l4b.f.varvalue"), () => value, v => value = v),
            };
            string? Check()
            {
                var plan = PrintSvc.PlanVariables(scope == scopes[1] ? ActiveFolio!.FolioId : null, new Dictionary<string, string> { [name] = value });
                return plan.Refusals.Count > 0 ? plan.Refusals[0] : null;
            }
            if (!Ui.EditForm(Text.Get("cmd.titleblock.variables"), fields, Check)) return;
            args = new TitleBlockVariablesArgs(scope == scopes[1] ? ActiveFolio!.FolioId : null, new Dictionary<string, string> { [name] = value });
        }
        var n = ApplyTitleBlockPlan(PrintSvc.PlanVariables(args.Folio, args.Values));
        Log(Text.Format("p14.l4b.vars.done", args.Values.Count, n));
    }

    private void ImportTitleBlock(string? path)
    {
        path ??= Ui.PickOpenFile(TitleBlockFilter, Text.Get("cmd.titleblock.import"));
        if (path == null) return;
        // I14 : taille bornée AVANT lecture.
        var info = new FileInfo(path);
        if (!info.Exists) throw new IOException(Text.Format("p14.l4b.import.missing", path));
        if (info.Length > TitleBlocks.MaxBytes) throw new InvalidOperationException(Text.Format("p14.l4b.import.toobig", info.Length, TitleBlocks.MaxBytes));
        var plan = PrintSvc.PlanImportTitleBlock(File.ReadAllBytes(path), Path.GetFileNameWithoutExtension(path));
        ApplyTitleBlockPlan(plan);
        Log(Text.Format("p14.l4b.import.done", ((TitleBlockDefinition)plan.Added[0]).Template.Id));
    }

    private void ExportTitleBlock(TitleBlockExportArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var choices = TitleBlockIds();
            string chosen = choices[0];
            var fields = new List<FormField> { new(Text.Get("p14.l4b.f.template"), () => chosen, v => chosen = v, choices) };
            if (!Ui.EditForm(Text.Get("cmd.titleblock.export"), fields, () => choices.Contains(chosen) ? null : Text.Get("p14.l4b.bad.choice"))) return;
            args = new TitleBlockExportArgs(chosen);
        }
        var bytes = PrintSvc.ExportTitleBlock(args.Id);
        var path = args.Path.Length > 0 ? args.Path : Ui.PickSaveFile(TitleBlockFilter, Text.Get("cmd.titleblock.export"), ".vtb", args.Id);
        if (path == null) return;
        // I13 : temporaire unique dans le même dossier puis remplacement ; échec = destination inchangée (IOException interceptée par RunExchange).
        new AtomicFileWriter().Write(path, s => s.Write(bytes), args.Overwrite || args.Path.Length == 0);
        Log(Text.Format("p14.l4b.export.done", args.Id, path));
    }

    private void DeleteTitleBlock(string? given)
    {
        var id = given;
        if (id == null)
        {
            var choices = PrintSvc.Definitions.Select(d => d.Template.Id).ToList();
            if (choices.Count == 0) return;
            string chosen = choices[0];
            var fields = new List<FormField> { new(Text.Get("p14.l4b.f.template"), () => chosen, v => chosen = v, choices) };
            if (!Ui.EditForm(Text.Get("cmd.titleblock.delete"), fields, () => choices.Contains(chosen) ? null : Text.Get("p14.l4b.bad.choice"))) return;
            id = chosen;
        }
        var def = PrintSvc.Definitions.FirstOrDefault(d => d.Template.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(Text.Format("p14.l4b.unknown", id));
        ApplyTitleBlockPlan(PrintSvc.PlanDeleteTitleBlock(def.Id));
        Log(Text.Format("p14.l4b.delete.done", id));
    }
}
