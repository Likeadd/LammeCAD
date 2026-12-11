using LammeCAD.Domain.Projects;
using System.Globalization;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Editing;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Potentials;
using LammeCAD.Rendering;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>wire.color.assign</c> (tests, scripts) : code IEC 60757 (vide = retirer) et portée.</summary>
public sealed record WireColorArgs(string Color, bool WholePotential = false);

/// <summary>Paramètre de <c>component.attribute.edit</c> (tests, scripts) : lignes du composant (nul = inchangé) et du symbole.</summary>
public sealed record AttributeEditArgs(IReadOnlyList<KeyValuePair<string, string>>? Component, IReadOnlyList<KeyValuePair<string, string>> Symbol);

/// <summary>
/// Usage quotidien, lot L2 (spec P12 § 6-7) : propriétés et attributs du composant, affectation de repère, propriétés du câble, « Aller à »
/// lié ; repère manuel, coupure, couleur, tracé et longueur indicative des fils.
/// </summary>
public sealed partial class MainViewModel
{
    public WireService Wires { get; private set; } = null!;
    public ComponentPropertiesService ComponentProps { get; private set; } = null!;

    /// <summary>Dernier tracé (<c>wire.trace</c>) : lignes « folio · élément » ; vide quand le tracé est effacé (Échap).</summary>
    public IReadOnlyList<string> TraceRows { get; private set; } = Array.Empty<string>();

    /// <summary>Dernière estimation de longueur des fils (<c>wire.length.calc</c>), jamais stockée dans le projet.</summary>
    public WireLengthReport? LastWireLengths { get; private set; }

    private void CreateDailyServices()
    {
        Wires = new WireService(Doc, Catalog, Potentials);
        ComponentProps = new ComponentPropertiesService(Doc, Catalog, Tagging, () => ArticleCatalog);
        ClearTrace();
        LastWireLengths = null;
    }

    private void RegisterDailyCommands()
    {
        const string C = "Composants", W = "Fils/Câbles", F = "Fenêtre";
        Reg("component.edit.properties", "Propriétés du composant…", C, "F-05", "Alt+Enter", p => RunTagging(() => EditComponentProperties(p as ComponentProperties)), HasSymbolSelection, sep: true);
        Reg("component.attribute.edit", "Modifier les attributs…", C, "F-05", null, p => RunTagging(() => EditAttributes(p as AttributeEditArgs)), HasOneSymbol);
        Reg("component.tag.assign", "Affecter un repère…", C, "F-05", null, p => AssignTag(p as string), HasSymbolSelection);
        Reg("wire.number.manual", "Repère manuel du fil…", W, "F-04", null, p => ManualWireNumber(p as string), HasOneWire, sep: true);
        Reg("wire.break", "Couper un fil", W, "F-04", null, _ => ActiveFolio!.SetTool(new WireBreakTool(ActiveFolio.Context, Wires, ReportWire)), HasFolio, isTool: true);
        Reg("wire.trace", "Tracer le fil", W, "F-04", null, _ => TraceWire(), HasOneWire);
        Reg("wire.color.assign", "Affecter une couleur de fil…", W, "F-06", null, p => AssignWireColor(p), HasWireSelection);
        Reg("wire.length.calc", "Calculer la longueur des fils (indicatif)", W, "F-06", null, p => RunTagging(() => CalcWireLengths(p)));
        Reg("cable.properties", "Propriétés du câble…", W, "F-06", null, p => RunTagging(() => EditCable(p)), p => CableFor(p) != null);
        Reg("window.goto.related", "Aller à l'élément lié", F, "F-20", "Ctrl+Shift+G", p => GoToRelated(p as string), _ => RelatedSource() != null);
    }

    private bool HasOneWire(object? _) => ActiveFolio is { Selection.Count: 1 } f && Doc.Get(f.Selection.Ids.First()) is Wire;
    private bool HasWireSelection(object? _) => SelectedWires().Count > 0;

    private IReadOnlyList<EntityId> SelectedWires() =>
        ActiveFolio == null ? Array.Empty<EntityId>() : ActiveFolio.Selection.Ids.Where(id => Doc.Get(id) is Wire).ToList();

    private void ReportWire(WireOpResult r)
    {
        if (!r.Ok) { Refuse(r.Message); return; }
        Log(r.Message);
        foreach (var w in r.Warnings) Log(w);
    }

    // ---------- composants ----------

    private static string Shown(string? v) => v ?? Text.Get("p12.l2.mixed");

    private void EditComponentProperties(ComponentProperties? given)
    {
        var symbols = SelectedSymbols();
        var changes = given;
        if (changes == null)
        {
            if (Ui.EditComponentProperties(NewPropertiesForm(symbols)) != null) return;   // la fenêtre écrit elle-même
            var cur = ComponentProps.Read(symbols);
            string tag = Shown(cur.Tag), code = Shown(cur.FunctionCode), article = Shown(cur.Article), function = Shown(cur.Function), location = Shown(cur.Location);
            var fields = new List<FormField>
            {
                new(Text.Get("p12.l2.props.tag"), () => tag, v => tag = v),
                new(Text.Get("p12.l2.props.functioncode"), () => code, v => code = v),
                new(Text.Get("p12.l2.props.article"), () => article, v => article = v),
                new(Text.Get("p12.l2.props.function"), () => function, v => function = v),
                new(Text.Get("p12.l2.props.location"), () => location, v => location = v),
            };
            if (!Ui.EditForm(Text.Get("cmd.component.edit.properties"), fields, () => null)) return;
            string? Changed(string now, string? before) => now == Shown(before) ? null : now;
            changes = new ComponentProperties(Changed(tag, cur.Tag), Changed(code, cur.FunctionCode), Changed(article, cur.Article), Changed(function, cur.Function), Changed(location, cur.Location));
        }
        if (changes.IsEmpty) return;
        var warnings = ComponentProps.Apply(symbols, changes);
        Log(Text.Get("p12.l2.props.done"));
        foreach (var w in warnings) Log(w);
    }

    private void EditAttributes(AttributeEditArgs? given)
    {
        var symbol = SelectedSymbols()[0];
        if (given == null)
        {
            var sheet = ComponentProps.ReadAttributes(symbol);
            var grid = new AttributeGridViewModel(sheet);
            if (!Ui.EditAttributes(grid, grid.Validate)) return;
            given = new AttributeEditArgs(grid.HasComponent ? grid.Pairs(grid.ComponentRows) : null, grid.Pairs(grid.SymbolRows));
        }
        int n = ComponentProps.ApplyAttributes(symbol, given.Component, given.Symbol);
        Log(n > 0 ? Text.Get("p12.l2.attr.done") : Text.Get("p12.l2.attr.unchanged"));
    }

    private void AssignTag(string? tag)
    {
        if (tag == null)
        {
            var existing = LammeCAD.Domain.Tagging.DeviceModel.Build(Doc.Entities.ToList(), Catalog).Devices.Select(d => d.Tag).Concat(Doc.All<Component>().Select(c => c.Tag.Trim()))
                .Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            string value = SelectedSymbols().Select(id => TagOf(Doc.Get<SymbolInstance>(id)!)).FirstOrDefault(t => t.Length > 0) ?? "";
            var fields = new List<FormField> { new(Text.Get("p12.l2.tag.label"), () => value, v => value = v, existing) };
            if (!Ui.EditForm(Text.Get("cmd.component.tag.assign"), fields, () => value.Trim().Length == 0 ? Text.Get("p12.l2.tag.empty") : null)) return;
            tag = value;
        }
        if (string.IsNullOrWhiteSpace(tag)) return;
        var t = tag.Trim();
        RunTagging(() => Log(Text.Format("p12.l2.tag.done", Tagging.AssignToComponent(SelectedSymbols(), t).Tag)));
    }

    // ---------- fils ----------

    private void ManualWireNumber(string? value)
    {
        var wire = ActiveFolio!.Selection.Ids.First();
        value ??= Ui.PromptText(Text.Get("cmd.wire.number.manual"), Text.Get("p12.l2.number.label"), Doc.Get<Wire>(wire)?.Number ?? "");
        if (value == null) return;
        ReportWire(Wires.SetManualNumber(wire, value));
    }

    private void TraceWire()
    {
        var wire = ActiveFolio!.Selection.Ids.First();
        if (Wires.Trace(wire) is not { } trace) return;
        Options.Trace = new TraceHighlight(trace.Wires, trace.Pins);
        var rows = new List<string>();
        foreach (var m in trace.Members)
            if (Doc.Get(m.Entity) is FolioEntity e)
                rows.Add($"{FolioName(e.FolioId)} · {(m.IsWire ? DescribeEntity(e.Id) : $"{DescribeEntity(e.Id)}:{m.Pin}")}");
        TraceRows = rows.Order(StringComparer.Ordinal).ToList().AsReadOnly();
        Log(Text.Format("p12.l2.trace.done", trace.Members.Count, trace.Wires.Count, trace.Pins.Count));
        foreach (var r in TraceRows) Log("  " + r);
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Efface le tracé (Échap) : état de vue seul, aucune transaction.</summary>
    internal void ClearTrace()
    {
        if (Options.Trace == null && TraceRows.Count == 0) return;
        Options.Trace = null;
        TraceRows = Array.Empty<string>();
        foreach (var f in Folios) f.RaiseRedraw();
    }

    private void AssignWireColor(object? p)
    {
        var args = p as WireColorArgs ?? (p is string s ? new WireColorArgs(s) : null);
        if (args == null)
        {
            var first = Doc.Get<Wire>(SelectedWires()[0])?.Color ?? "";
            string color = first, scope = Text.Get("p12.l2.color.scope.wires");
            var scopes = new[] { Text.Get("p12.l2.color.scope.wires"), Text.Get("p12.l2.color.scope.potential") };
            var fields = new List<FormField>
            {
                new(Text.Get("p12.l2.color.label"), () => color, v => color = v, WireColors.Codes.Prepend("").ToList()),
                new(Text.Get("p12.l2.color.scope"), () => scope, v => scope = v, scopes),
            };
            if (!Ui.EditForm(Text.Get("cmd.wire.color.assign"), fields, () => WireColors.Normalize(color) == null ? Text.Format("p12.l2.color.invalid", string.Join(" ", WireColors.Codes)) : null)) return;
            args = new WireColorArgs(color, scope == scopes[1]);
        }
        ReportWire(Wires.AssignColor(SelectedWires(), args.Color, args.WholePotential));
    }

    private void CalcWireLengths(object? p)
    {
        double reserve = Wires.EndReserve;
        if (p is double given) reserve = given;
        else if (p == null)
        {
            string text = reserve.ToString("0.###", CultureInfo.CurrentCulture);
            var fields = new List<FormField> { new(Text.Get("p12.l2.length.reserve"), () => text, v => text = v) };
            if (!Ui.EditForm(Text.Get("cmd.wire.length.calc"), fields, () => WireLengthSettings.TryParse(text, out _) ? null : Text.Get("p12.l2.length.reserve.invalid"))) return;
            WireLengthSettings.TryParse(text, out reserve);
        }
        Wires.SetEndReserve(reserve);
        var report = Wires.EstimateLengths(LayoutSvc.Context, TerminalSvc.BuildReport());
        LastWireLengths = report;
        Log(Text.Get("x.disclaimer.calc") + " " + Text.Get("x.disclaimer.indicative"));
        Log(Text.Get("p12.l2.length.h1"));
        Log(Text.Format("p12.l2.length.h2", report.EndReserve.ToString("0.###", CultureInfo.CurrentCulture)));
        Log(Text.Get("p12.l2.length.h3"));
        foreach (var r in report.Rows)
        {
            var head = $"  {r.From} → {r.To}{(r.WireNumber.Length > 0 ? $" ({r.WireNumber})" : r.WireKey.Length > 0 ? $" ({r.WireKey})" : "")} : ";
            Log(head + (r.Length is { } mm
                ? Text.Format("p12.l2.length.mm", Math.Round(mm, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.CurrentCulture))
                    + (r.Estimated ? " " + (r.ViaLink ? Text.Get("lp26.length.link") : Text.Format("lp25.length.estimated", r.ViaDucts)) : "")
                : r.Reason == WireLengthReason.DifferentFaces ? Text.Get("lp26.length.nolink") : Text.Format("p12.l2.length.reason." + r.Reason.ToString().ToLowerInvariant(), r.Detail)));
        }
        Log(Text.Format("p12.l2.length.done", report.Computed, report.Rows.Count));
        ResultsTabRequested?.Invoke(JournalTab);
    }

    // ---------- câble ----------

    private EntityId? EndByTag(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return null;
        var hits = Doc.All<TerminalStrip>().Where(s => s.Tag.Trim() == t).Select(s => s.Id)
            .Concat(Doc.All<Component>().Where(c => c.Tag.Trim() == t).Select(c => c.Id))
            .Concat(Doc.All<PlcDevice>().Where(x => x.Tag.Trim() == t).Select(x => x.Id)).Take(2).ToList();
        return hits.Count == 1 ? hits[0] : throw new InvalidOperationException(Text.Format(hits.Count == 0 ? "p12.l2.cable.end.unknown" : "p12.l2.cable.end.ambiguous", t));
    }

    private string EndTag(EntityId? id) => id is { } i ? Doc.Get(i) switch { TerminalStrip s => s.Tag, Component c => c.Tag, PlcDevice x => x.Tag, _ => "" } : "";

    private void EditCable(object? p)
    {
        var id = CableFor(p is CableProperties ? null : p) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.018"));
        var props = p as CableProperties;
        if (props == null)
        {
            var c = Doc.Get<Cable>(id)!;
            var inv = CultureInfo.CurrentCulture;
            string tag = c.Tag, reference = c.Reference, type = c.Type, cores = c.CoreCount.ToString(inv), section = c.CrossSection.ToString(inv),
                pe = Text.Get(c.HasProtectiveCore ? "p12.yes" : "p12.no"), length = c.Length.ToString(inv), from = EndTag(c.From), to = EndTag(c.To);
            var yesNo = new[] { Text.Get("p12.no"), Text.Get("p12.yes") };
            var constructions = CableConstruction.All.Select(k => Text.Get("cable.construction." + (k.Length == 0 ? "standard" : k))).ToArray();
            string construction = constructions[CableConstruction.All.ToList().IndexOf(CableConstruction.Of(c))];
            var fields = new List<FormField>
            {
                new(Text.Get("p12.l2.cable.f.tag"), () => tag, v => tag = v),
                new(Text.Get("p12.l2.cable.f.reference"), () => reference, v => reference = v),
                new(Text.Get("p12.l2.cable.f.type"), () => type, v => type = v),
                new(Text.Get("p12.l2.cable.f.cores"), () => cores, v => cores = v),
                new(Text.Get("p12.l2.cable.f.section"), () => section, v => section = v),
                new(Text.Get("p12.l2.cable.f.pe"), () => pe, v => pe = v, yesNo),
                new(Text.Get("cable.construction.field"), () => construction, v => construction = v, constructions),
                new(Text.Get("p12.l2.cable.f.length"), () => length, v => length = v),
                new(Text.Get("p12.l2.cable.f.from"), () => from, v => from = v),
                new(Text.Get("p12.l2.cable.f.to"), () => to, v => to = v),
            };
            static bool Num(string s, out double v) =>
                double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
            string? Validate() =>
                !int.TryParse(cores.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out _) ? Text.Get("p12.l2.cable.f.cores")
                : !Num(section, out _) ? Text.Get("p12.l2.cable.f.section")
                : !Num(length, out _) ? Text.Get("p12.l2.cable.f.length") : null;
            if (!Ui.EditForm(Text.Get("cmd.cable.properties"), fields, () => Validate() is { } bad ? Text.Format("p12.l2.cable.number", bad) : null)) return;
            Num(section, out var s);
            Num(length, out var l);
            props = new CableProperties(tag, reference, type, int.Parse(cores.Trim(), CultureInfo.InvariantCulture), s, pe == yesNo[1], l, EndByTag(from), EndByTag(to))
            {
                Construction = CableConstruction.All[Math.Max(0, Array.IndexOf(constructions, construction))],
            };
        }
        var issues = CableSvc.UpdateProperties(id, props);
        Log(Text.Format("p12.l2.cable.done", Doc.Get<Cable>(id)!.Tag));
        foreach (var i in issues) Log($"  {i.Kind} : {i.Detail}");
        ShowIssues(ElectricalIssueRow.CableOrigin, CableSvc.Check().Select(i => ElectricalIssueRow.From(ElectricalIssueRow.CableOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc)));
    }

    // ---------- aller à l'élément lié ----------

    /// <summary>Source : un seul élément sélectionné sur le folio actif (symbole, élément d'implantation), sinon l'objet logique choisi dans l'explorateur.</summary>
    private EntityId? RelatedSource()
    {
        if (ActiveFolio is { Selection.Count: 1 } f && f.Selection.Ids.First() is var id && Doc.Get(id) is SymbolInstance or LayoutItem) return id;
        return SelectedLogical is { } l && Doc.Get(l) is Terminal or TerminalStrip or Cable or LayoutItem or SymbolInstance ? l : null;
    }

    private string RelatedLabel(RelatedTarget t)
    {
        var where = Doc.Get(t.Entity) is FolioEntity e ? $" ({FolioName(e.FolioId)})" : "";
        return $"{Text.Get("p12.l2.related." + t.Kind.ToString().ToLowerInvariant())} : {(t.Label.Length > 0 ? t.Label : "—")}{where}";
    }

    private void GoToRelated(string? choice)
    {
        var src = RelatedSource()!.Value;
        var targets = RelatedElements.Of(Doc.Entities, Catalog, src);
        if (targets.Count == 0) { Ui.Warn(Text.Get("p12.l2.related.none")); return; }
        var target = targets[0];
        if (targets.Count > 1)
        {
            var labels = targets.Select(RelatedLabel).ToList();
            foreach (var l in labels) Log("  " + l);
            string value = choice ?? labels[0];
            if (choice == null)
            {
                var fields = new List<FormField> { new(Text.Get("p12.l2.related.pick"), () => value, v => value = v, labels) };
                if (!Ui.EditForm(Text.Get("cmd.window.goto.related"), fields, () => labels.Contains(value) ? null : Text.Get("p12.l2.related.pick"))) return;
            }
            int i = labels.IndexOf(value);
            if (i < 0) { Ui.Warn(Text.Get("p12.l2.related.pick")); return; }
            target = targets[i];
        }
        OpenRelated(target);
    }

    private void OpenRelated(RelatedTarget t)
    {
        if (Doc.Get(t.Entity) is FolioEntity or LayoutItem && NavigateTo(t.Entity)) return;
        SelectLogical(t.Entity);
    }
}
