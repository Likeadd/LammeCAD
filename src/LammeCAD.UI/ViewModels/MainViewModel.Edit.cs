using System.Globalization;
using System.Text;
using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.UI.ViewModels;

/// <summary>Édition quotidienne (spec P12 L1) : presse-papiers, pivoter, miroir, renommer, inverser la sélection, vue, remplacer, rechercher.</summary>
public sealed partial class MainViewModel
{
    private IClipboardPort? _clipPort;
    private const int PreviewLines = 30;

    public ClipboardService ClipboardSvc { get; private set; } = null!;
    public EditService Edits { get; private set; } = null!;
    public SymbolReplaceService SymbolReplacer { get; private set; } = null!;
    public FindReplaceService Finder { get; private set; } = null!;

    /// <summary>Barre d'état : accrochage à la grille actif / inactif (« ACCR. »).</summary>
    public string SnapStatusText => Text.Get(Snapper == null || Snapper.GridEnabled ? "p12.snap.on" : "p12.snap.off");

    private void CreateEditServices()
    {
        _clipPort ??= _opt.Clipboard ?? new WpfClipboardPort();
        Snapper.GridEnabled = UiPrefs.SnapToGrid;
        Snapper.ObjectSnapEnabled = _objectSnap;
        ClipboardSvc = new ClipboardService(Doc, Catalog, Tagging, _clipPort);
        Edits = new EditService(Doc, Index);
        CreateDraftingServices();
        SymbolReplacer = new SymbolReplaceService(Doc, Index);
        Finder = new FindReplaceService(Doc, Catalog);
        OnPropertyChanged(nameof(SnapStatusText));
    }

    private void RegisterEditCommands()
    {
        const string E = "Édition", V = "Affichage", C = "Composants";
        Reg("edit.cut", "Couper", E, "F-02", "Ctrl+X", _ => Cut(), HasSelection, sep: true);
        Reg("edit.copy", "Copier", E, "F-02", "Ctrl+C", _ => Copy(), HasSelection);
        Reg("edit.paste", "Coller", E, "F-02", "Ctrl+V", _ => Paste(), HasFolio);
        Reg("edit.paste.in.place", "Coller en place", E, "F-02", "Ctrl+Shift+V", _ => PasteInPlace(), HasFolio);
        Reg("edit.duplicate", "Dupliquer", E, "F-02", "Ctrl+D", _ => Duplicate(), HasSelection);
        Reg("edit.rotate", "Pivoter", E, "F-05", "R", _ => Rotate(1), HasFolio, sep: true);
        Reg("edit.rotate.ccw", "Pivoter (sens inverse)", E, "F-05", "Shift+R", _ => Rotate(-1), HasFolio);
        Reg("edit.mirror", "Miroir", E, "F-05", "M", _ => Mirror(), HasFolio);
        Reg("edit.rename", "Renommer…", E, "F-02", "F2", _ => RenameSelection(), HasFolio);
        Reg("edit.select.invert", "Inverser la sélection", E, "F-02", "Ctrl+Shift+I",
            _ => ActiveFolio!.Selection.Set(Edits.InvertSelection(ActiveFolio.FolioId, ActiveFolio.Selection.Ids)), HasFolio);
        Reg("edit.find", "Rechercher…", E, "F-02", "Ctrl+F", p => Find(p as string), sep: true);
        Reg("edit.find.replace", "Rechercher et remplacer…", E, "F-02", "Ctrl+H", _ => FindAndReplace());
        Reg("view.grid.toggle", "Afficher la grille", V, "F-02", "F7", _ => ToggleGrid(), sep: true);
        Reg("view.snap.toggle", "Accrochage à la grille", V, "F-02", "F9", _ => ToggleSnap());
        Reg("view.rulers.toggle", "Règles graduées", V, "F-02", "Ctrl+R", _ => ToggleRulers());
        Reg("symbol.replace", "Remplacer le symbole…", C, "F-03", null, p => ReplaceSymbol(p as string), HasOneSymbol, sep: true);
        Reg("component.replace", "Remplacer le composant…", C, "F-09", null, _ => ReplaceComponent(), HasFolio);
    }

    private void Refuse(string message)
    {
        Log(message);
        Ui.Warn(message);
    }

    // ---------- presse-papiers ----------

    private void Copy()
    {
        var f = ActiveFolio!;
        if (ClipboardSvc.Copy(f.FolioId, f.Selection.Ids.ToList()) is { } err) Refuse(err);
        else Log(Text.Format("p12.copy.done", ClipboardSvc.Internal!.Items.Count));
    }

    private void Cut()
    {
        var f = ActiveFolio!;
        if (ClipboardSvc.Cut(f.FolioId, f.Selection.Ids.ToList()) is { } err) Refuse(err);
        else Log(Text.Format("p12.cut.done", ClipboardSvc.Internal!.Items.Count));
    }

    private void Paste()
    {
        var r = ClipboardSvc.Read();
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var f = ActiveFolio!;
        f.SetTool(new PasteTool(f.Context, ClipboardSvc, r.Value!, ReportPaste));
    }

    private void PasteInPlace()
    {
        var r = ClipboardSvc.Read();
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var f = ActiveFolio!;
        var res = ClipboardSvc.PasteInPlace(r.Value!, f.FolioId);
        if (res.Ok) f.Selection.Set(res.Pasted);
        ReportPaste(res);
    }

    private void Duplicate()
    {
        var f = ActiveFolio!;
        var res = ClipboardSvc.Duplicate(f.FolioId, f.Selection.Ids.ToList());
        if (res.Ok) f.Selection.Set(res.Pasted);
        ReportPaste(res);
    }

    /// <summary>Résultat d'un collage dans le panneau Résultats (repères renumérotés, liens perdus, avertissements) ; refus affiché.</summary>
    private void ReportPaste(PasteResult r)
    {
        if (!r.Ok) { Refuse(r.Message); return; }
        Log(r.Message);
        foreach (var (o, n) in r.Renamed) Log(Text.Format("p12.paste.renamed", o, n));
        foreach (var w in r.Warnings) Log(w);
    }

    // ---------- transformations ----------

    private void Rotate(int dir)
    {
        var f = ActiveFolio!;
        if (f.Tool is not SelectTool) { f.SendKey(dir > 0 ? ToolKey.Rotate : ToolKey.RotateBack); return; }
        if (f.Selection.Count == 0) return;
        Report(Edits.Rotate(f.FolioId, f.Selection.Ids.ToList(), dir));
    }

    private void Mirror()
    {
        var f = ActiveFolio!;
        if (f.Tool is not SelectTool) { f.SendKey(ToolKey.Mirror); return; }
        if (f.Selection.Count == 0) return;
        Report(Edits.Mirror(f.FolioId, f.Selection.Ids.ToList()));
    }

    private void Report(EditResult r)
    {
        if (!r.Ok) Refuse(r.Message ?? "");
        else if (r.Message != null) Log(r.Message);
    }

    // ---------- renommer ----------

    /// <summary>F2 contextuel : équipement → repère ; texte → contenu ; fil → repère manuel de fil ; rien → folio.</summary>
    private void RenameSelection()
    {
        var f = ActiveFolio!;
        var ids = f.Selection.Ids.ToList();
        if (ids.Count == 0) { RenameFolio(); return; }
        if (ids.Count != 1) { Log(Text.Get("p12.rename.single")); return; }
        var e = Doc.Get(ids[0]);
        if (e != null && GeneratedContent.IsGenerated(e)) { Refuse(Text.Get("p12.edit.generated")); return; }
        switch (e)
        {
            case SymbolInstance:
                RenameComponent(null);
                break;
            case TextItem t:
                var text = Ui.PromptText(Text.Get("p12.rename.text.title"), Text.Get("p12.rename.text.label"), t.Text);
                if (text != null) RunTagging(() => Edits.EditText(t.Id, text));
                break;
            case Wire:
                if (Registry.Find("wire.number.manual") != null) Registry.Execute("wire.number.manual");
                else Log(Text.Get("p12.rename.wire.unavailable"));
                break;
            default:
                Log(Text.Get("p12.rename.unsupported"));
                break;
        }
    }

    // ---------- vue ----------

    internal void SaveUiPrefs()
    {
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.035") + ex.Message); }
    }

    private void ToggleGrid()
    {
        Options.ShowGrid = UiPrefs.ShowGrid = !Options.ShowGrid;
        SaveUiPrefs();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    private void ToggleSnap()
    {
        Snapper.GridEnabled = UiPrefs.SnapToGrid = !Snapper.GridEnabled;
        SaveUiPrefs();
        OnPropertyChanged(nameof(SnapStatusText));
    }

    private void ToggleRulers()
    {
        Options.ShowRulers = UiPrefs.ShowRulers = !Options.ShowRulers;
        SaveUiPrefs();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    // ---------- remplacer ----------

    private void ReplaceSymbol(string? key)
    {
        var sym = Doc.Get<SymbolInstance>(SelectedSymbols()[0])!;
        if (key == null)
        {
            key = Ui.PickSymbol(new SymbolPickerViewModel(this, sym));
            if (key?.Length == 0) key = Ui.PromptText(Text.Get("p12.replace.symbol.title"), Text.Get("p12.replace.symbol.label"), sym.SymbolKey);
        }
        if (string.IsNullOrWhiteSpace(key)) return;
        var plan = SymbolReplacer.Plan(new[] { sym.Id }, key.Trim(), force: false);
        var item = plan.Items.Single();
        if (item.Refusal != null && item.MissingPins.Count > 0)
        {
            if (!Ui.AskYesNo(Text.Format("p12.replace.force", string.Join(", ", item.MissingPins)), warning: true)) return;
            plan = SymbolReplacer.Plan(new[] { sym.Id }, key.Trim(), force: true);
            item = plan.Items.Single();
        }
        if (item.Refusal != null) { Refuse(Text.Format("p12.replace.refusedone", item.Refusal)); return; }
        RunTagging(() => ReportReplace(SymbolReplacer.Apply(plan, Text.Get("p12.tx.replace.symbol"))));
    }

    private void ReplaceComponent()
    {
        var f = ActiveFolio!;
        var selectedKey = SelectedSymbols().Select(i => Doc.Get<SymbolInstance>(i)!.SymbolKey).FirstOrDefault() ?? "";
        var picked = Ui.PickSymbol(new SymbolPickerViewModel(this, SelectedSymbols().Select(i => Doc.Get<SymbolInstance>(i)).FirstOrDefault()));
        if (picked == null) return;
        string oldKey = selectedKey, newKey = picked, scope = Text.Get("p12.scope.folio"), force = Text.Get("p12.no");
        var scopes = new[] { Text.Get("p12.scope.selection"), Text.Get("p12.scope.folio"), Text.Get("p12.scope.project") };
        var yesNo = new[] { Text.Get("p12.no"), Text.Get("p12.yes") };
        var fields = new List<FormField>
        {
            new(Text.Get("p12.replace.old"), () => oldKey, v => oldKey = v.Trim()),
            new(Text.Get("p12.replace.new"), () => newKey, v => newKey = v.Trim()),
            new(Text.Get("p12.replace.scope"), () => scope, v => scope = v, scopes),
            new(Text.Get("p12.replace.forcefield"), () => force, v => force = v, yesNo),
        };
        if (!Ui.EditForm(Text.Get("cmd.component.replace"), fields, () => oldKey.Length == 0 || newKey.Length == 0 ? Text.Get("p12.replace.keys") : null)) return;
        IEnumerable<EntityId> ids = scope == scopes[0] ? f.Selection.Ids.ToList()
            : scope == scopes[2] ? Doc.All<SymbolInstance>().Select(s => s.Id).ToList()
            : Doc.EntitiesOf(f.FolioId).Select(e => e.Id).ToList();
        var plan = SymbolReplacer.PlanComponent(ids, oldKey, newKey, force == yesNo[1]);
        if (plan.Items.Count == 0) { Refuse(Text.Format("p12.replace.none", oldKey)); return; }
        bool partial = false;
        if (plan.Refused.Any())
        {
            var sb = new StringBuilder(Text.Format("p12.replace.partial", plan.Accepted.Count(), plan.Refused.Count()));
            foreach (var r in plan.Refused.Take(PreviewLines)) sb.AppendLine().Append("- ").Append(DescribeEntity(r.Symbol)).Append(" : ").Append(r.Refusal);
            if (!plan.Accepted.Any()) { Refuse(sb.ToString()); return; }
            if (!Ui.AskYesNo(sb.ToString(), warning: true)) return;
            partial = true;
        }
        RunTagging(() => ReportReplace(SymbolReplacer.Apply(plan, Text.Get("p12.tx.replace.component"), partial)));
    }

    private void ReportReplace(ReplaceResult r)
    {
        Log(Text.Format("p12.replace.done", r.Replaced));
        if (r.DetachedLinks > 0) Log(Text.Format("p12.replace.detached", r.DetachedLinks));
        if (r.Disconnected > 0) Log(Text.Format("p12.edit.disconnected", r.Disconnected));
    }

    private string DescribeEntity(EntityId id) => Doc.Get(id) switch
    {
        SymbolInstance s => $"{(TagOf(s) is { Length: > 0 } t ? t : s.SymbolKey)} ({FolioName(s.FolioId)})",
        Component c => c.Tag,
        TextItem t => $"« {t.Text} » ({FolioName(t.FolioId)})",
        Wire w => $"{Text.Get("p12.find.wire")} {w.Number} ({FolioName(w.FolioId)})",
        Folio fo => fo.Name,
        _ => id.ToString(),
    };

    private string FolioName(EntityId folio) => Doc.Get<Folio>(folio) is { } f ? $"{f.Number} - {f.Name}" : "";

    // ---------- rechercher ----------

    private FindQuery? AskQuery(bool withReplacement, out string replacement)
    {
        string pattern = "", repl = "", fieldsChoice = Text.Get("p12.find.all"), caseC = Text.Get("p12.no"), word = Text.Get("p12.no"), regex = Text.Get("p12.no");
        var yesNo = new[] { Text.Get("p12.no"), Text.Get("p12.yes") };
        var kinds = new (string Label, FindFields Flag)[]
        {
            (Text.Get("p12.find.all"), FindFields.All), (Text.Get("p12.find.texts"), FindFields.Texts), (Text.Get("p12.find.tags"), FindFields.Tags),
            (Text.Get("p12.find.wires"), FindFields.WireNumbers), (Text.Get("p12.find.attributes"), FindFields.Attributes), (Text.Get("p12.find.folios"), FindFields.FolioTitles),
        };
        var fields = new List<FormField> { new(Text.Get("p12.find.pattern"), () => pattern, v => pattern = v) };
        if (withReplacement) fields.Add(new(Text.Get("p12.find.replacement"), () => repl, v => repl = v));
        fields.Add(new(Text.Get("p12.find.fields"), () => fieldsChoice, v => fieldsChoice = v, kinds.Select(k => k.Label).ToList()));
        fields.Add(new(Text.Get("p12.find.case"), () => caseC, v => caseC = v, yesNo));
        fields.Add(new(Text.Get("p12.find.word"), () => word, v => word = v, yesNo));
        fields.Add(new(Text.Get("p12.find.regex"), () => regex, v => regex = v, yesNo));
        replacement = "";
        if (!Ui.EditForm(Text.Get(withReplacement ? "cmd.edit.find.replace" : "cmd.edit.find"), fields, () => pattern.Length == 0 ? Text.Get("p12.find.empty") : null)) return null;
        replacement = repl;
        var flag = kinds.FirstOrDefault(k => k.Label == fieldsChoice).Flag;
        return new FindQuery(pattern, flag == FindFields.None ? FindFields.All : flag, caseC == yesNo[1], word == yesNo[1], regex == yesNo[1]);
    }

    private void Find(string? pattern)
    {
        var q = pattern != null ? new FindQuery(pattern) : AskQuery(false, out _);
        if (q == null) return;
        var r = Finder.Plan(q, null);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var rows = r.Value!.Rows;
        Log(Text.Format("p12.find.count", rows.Count));
        foreach (var m in rows.Take(PreviewLines)) Log($"  {DescribeEntity(m.Entity)} · {m.Field} : {m.Before}");
        if (rows.FirstOrDefault(m => NavigableOf(m.Entity) != null) is { } first) NavigateTo(NavigableOf(first.Entity)!.Value);
    }

    /// <summary>Entité de folio à cadrer pour une ligne (composant → première représentation).</summary>
    private EntityId? NavigableOf(EntityId id) => Doc.Get(id) switch
    {
        FolioEntity e => e.Id,
        Component c => Doc.SymbolsOf(c.Id).Select(s => (EntityId?)s.Id).FirstOrDefault(),
        _ => null,
    };

    private void FindAndReplace()
    {
        var q = AskQuery(true, out var replacement);
        if (q == null) return;
        var r = Finder.Plan(q, replacement);
        if (!r.IsOk) { Refuse(r.Error!); return; }
        var plan = r.Value!;
        if (plan.Rows.Count == 0) { Log(Text.Format("p12.find.count", 0)); return; }
        var sb = new StringBuilder(Text.Format("p12.find.preview", plan.Accepted, plan.Rows.Count - plan.Accepted));
        foreach (var m in plan.Rows.Take(PreviewLines))
        {
            sb.AppendLine().Append(DescribeEntity(m.Entity)).Append(" · ").Append(m.Before).Append(" → ").Append(m.After);
            if (m.Locked) sb.Append(' ').Append(Text.Get("p12.find.locked"));
            if (m.Refusal != null) sb.Append(" [").Append(m.Refusal).Append(']');
        }
        if (plan.Rows.Count > PreviewLines) sb.AppendLine().Append(string.Format(CultureInfo.InvariantCulture, "… (+{0})", plan.Rows.Count - PreviewLines));
        if (plan.Accepted == 0) { Refuse(sb.ToString()); return; }
        if (!Ui.AskYesNo(sb.ToString())) return;
        RunTagging(() => Log(Text.Format("p12.find.applied", Finder.Apply(plan))));
    }
}
