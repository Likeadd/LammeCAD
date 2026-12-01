using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>connector.create</c> (tests, scripts) : repère, genre, nombre de broches (1-1 000) et nom de la première broche.</summary>
public sealed record ConnectorCreateArgs(string Tag, ConnectorGender Gender = ConnectorGender.None, int Pins = 1, string FirstPin = "1");

/// <summary>Paramètre de <c>connector.mate</c> : les deux connecteurs à apparier.</summary>
public sealed record ConnectorMateArgs(EntityId A, EntityId B);

/// <summary>Paramètre de <c>connector.pin.assign</c> : broche de connecteur, symbole du folio et broche du symbole (vide : toutes).</summary>
public sealed record ConnectorPinAssignArgs(EntityId Pin, EntityId Symbol, string SymbolPin = "");

/// <summary>Paramètre de <c>connector.connections.report</c> : fichier d'export CSV/Excel facultatif.</summary>
public sealed record ConnectorReportArgs(string? ExportPath = null);

/// <summary>Connecteurs (spec P13 L3-b, menu « Borniers/Connecteurs », F-06) : création, broches, appariement, liste de connexions.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Dernière liste de connexions des connecteurs (<c>connector.connections.report</c>) ; jamais stockée dans le projet.</summary>
    public ConnectorConnectionList? LastConnectorList { get; private set; }

    private void RegisterConnectorCommands()
    {
        const string B = "Borniers/Connecteurs", M = "F-06";
        Reg("connector.create", "Créer un connecteur", B, M, null, p => RunTagging(() => CreateConnector(p as ConnectorCreateArgs)), null, sep: true);
        Reg("connector.pin.assign", "Affecter une broche de connecteur", B, M, null, p => RunTagging(() => AssignConnectorPin(p as ConnectorPinAssignArgs)), _ => ConnectorSvc.Connectors.Any());
        Reg("connector.mate", "Apparier les connecteurs", B, M, null, p => RunTagging(() => MateConnectors(p as ConnectorMateArgs)), _ => ConnectorSvc.Connectors.Count() >= 2);
        Reg("connector.unmate", "Désapparier", B, M, null, p => RunTagging(() => UnmateConnector(p)), _ => ConnectorSvc.Connectors.Any());
        Reg("connector.connections.report", "Liste de connexions des connecteurs", B, M, null, p => RunExchange(() => ConnectionsReport(p as ConnectorReportArgs)), _ => ConnectorSvc.Connectors.Any());
    }

    /// <summary>Connecteur désigné : identifiant passé, sinon sélection de l'explorateur (connecteur ou l'une de ses broches), sinon le seul connecteur.</summary>
    private EntityId? ConnectorFor(object? p)
    {
        if (p is EntityId id && Doc.Get<TerminalStrip>(id) is { Kind: TerminalStripKind.Connector }) return id;
        if (SelectedLogical is { } s)
        {
            var strip = Doc.Get(s) switch { TerminalStrip x => x, Terminal t => Doc.Get<TerminalStrip>(t.StripId), _ => null };
            if (strip is { Kind: TerminalStripKind.Connector }) return strip.Id;
        }
        return OnlyOrNull(ConnectorSvc.Connectors.Select(c => c.Id));
    }

    private IEnumerable<ElectricalIssueRow> ConnectorIssueRows(IEnumerable<ConnectorIssue> issues) =>
        issues.Select(i => ElectricalIssueRow.From(ElectricalIssueRow.ConnectorOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc));

    private static string GenderText(ConnectorGender g) => Text.Get(g switch
    {
        ConnectorGender.Male => "p13.l3b.gender.male",
        ConnectorGender.Female => "p13.l3b.gender.female",
        _ => "p13.l3b.gender.none",
    });

    private void CreateConnector(ConnectorCreateArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var genders = new[] { ConnectorGender.None, ConnectorGender.Male, ConnectorGender.Female };
            var texts = genders.Select(GenderText).ToList();
            string tag = "", gender = texts[0], pins = "4", first = "1";
            var fields = new List<FormField>
            {
                new(Text.Get("p13.l3b.f.tag"), () => tag, v => tag = v),
                new(Text.Get("p13.l3b.f.gender"), () => gender, v => gender = v, texts),
                new(Text.Get("p13.l3b.f.pins"), () => pins, v => pins = v),
                new(Text.Get("p13.l3b.f.first"), () => first, v => first = v),
            };
            bool Valid() => tag.Trim().Length > 0 && texts.Contains(gender) && first.Trim().Length > 0
                && int.TryParse(pins.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= ConnectorService.MaxPins;
            if (!Ui.EditForm(Text.Get("cmd.connector.create"), fields, () => Valid() ? null : Text.Get("p13.l3b.create.bad"))) return;
            args = new ConnectorCreateArgs(tag, genders[texts.IndexOf(gender)], int.Parse(pins.Trim(), CultureInfo.InvariantCulture), first);
        }
        var c = ConnectorSvc.Create(args.Tag, args.Gender, args.Pins, args.FirstPin);
        Log(Text.Format("p13.l3b.create.done", c.Tag, args.Pins));
        SelectLogical(c.Id);
        ShowIssues(ElectricalIssueRow.ConnectorOrigin, ConnectorIssueRows(ConnectorSvc.Check()));
    }

    private void AssignConnectorPin(ConnectorPinAssignArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var symbols = SelectedSymbols();
            if (SelectedLogical is not { } sel || Doc.Get<Terminal>(sel) == null || symbols.Count != 1) throw new InvalidOperationException(Text.Get("p13.l3b.pin.none"));
            args = new ConnectorPinAssignArgs(sel, symbols[0]);
        }
        var pin = Doc.Get<Terminal>(args.Pin) ?? throw new InvalidOperationException(Text.Get("p13.l3b.pin.none"));
        ConnectorSvc.AssignPin(args.Pin, new SymbolLink(args.Symbol, args.SymbolPin ?? ""));
        Log(Text.Format("p13.l3b.pin.done", TerminalNumbering.Designation(Doc.Get<TerminalStrip>(pin.StripId), pin)));
        ShowIssues(ElectricalIssueRow.ConnectorOrigin, ConnectorIssueRows(ConnectorSvc.Check()));
    }

    private void MateConnectors(ConnectorMateArgs? given)
    {
        var args = given;
        if (args == null)
        {
            var a = ConnectorFor(null) ?? throw new InvalidOperationException(Text.Get("p13.l3b.mate.none"));
            var others = ConnectorSvc.Connectors.Where(c => c.Id != a).ToList();
            if (others.Count == 0) throw new InvalidOperationException(Text.Get("p13.l3b.mate.noother"));
            string chosen = others[0].Tag;
            var fields = new List<FormField> { new(Text.Get("p13.l3b.f.partner"), () => chosen, v => chosen = v, others.Select(c => c.Tag).ToList()) };
            if (!Ui.EditForm(Text.Get("cmd.connector.mate"), fields, () => others.Count(o => o.Tag == chosen.Trim()) == 1 ? null : Text.Get("p13.l3b.f.partner"))) return;
            args = new ConnectorMateArgs(a, others.Single(o => o.Tag == chosen.Trim()).Id);
        }
        var plan = ConnectorSvc.PlanMate(args.A, args.B);
        int n = ConnectorSvc.Apply(plan, "Apparier les connecteurs");
        var tagA = Doc.Get<TerminalStrip>(args.A)?.Tag ?? "?";
        var tagB = Doc.Get<TerminalStrip>(args.B)?.Tag ?? "?";
        Log(n > 0 ? Text.Format("p13.l3b.mate.done", tagA, tagB) : Text.Format("p13.l3b.mate.same", tagA, tagB));
        foreach (var note in plan.Notes) Log("  " + note);
        ShowIssues(ElectricalIssueRow.ConnectorOrigin, ConnectorIssueRows(plan.Issues));
    }

    private void UnmateConnector(object? p)
    {
        var id = ConnectorFor(p) ?? throw new InvalidOperationException(Text.Get("p13.l3b.mate.none"));
        var plan = ConnectorSvc.PlanUnmate(id);
        int n = ConnectorSvc.Apply(plan, "Désapparier les connecteurs");
        var tag = Doc.Get<TerminalStrip>(id)?.Tag ?? "?";
        Log(n > 0 ? Text.Format("p13.l3b.unmate.done", tag) : Text.Format("p13.l3b.unmate.nothing", tag));
        ShowIssues(ElectricalIssueRow.ConnectorOrigin, ConnectorIssueRows(plan.Issues));
    }

    private void ConnectionsReport(ConnectorReportArgs? given)
    {
        var list = ConnectorSvc.BuildConnections();
        LastConnectorList = list;
        Log(Text.Format("p13.l3b.report", list.Pairs.Count, list.Unmated.Count, list.Issues.Count));
        Log("  " + string.Join(" | ", ConnectorConnectionList.Columns));
        foreach (var r in list.Rows) Log("  " + string.Join(" | ", r.Cells()));
        ShowIssues(ElectricalIssueRow.ConnectorOrigin, ConnectorIssueRows(list.Issues));
        ResultsTabRequested?.Invoke(0);
        if (given?.ExportPath is { } path)
            Export(path, "", new[] { new ExportSheet(Text.Get("p13.l3b.sheet"), ConnectorConnectionList.Columns, list.Rows.Select(r => r.Cells()).ToList()) });
    }
}
