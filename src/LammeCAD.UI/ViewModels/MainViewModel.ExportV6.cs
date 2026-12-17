using LammeCAD.Application.Exchange;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>file.export.selection</c> : fichier, natures (nul = toutes), CSV au lieu d'Excel, objets (nul = sélection du folio actif).</summary>
public sealed record ExportSelectionArgs(string Path, IReadOnlyCollection<ExchangeKind>? Kinds = null, bool Csv = false, IReadOnlyCollection<EntityId>? Only = null);

/// <summary>Paramètre de <c>file.export.config.run</c> : configuration et fichier.</summary>
public sealed record ExportConfigRunArgs(string Name, string Path);

/// <summary>Export d'une sélection et configurations d'export nommées (lot V6 6).</summary>
public sealed partial class MainViewModel
{
    private const string XlsxFilter = "Classeur Excel (*.xlsx)|*.xlsx", CsvFilter = "CSV (*.csv)|*.csv";

    private void RegisterExportV6Commands()
    {
        const string F = "Fichier", M = "F-14";
        Reg("file.export.selection", "Exporter la sélection vers Excel…", F, M, null, p => RunExchange(() => ExportSelection(p as ExportSelectionArgs)),
            p => p is ExportSelectionArgs || HasSelection(p));
        Reg("file.export.config.save", "Enregistrer une configuration d'export…", F, M, null, p => RunExchange(() => SaveExportConfig(p as ExportConfig)));
        Reg("file.export.config.run", "Exporter avec une configuration…", F, M, null, p => RunExchange(() => RunExportConfig(p as ExportConfigRunArgs)));
        Reg("file.export.config.delete", "Supprimer une configuration d'export…", F, M, null, p => RunExchange(() => DeleteExportConfig(p as string)));
    }

    private IReadOnlyCollection<EntityId> CurrentSelection() =>
        ActiveFolio is { Selection.Count: > 0 } f ? f.Selection.Ids.ToList() : throw new InvalidOperationException(Text.Get("v6.exp.noselection"));

    private void ExportSelection(ExportSelectionArgs? given)
    {
        var only = given?.Only ?? CurrentSelection();
        var csv = given?.Csv ?? false;
        var path = given?.Path ?? Ui.PickSaveFile(XlsxFilter, Text.Get("cmd.file.export.selection"), ".xlsx", "selection.xlsx");
        if (string.IsNullOrEmpty(path)) return;
        var kinds = given?.Kinds ?? Enum.GetValues<ExchangeKind>();
        var r = ExportSvc.ExportLists(path, kinds, csv ? ListFormat.Csv : ListFormat.Xlsx, overwrite: true, only: only);
        Log(Text.Format("mvm-output.014", string.Join(", ", r.Files)));
    }

    private string KindName(ExchangeKind k) => Text.Get("v6.exp.kind." + k.ToString().ToLowerInvariant());

    private void SaveExportConfig(ExportConfig? given)
    {
        var config = given;
        if (config == null)
        {
            var yesNo = new[] { Text.Get("p20.yes"), Text.Get("p20.no") };
            var formats = new[] { "Excel (.xlsx)", "CSV" };
            string name = "", format = formats[0], sel = yesNo[1];
            var picks = Enum.GetValues<ExchangeKind>().ToDictionary(k => k, _ => yesNo[0]);
            ExportConfig Build() => new(name.Trim(), picks.Where(kv => kv.Value == yesNo[0]).Select(kv => kv.Key).ToValueList(), format == formats[1], sel == yesNo[0]);
            var fields = new List<FormField> { new(Text.Get("v6.exp.f.name"), () => name, v => name = v) };
            fields.AddRange(Enum.GetValues<ExchangeKind>().Select(k => new FormField(KindName(k), () => picks[k], v => picks[k] = v, yesNo)));
            fields.Add(new FormField(Text.Get("v6.exp.f.format"), () => format, v => format = v, formats));
            fields.Add(new FormField(Text.Get("v6.exp.f.selection"), () => sel, v => sel = v, yesNo));
            string? Validate() { try { ExportConfig.Format(Build()); return null; } catch (ArgumentException ex) { return ex.Message; } }
            if (!Ui.EditForm(Text.Get("cmd.file.export.config.save"), fields, Validate)) return;
            config = Build();
        }
        ExportSvc.SaveConfig(config);
        Log(Text.Format("v6.exp.saved", config.Name));
    }

    private ExportConfig? ChooseExportConfig(string? name, string title)
    {
        var all = ExportSvc.Configs();
        if (name != null)
            return all.FirstOrDefault(c => c.Name == name) ?? throw new InvalidOperationException(Text.Format("v6.exp.unknown", name));
        if (all.Count == 0) { Log(Text.Get("v6.exp.none")); return null; }
        return ChooseIndex(title, Text.Get("v6.exp.f.name"), all.Select(c => c.Name).ToList()) is { } i ? all[i] : null;
    }

    private void RunExportConfig(ExportConfigRunArgs? given)
    {
        if (ChooseExportConfig(given?.Name, Text.Get("cmd.file.export.config.run")) is not { } c) return;
        var path = given?.Path ?? (c.Csv ? Ui.PickSaveFile(CsvFilter, c.Name, ".csv", c.Name + ".csv") : Ui.PickSaveFile(XlsxFilter, c.Name, ".xlsx", c.Name + ".xlsx"));
        if (string.IsNullOrEmpty(path)) return;
        var r = ExportSvc.ExportLists(path, c.Kinds, c.Csv ? ListFormat.Csv : ListFormat.Xlsx, overwrite: true, only: c.SelectionOnly ? CurrentSelection() : null);
        Log(Text.Format("mvm-output.014", string.Join(", ", r.Files)));
    }

    private void DeleteExportConfig(string? given)
    {
        if (ChooseExportConfig(given, Text.Get("cmd.file.export.config.delete")) is not { } c) return;
        ExportSvc.RemoveConfig(c.Name);
        Log(Text.Format("v6.exp.deleted", c.Name));
    }
}
