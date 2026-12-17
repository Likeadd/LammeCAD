using LammeCAD.Domain.Projects;
using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using LammeCAD.Application;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Plc;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètres des commandes P5 (le paramètre nul ouvre la saisie ; un paramètre explicite sert aux tests et aux scripts).</summary>
public sealed record NewStripArgs(string Tag, TerminalStripKind Kind = TerminalStripKind.TerminalBlock, string FirstNumber = "1");
public sealed record AddTerminalsArgs(int Count, EntityId? Strip = null, int? Levels = null, TerminalKind Kind = TerminalKind.Feedthrough, bool Reserved = false);
public sealed record BridgeArgs(IReadOnlyList<EntityId> Terminals, string Label, int Level = 1);
public sealed record NewCableArgs(CableSpec Spec, string Type = "", EntityId? From = null, EntityId? To = null);
public sealed record AssignCoresArgs(EntityId Cable, IReadOnlyList<EntityId> Wires);
/// <summary>Objets logiques (bornes ou voies) dans l'ordre, et symboles dans l'ordre : le i-ème objet reçoit le i-ème symbole.</summary>
public sealed record AssignSymbolsArgs(IReadOnlyList<EntityId> Targets, IReadOnlyList<EntityId> Symbols);

/// <summary>Borniers, câbles, automates (F-06, F-07) : commandes du registre, arbres, anomalies, liste de raccordement. Rapports recalculés à la demande.</summary>
public sealed partial class MainViewModel
{
    private string _electricalSummary = Text.Get("mvm-electrical.053");
    private string _connectionSummary = Text.Get("mvm-electrical.054");

    public TerminalService TerminalSvc { get; private set; } = null!;
    public ConnectorService ConnectorSvc { get; private set; } = null!;
    public CableService CableSvc { get; private set; } = null!;
    public PlcService PlcSvc { get; private set; } = null!;
    public PlcTemplateLibrary PlcTemplates { get; } = PlcTemplateLibrary.Generic();
    public ElectricalTreesViewModel Trees { get; private set; } = null!;

    /// <summary>Objet logique choisi dans un arbre de l'explorateur.</summary>
    public EntityId? SelectedLogical { get; private set; }

    /// <summary>Anomalies P5 (bornes, câbles, automates) ; double-clic = <see cref="NavigateTo(ElectricalIssueRow)"/>.</summary>
    public ObservableCollection<ElectricalIssueRow> ElectricalIssues { get; } = new();
    public string ElectricalIssueSummary { get => _electricalSummary; private set => SetProperty(ref _electricalSummary, value); }

    /// <summary>Dernière liste de raccordement (commande <c>report.connections</c>).</summary>
    public ObservableCollection<ConnectionTableRow> ConnectionRows { get; } = new();
    public string ConnectionSummary { get => _connectionSummary; private set => SetProperty(ref _connectionSummary, value); }

    /// <summary>Demande l'affichage d'un onglet du panneau Résultats (0 Anomalies, 1 Repérage, 2 Câblage, 3 Raccordement, 4 Journal).</summary>
    public event Action<int>? ResultsTabRequested;

    /// <summary>Index des onglets du diagnostic visés par plusieurs commandes (ordre de <c>DiagnosticsPanel.xaml</c>).</summary>
    private const int VerificationTab = 4, JournalTab = 5;

    /// <summary>Ajoute les modèles <c>lammecad-plc/1</c> livrés (assets/plc) ; les fichiers refusés sont signalés dans le journal.</summary>
    private void LoadPlcTemplates()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "assets", "plc");
        if (!Directory.Exists(dir)) return;
        var lib = LammeCAD.Infrastructure.Plc.PlcTemplateLibrary.Load(dir);
        foreach (var f in lib.Files) PlcTemplates.Add(f);
        foreach (var e in lib.Errors) Log(Text.Format("mvm-electrical.055", e.File, e.Message));
    }

    private void CreateElectricalServices()
    {
        TerminalSvc = new TerminalService(Doc, Catalog, Potentials);
        ConnectorSvc = new ConnectorService(Doc, Catalog, Potentials);
        CableSvc = new CableService(Doc, Catalog, Potentials);
        PlcSvc = new PlcService(Doc, Catalog, Potentials, PlcTemplates);
        CreatePowerServices();
        CreateReportServices();
        SelectedLogical = null;
        ConnectionRows.Clear();
        ElectricalIssues.Clear();
        ConnectionSummary = Text.Get("mvm-electrical.054");
        ElectricalIssueSummary = Text.Get("mvm-electrical.053");
    }

    private void RegisterElectricalCommands()
    {
        const string B = "Borniers/Connecteurs", W = "Fils/Câbles", A = "Automates";
        Reg("terminal.strip.new", "Nouveau bornier…", B, "F-06", null, NewStrip);
        Reg("terminal.strip.delete", "Supprimer le bornier", B, "F-06", null, _ => RunTagging(DeleteStrip), p => StripFor(p) != null);
        Reg("terminal.add", "Ajouter des bornes…", B, "F-06", "B", AddTerminals, _ => TerminalSvc.Strips.Any());
        Reg("terminal.number.auto", "Numéroter les bornes automatiquement", B, "F-06", null, p => RunTagging(() =>
        {
            int n = p is AutoNumberArgs a
                ? TerminalSvc.AutoNumber(a.RenumberExisting, a.Strip is { } only ? new HashSet<EntityId> { only } : null)
                : TerminalSvc.AutoNumber(p is true);
            Log(n > 0 ? Text.Format("mvm-electrical.052", n) : Text.Get("mvm-electrical.051"));
            ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(TerminalSvc.Check()));
        }), _ => TerminalSvc.Strips.Any());
        Reg("terminal.bridge", "Ponter les bornes…", B, "F-06", null, Bridge, _ => TerminalSvc.Strips.Any());
        Reg("terminal.assign-symbols", "Lier les bornes aux symboles sélectionnés", B, "F-06", null, AssignTerminals, _ => TerminalSvc.Strips.Any());
        Reg("terminal.strip.generate", "Générer le folio de bornier", B, "F-06", null, GenerateStrip, p => StripFor(p) != null, sep: true);
        Reg("terminal.diagram.view", "Vue schéma des bornes", B, "F-06", null, ShowStripDiagram, p => StripFor(p) != null);
        Reg("terminal.accessories", "Accessoires de bornier…", B, "F-06", null, p => RunTagging(() => SetStripAccessories(p as string)));
        Reg("report.connections", "Liste de raccordement", B, "F-06", null, _ => RunTagging(ShowConnections), null, sep: true);

        Reg("cable.new", "Nouveau câble…", W, "F-06", "C", NewCable, null, sep: true);
        Reg("cable.delete", "Supprimer le câble", W, "F-06", null, _ => RunTagging(DeleteCable), p => CableFor(p) != null);
        Reg("cable.assign-cores", "Affecter les âmes aux fils sélectionnés", W, "F-06", null, AssignCores, _ => CableSvc.Cables.Any());
        Reg("cable.check", "Contrôler les câbles", W, "F-06", null, _ => RunTagging(CheckCables));

        Reg("plc.new", "Nouvel automate vide…", A, "F-07", null, NewPlc);
        Reg("plc.io.wizard", "Assistant d'E/S d'automate…", A, "F-07", null, _ => RunTagging(RunWizard));
        Reg("plc.delete", "Supprimer l'automate", A, "F-07", null, _ => RunTagging(DeletePlc), p => PlcFor(p) != null);
        Reg("plc.address.auto", "Adresser les E/S automatiquement", A, "F-07", null, _ => RunTagging(() =>
        {
            int n = PlcSvc.AutoAddress();
            Log(n > 0 ? Text.Format("mvm-electrical.050", n) : Text.Get("mvm-electrical.049"));
            ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(PlcSvc.Check()));
        }), _ => PlcSvc.Plcs.Any());
        Reg("plc.assign-symbols", "Affecter les voies aux symboles sélectionnés", A, "F-07", null, AssignPoints, _ => PlcSvc.Plcs.Any());
        Reg("plc.io.generate", "Générer la liste d'E/S (folios tableau)", A, "F-07", null, GeneratePlc, p => PlcFor(p) != null);
    }

    // ---------- sélection logique ----------

    /// <summary>Sélection dans un arbre de l'explorateur : le panneau Propriétés affiche l'objet.</summary>
    public void SelectLogical(EntityId? id)
    {
        SelectedLogical = id;
        if (id is { } i) Properties.ShowLogical(i); else { Properties.ClearLogical(); Properties.Refresh(); }
    }

    /// <summary>Bornier choisi dans l'explorateur : ses accessoires ; sinon le défaut du projet (butées, flasques ajoutées à chaque bornier).</summary>
    private void SetStripAccessories(string? text)
    {
        EntityId? strip = SelectedLogical is { } s ? Doc.Get(s) switch { TerminalStrip x => x.Id, Terminal t => t.StripId, _ => (EntityId?)null } : null;
        var current = strip is { } id ? (Doc.Get<TerminalStrip>(id)!.Attributes.TryGetValue(StripAccessories.Attribute, out var a) ? a : "")
            : Doc.Info?.Settings.TryGetValue(StripAccessories.Setting, out var d) == true ? d : "";
        var label = strip is { } sid ? Text.Format("strip.accessories.prompt.strip", Doc.Get<TerminalStrip>(sid)!.Tag) : Text.Get("strip.accessories.prompt.project");
        text ??= Ui.PromptText(Text.Get("cmd.terminal.accessories"), label, current);
        if (text == null) return;
        TerminalSvc.SetAccessories(strip, text);
        Log(Text.Get("strip.accessories.done"));
    }

    private EntityId? StripFor(object? p) => p is EntityId id && Doc.Get<TerminalStrip>(id) != null ? id
        : (SelectedLogical is { } s ? Doc.Get(s) switch { TerminalStrip x => x.Id, Terminal t => t.StripId, _ => (EntityId?)null } : null)
          ?? OnlyOrNull(Doc.Indexed<TerminalStrip>().Select(x => x.Id));

    private EntityId? CableFor(object? p) => p is EntityId id && Doc.Get<Cable>(id) != null ? id
        : (SelectedLogical is { } s ? Doc.Get(s) switch { Cable x => x.Id, CableCore k => k.CableId, _ => (EntityId?)null } : null)
          ?? OnlyOrNull(Doc.Indexed<Cable>().Select(x => x.Id));

    private EntityId? PlcFor(object? p) => p is EntityId id && Doc.Get<PlcDevice>(id) != null ? id
        : (SelectedLogical is { } s ? Doc.Get(s) switch
        {
            PlcDevice x => x.Id, IoModule m => m.PlcId,
            IoPoint pt => Doc.Get<IoModule>(pt.ModuleId)?.PlcId, _ => (EntityId?)null,
        } : null) ?? OnlyOrNull(Doc.Indexed<PlcDevice>().Select(x => x.Id));

    private static EntityId? OnlyOrNull(IEnumerable<EntityId> ids)
    {
        var l = ids.Take(2).ToList();
        return l.Count == 1 ? l[0] : null;
    }

    // ---------- bornes ----------

    private void NewStrip(object? p)
    {
        var args = p as NewStripArgs;
        if (args == null)
        {
            var tag = p as string ?? Ui.PromptText(Text.Get("mvm-electrical.048"), Text.Get("mvm-electrical.047"));
            if (string.IsNullOrWhiteSpace(tag)) return;
            args = new NewStripArgs(tag);
        }
        if (string.IsNullOrWhiteSpace(args.Tag)) return;
        RunTagging(() =>
        {
            var s = TerminalSvc.CreateStrip(args.Tag, args.Kind, args.FirstNumber);
            Log(Text.Format("mvm-electrical.046", s.Tag));
            SelectLogical(s.Id);
        });
    }

    private void DeleteStrip()
    {
        var id = StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        if (!Ui.AskYesNo(Text.Format("mvm-electrical.045", Doc.Get<TerminalStrip>(id)!.Tag), warning: true)) return;
        TerminalSvc.RemoveStrip(id);
        SelectLogical(null);
    }

    private void AddTerminals(object? p)
    {
        var args = p as AddTerminalsArgs;
        if (args == null)
        {
            var text = p as string ?? Ui.PromptText(Text.Get("mvm-electrical.044"), Text.Get("mvm-electrical.043"), "1");
            if (!int.TryParse(text?.Trim(), out var n)) { if (!string.IsNullOrWhiteSpace(text)) Ui.Warn(Text.Get("mvm-electrical.042")); return; }
            args = new AddTerminalsArgs(n);
        }
        RunTagging(() =>
        {
            var strip = args.Strip ?? StripFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
            var added = TerminalSvc.AddTerminals(strip, args.Count, args.Kind, args.Levels, args.Reserved);
            Log(Text.Format("mvm-electrical.041", added.Count, Doc.Get<TerminalStrip>(strip)!.Tag));
        });
    }

    private void Bridge(object? p)
    {
        RunTagging(() =>
        {
            BridgeArgs args;
            if (p is BridgeArgs a) args = a;
            else
            {
                if (SelectedLogical is not { } sel || Doc.Get<Terminal>(sel) is not { } t) throw new InvalidOperationException(Text.Get("mvm-electrical.040"));
                var order = TerminalNumbering.Ordered(Doc.Entities.ToList(), t.StripId);
                int i = order.ToList().FindIndex(x => x.Id == t.Id);
                if (i < 0 || i + 1 >= order.Count) throw new InvalidOperationException(Text.Get("mvm-electrical.039"));
                var label = p as string ?? Ui.PromptText(Text.Get("mvm-electrical.038"), Text.Get("mvm-electrical.037"), "P1");
                if (string.IsNullOrWhiteSpace(label)) return;
                args = new BridgeArgs(new[] { t.Id, order[i + 1].Id }, label);
            }
            if (string.IsNullOrWhiteSpace(args.Label)) TerminalSvc.SetBridge(args.Terminals.ToList(), args.Label, args.Level);
            else TerminalSvc.Apply(TerminalSvc.PlanBridge(args.Terminals.ToList(), args.Level, args.Label), "Ponter les bornes");
            Log(string.IsNullOrWhiteSpace(args.Label) ? Text.Get("mvm-electrical.036") : Text.Format("mvm-electrical.035", args.Label.Trim(), args.Terminals.Count));
        });
    }

    private void AssignTerminals(object? p) => RunTagging(() =>
    {
        var args = p as AssignSymbolsArgs;
        if (args == null)
        {
            if (SelectedLogical is not { } sel || Doc.Get<Terminal>(sel) is not { } t) throw new InvalidOperationException(Text.Get("mvm-electrical.034"));
            var order = TerminalNumbering.Ordered(Doc.Entities.ToList(), t.StripId).ToList();
            var targets = order.Skip(order.FindIndex(x => x.Id == t.Id)).Select(x => x.Id).ToList();
            args = new AssignSymbolsArgs(targets, SelectedSymbolsByPosition());
        }
        if (args.Symbols.Count == 0) throw new InvalidOperationException(Text.Get("mvm-electrical.033"));
        Log(Text.Format("mvm-electrical.032", TerminalSvc.LinkSymbols(args.Targets, args.Symbols)));
    });

    private List<EntityId> SelectedSymbolsByPosition() =>
        SelectedSymbols().Select(id => Doc.Get<SymbolInstance>(id)!).OrderBy(s => s.Position.Y).ThenBy(s => s.Position.X).ThenBy(s => s.Id.Value).Select(s => s.Id).ToList();

    private void GenerateStrip(object? p) => RunTagging(() =>
    {
        var id = StripFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        int n = TerminalSvc.GenerateFolios(id);
        Log(n > 0 ? Text.Format("mvm-electrical.030", Doc.Get<TerminalStrip>(id)!.Tag, n) : Text.Get("mvm-electrical.029"));
    });

    /// <summary>
    /// Vue schéma du bornier : son folio dessiné (bornes, ponts, fils et câbles côté intérieur/extérieur), mis à jour s'il a changé
    /// (une étape d'annulation, aucune s'il est à jour) puis affiché.
    /// </summary>
    private void ShowStripDiagram(object? p) => RunTagging(() =>
    {
        var id = StripFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.031"));
        int n = TerminalSvc.GenerateFolios(id);
        var layer = TerminalStripFolioGenerator.LayerOf(id);
        var folio = Doc.Entities.OfType<FolioEntity>().Where(e => e.Layer == layer).Select(e => e.FolioId).Distinct()
            .Select(f => Doc.Get<Folio>(f)).Where(f => f != null).OrderBy(f => f!.Number).FirstOrDefault();
        var tag = Doc.Get<TerminalStrip>(id)!.Tag;
        if (folio == null) { Log(Text.Format("termdiag.empty", tag)); return; }
        if (Folios.FirstOrDefault(f => f.FolioId == folio.Id) is { } vm) ActiveFolio = vm;
        Log(Text.Format(n > 0 ? "termdiag.updated" : "termdiag.shown", tag, folio.Number));
    });

    private void ShowConnections()
    {
        var report = TerminalSvc.BuildReport();
        ConnectionRows.Clear();
        foreach (var l in report.Strips) foreach (var r in l.Rows) ConnectionRows.Add(ConnectionTableRow.Of(Text.Get("mvm-electrical.028"), l.Title, r));
        foreach (var l in report.Cables) foreach (var r in l.Rows) ConnectionRows.Add(ConnectionTableRow.Of(Text.Get("mvm-electrical.027"), l.Title, r));
        foreach (var l in report.Components) foreach (var r in l.Rows) ConnectionRows.Add(ConnectionTableRow.Of(Text.Get("mvm-electrical.026"), l.Title, r));
        ConnectionSummary = Text.Format("mvm-electrical.025", ConnectionRows.Count);
        var issues = TerminalSvc.Check().Concat(report.Issues).Distinct().ToList();
        ShowIssues(ElectricalIssueRow.TerminalOrigin, TerminalIssueRows(issues));
        Log(Text.Format("mvm-electrical.024", ConnectionRows.Count));
        ResultsTabRequested?.Invoke(3);
    }

    // ---------- câbles ----------

    private void NewCable(object? p)
    {
        var args = p as NewCableArgs ?? (p as CableSpec is { } known ? new NewCableArgs(known) : null);
        if (args == null)
        {
            var text = p as string ?? Ui.PromptText(Text.Get("mvm-electrical.023"), Text.Get("mvm-electrical.022"));
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!CableSpec.TryParse(text, out var spec)) { Ui.Warn(Text.Get("mvm-electrical.021")); return; }
            args = new NewCableArgs(spec);
        }
        RunTagging(() =>
        {
            var c = CableSvc.Create(args.Spec, args.Type, args.From, args.To);
            Log(Text.Format("mvm-electrical.020", c.Tag, CableCheck.Designation(c)));
            SelectLogical(c.Id);
        });
    }

    private void DeleteCable()
    {
        var id = CableFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.018"));
        if (!Ui.AskYesNo(Text.Format("mvm-electrical.019", Doc.Get<Cable>(id)!.Tag), warning: true)) return;
        CableSvc.Remove(id);
        SelectLogical(null);
    }

    private void AssignCores(object? p) => RunTagging(() =>
    {
        var args = p as AssignCoresArgs;
        if (args == null)
        {
            var cable = CableFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.018"));
            var wires = ActiveFolio == null ? new List<EntityId>() : ActiveFolio.Selection.Ids.Select(i => Doc.Get<Wire>(i)).Where(w => w != null)
                .OrderBy(w => w!.Points[0].Y).ThenBy(w => w!.Points[0].X).ThenBy(w => w!.Id.Value).Select(w => w!.Id).ToList();
            args = new AssignCoresArgs(cable, wires);
        }
        if (args.Wires.Count == 0) throw new InvalidOperationException(Text.Get("mvm-electrical.017"));
        Log(Text.Format("mvm-electrical.016", CableSvc.AssignWires(args.Cable, args.Wires)));
    });

    private void CheckCables()
    {
        var issues = CableSvc.Check();
        ShowIssues(ElectricalIssueRow.CableOrigin, issues.Select(i => ElectricalIssueRow.From(ElectricalIssueRow.CableOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc)));
        Log(issues.Count == 0 ? Text.Get("mvm-electrical.015") : Text.Format("mvm-electrical.014", issues.Count));
        ResultsTabRequested?.Invoke(2);
    }

    // ---------- automates ----------

    private void NewPlc(object? p)
    {
        var tag = p as string ?? Ui.PromptText(Text.Get("mvm-electrical.013"), Text.Get("mvm-electrical.012"));
        if (string.IsNullOrWhiteSpace(tag)) return;
        RunTagging(() =>
        {
            var file = PlcTemplates.Files.FirstOrDefault() ?? throw new InvalidOperationException(Text.Get("mvm-electrical.011"));
            var plc = PlcSvc.CreatePlc(tag, file);
            Log(Text.Format("mvm-electrical.010", plc.Tag, plc.Family));
            SelectLogical(plc.Id);
        });
    }

    private void DeletePlc()
    {
        var id = PlcFor(null) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.004"));
        if (!Ui.AskYesNo(Text.Format("mvm-electrical.009", Doc.Get<PlcDevice>(id)!.Tag), warning: true)) return;
        PlcSvc.RemovePlc(id);
        SelectLogical(null);
    }

    private void RunWizard()
    {
        var w = new PlcIoWizard(PlcSvc, Doc, Catalog) { ExistingPlc = PlcFor(null) is { } e && SelectedLogical != null ? e : null };
        if (!Ui.RunPlcWizard(w)) return;
        var plc = w.Apply();
        Log(Text.Format("mvm-electrical.008", plc.Tag, w.Cards.Sum(c => c.Count)));
        SelectLogical(plc.Id);
    }

    private void AssignPoints(object? p) => RunTagging(() =>
    {
        var args = p as AssignSymbolsArgs;
        if (args == null)
        {
            if (SelectedLogical is not { } sel || Doc.Get<IoPoint>(sel) is not { } pt) throw new InvalidOperationException(Text.Get("mvm-electrical.007"));
            var same = PlcSvc.PointsOf(pt.ModuleId).Where(x => x.Type == pt.Type).ToList();
            args = new AssignSymbolsArgs(same.Skip(same.FindIndex(x => x.Id == pt.Id)).Select(x => x.Id).ToList(), SelectedSymbolsByPosition());
        }
        if (args.Symbols.Count == 0) throw new InvalidOperationException(Text.Get("mvm-electrical.006"));
        Log(Text.Format("mvm-electrical.005", PlcSvc.AssignSymbols(args.Targets, args.Symbols)));
    });

    private void GeneratePlc(object? p) => RunTagging(() =>
    {
        var id = PlcFor(p) ?? throw new InvalidOperationException(Text.Get("mvm-electrical.004"));
        int n = PlcSvc.GenerateFolios(id);
        ShowIssues(ElectricalIssueRow.PlcOrigin, PlcIssueRows(PlcSvc.Check()));
        Log(n > 0 ? Text.Format("mvm-electrical.003", Doc.Get<PlcDevice>(id)!.Tag, n) : Text.Get("mvm-electrical.002"));
    });

    // ---------- anomalies ----------

    private IEnumerable<ElectricalIssueRow> TerminalIssueRows(IEnumerable<TerminalIssue> issues) =>
        issues.Select(i => ElectricalIssueRow.From(ElectricalIssueRow.TerminalOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc));

    private IEnumerable<ElectricalIssueRow> PlcIssueRows(IEnumerable<PlcIssue> issues) =>
        issues.Select(i => ElectricalIssueRow.From(ElectricalIssueRow.PlcOrigin, i.Kind.ToString(), i.Subject, i.Detail, Doc));

    /// <summary>Remplace les anomalies d'une origine (les autres origines sont conservées).</summary>
    private void ShowIssues(string origin, IEnumerable<ElectricalIssueRow> rows)
    {
        var keep = ElectricalIssues.Where(r => r.Origin != origin).ToList();
        ElectricalIssues.Clear();
        foreach (var r in keep.Concat(rows)) ElectricalIssues.Add(r);
        ElectricalIssueSummary = Text.Format("mvm-electrical.001", ElectricalIssues.Count);
    }

    /// <summary>Navigation depuis le panneau Résultats : entité dessinée si l'objet l'est, sinon sélection de l'objet logique. Faux si l'objet n'existe plus.</summary>
    public bool NavigateTo(ElectricalIssueRow row)
    {
        if (row.Target is { } t && NavigateTo(t)) return true;
        if (Doc.Get(row.SubjectId) is null) return false;
        if (Doc.Get(row.SubjectId) is FolioEntity) return false;
        SelectLogical(row.SubjectId);
        return true;
    }

    private void OnElectricalDocChanged(DocumentChangedEventArgs e)
    {
        if (ElectricalTreesViewModel.Affects(Doc, e)) Trees.Rebuild();
        OnPowerDocChanged(e);
    }
}
