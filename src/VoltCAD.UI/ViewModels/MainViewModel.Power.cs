using System.Windows;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Power;
using VoltCAD.Domain;
using VoltCAD.Domain.Calc;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.SingleLine;
using VoltCAD.Infrastructure.Export;

namespace VoltCAD.UI.ViewModels;

/// <summary>Paramètres des commandes P7 (le paramètre nul ouvre la saisie ; un paramètre explicite sert aux tests et aux scripts).</summary>
public sealed record NewBoardArgs(Board Template);
public sealed record NewCircuitArgs(Circuit Template);
public sealed record EditCircuitArgs(Circuit Circuit);

/// <summary>Tableaux, circuits, bilan de puissance, calculs et unifilaire (F-10, F-11). Les calculs sont indicatifs : le bandeau d'avertissement est permanent.</summary>
public sealed partial class MainViewModel
{
    private const string PowerExportFilter = "Classeur Excel (*.xlsx)|*.xlsx|Document PDF (*.pdf)|*.pdf";

    public PowerService PowerSvc { get; private set; } = null!;
    public CircuitCalcService CalcSvc { get; private set; } = null!;
    public PowerPanelViewModel Power { get; private set; } = null!;

    public NetworkSettingsService NetworkSvc { get; private set; } = null!;

    /// <summary>Données de réseau des calculs, lues dans le document (absentes = non évaluable).</summary>
    public CalcSettings CalcSettings => NetworkSvc.Read();

    /// <summary>Texte du bandeau permanent (<see cref="CalcConstants.CalcDisclaimer"/>).</summary>
    public string CalcBannerText => CalcConstants.CalcDisclaimer + " Valeurs indicatives.";

    /// <summary>Vrai si l'écran montre un résultat de calcul : résultats à jour, ou folio d'unifilaire actif.</summary>
    public bool CalcBannerVisible => Power?.Calculations != null || (ActiveFolio != null && Doc.Get<Folio>(ActiveFolio.FolioId) is { Kind: FolioKind.SingleLine });
    public Visibility CalcBannerVisibility => CalcBannerVisible ? Visibility.Visible : Visibility.Collapsed;

    internal void NotifyCalcBanner()
    {
        OnPropertyChanged(nameof(CalcBannerVisible));
        OnPropertyChanged(nameof(CalcBannerVisibility));
    }

    private void CreatePowerServices()
    {
        PowerSvc = new PowerService(Doc);
        CalcSvc = new CircuitCalcService(Doc);
        NetworkSvc = new NetworkSettingsService(Doc);
        Power = new PowerPanelViewModel(this);
        Power.Refresh();
        NotifyCalcBanner();
    }

    private void OnPowerDocChanged(DocumentChangedEventArgs e)
    {
        if (Power == null) return;
        static bool Powered(Entity? x) => x is Board or Circuit or NetworkSettings;
        if (e.Kind == ChangeKind.Load || e.Effective.Changes.Any(c => Powered(c.Before) || Powered(c.After))) Power.Refresh();
        NotifyCalcBanner();
    }

    private void RegisterPowerCommands()
    {
        const string P = "Tableaux et circuits";
        Reg("power.boards", "Tableaux et circuits…", P, "F-10", null, _ => { Power.Refresh(); Ui.ShowPowerWindow(this); });
        Reg("power.board.new", "Nouveau tableau…", P, "F-10", null, NewBoard, null, sep: true);
        Reg("power.board.edit", "Modifier le tableau…", P, "F-10", null, EditBoard, p => BoardFor(p) != null);
        Reg("power.board.delete", "Supprimer le tableau", P, "F-10", null, DeleteBoard, p => BoardFor(p) != null);
        Reg("power.circuit.new", "Nouveau circuit…", P, "F-10", null, NewCircuit, p => BoardFor(p) != null, sep: true);
        Reg("power.circuit.edit", "Modifier le circuit…", P, "F-10", null, EditCircuit, p => CircuitFor(p) != null);
        Reg("power.circuit.delete", "Supprimer le circuit", P, "F-10", null, DeleteCircuit, p => CircuitFor(p) != null);
        Reg("power.balance", "Équilibrer les phases…", P, "F-10", null, BalancePhases, _ => PowerSvc.Boards.Count > 0, sep: true);
        Reg("power.network.settings", "Données de réseau pour les calculs…", P, "F-11", null, EditCalcSettings);
        Reg("power.calc", "Calculer les circuits (indicatif)", P, "F-11", null, RunCalc, _ => PowerSvc.Boards.Count > 0);
        Reg("sld.generate", "Générer l'unifilaire du tableau", P, "F-10", null, GenerateSingleLine, p => BoardFor(p) != null, sep: true);
        Reg("power.export", "Exporter le bilan et la note de calcul…", P, "F-10", null, p => RunExchange(() => ExportPower(p as string)), _ => PowerSvc.Boards.Count > 0);
    }

    // ---------- sélection ----------

    private EntityId? BoardFor(object? p) => p is EntityId id && Doc.Get<Board>(id) != null ? id
        : p is EntityId cid && Doc.Get<Circuit>(cid) is { } c ? c.BoardId
        : Power.SelectedBoard is { } s && Doc.Get<Board>(s) != null ? s
        : Power.SelectedCircuit is { } sc && Doc.Get<Circuit>(sc) is { } c2 ? c2.BoardId
        : OnlyOrNull(Doc.All<Board>().Select(x => x.Id));

    private EntityId? CircuitFor(object? p) => p is EntityId id && Doc.Get<Circuit>(id) != null ? id
        : p is EditCircuitArgs a && Doc.Get<Circuit>(a.Circuit.Id) != null ? a.Circuit.Id
        : Power.SelectedCircuit is { } s && Doc.Get<Circuit>(s) != null ? s : null;

    private void RunPower(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    /// <summary>Formulaire : vrai si validé (les valeurs ont été converties par <paramref name="apply"/> sans erreur).</summary>
    private bool Form<T>(string title, IReadOnlyList<FormField> fields, Func<T> apply, out T result)
    {
        T captured = default!;
        bool ok = Ui.EditForm(title, fields, () =>
        {
            try { captured = apply(); return null; }
            catch (ArgumentException ex) { return ex.Message; }
        });
        result = captured;
        return ok;
    }

    // ---------- tableaux ----------

    private void NewBoard(object? p) => RunPower(() =>
    {
        Board board;
        if (p is NewBoardArgs a) board = a.Template;
        else if (p is string tag) board = new Board { Id = EntityId.New(), Tag = tag };
        else
        {
            var draft = new BoardDraft();
            if (!Form("Nouveau tableau", draft.Fields, () => draft.Apply(new Board { Id = EntityId.New() }), out board)) return;
        }
        var created = PowerSvc.CreateBoard(board);
        Power.SelectedBoard = created.Id;
        Log($"Tableau {created.Tag} créé.");
    });

    private void EditBoard(object? p) => RunPower(() =>
    {
        var id = BoardFor(p) ?? throw new InvalidOperationException("sélectionnez un tableau");
        var existing = Doc.Get<Board>(id)!;
        var updated = p is NewBoardArgs a ? a.Template with { Id = id } : null;
        if (updated == null)
        {
            var draft = BoardDraft.From(existing);
            if (!Form("Modifier le tableau", draft.Fields, () => draft.Apply(existing), out updated)) return;
        }
        PowerSvc.UpdateBoard(updated!);
        Log($"Tableau {updated!.Tag} modifié.");
    });

    private void DeleteBoard(object? p) => RunPower(() =>
    {
        var id = BoardFor(p) ?? throw new InvalidOperationException("sélectionnez un tableau");
        var tag = Doc.Get<Board>(id)!.Tag;
        if (!Ui.AskYesNo($"Supprimer le tableau « {tag} », ses circuits et ses pages d'unifilaire générées ?", warning: true)) return;
        PowerSvc.RemoveBoard(id);
        if (Power.SelectedBoard == id) Power.SelectedBoard = null;
        Log($"Tableau {tag} supprimé.");
    });

    // ---------- circuits ----------

    private void NewCircuit(object? p) => RunPower(() =>
    {
        var board = BoardFor(p) ?? throw new InvalidOperationException("sélectionnez un tableau");
        Circuit circuit;
        if (p is NewCircuitArgs a) circuit = a.Template with { BoardId = board };
        else
        {
            var draft = new CircuitDraft();
            if (!Form("Nouveau circuit", draft.Fields, () => draft.Apply(new Circuit { Id = EntityId.New(), BoardId = board }), out circuit)) return;
        }
        var created = PowerSvc.CreateCircuit(circuit);
        Power.SelectedCircuit = created.Id;
        Log($"Circuit {created.Tag} créé dans {Doc.Get<Board>(board)!.Tag}.");
    });

    private void EditCircuit(object? p) => RunPower(() =>
    {
        var id = CircuitFor(p) ?? throw new InvalidOperationException("sélectionnez un circuit");
        var existing = Doc.Get<Circuit>(id)!;
        Circuit? updated = p is EditCircuitArgs a ? a.Circuit : null;
        if (updated == null)
        {
            var draft = CircuitDraft.From(existing);
            if (!Form("Modifier le circuit", draft.Fields, () => draft.Apply(existing), out updated)) return;
        }
        PowerSvc.UpdateCircuit(updated!);
        Log($"Circuit {updated!.Tag} modifié. Les résultats de calcul précédents sont périmés.");
    });

    private void DeleteCircuit(object? p) => RunPower(() =>
    {
        var id = CircuitFor(p) ?? throw new InvalidOperationException("sélectionnez un circuit");
        var tag = Doc.Get<Circuit>(id)!.Tag;
        if (!Ui.AskYesNo($"Supprimer le circuit « {tag} » ?", warning: true)) return;
        PowerSvc.RemoveCircuit(id);
        if (Power.SelectedCircuit == id) Power.SelectedCircuit = null;
        Log($"Circuit {tag} supprimé.");
    });

    // ---------- équilibrage ----------

    /// <summary>Texte de l'aperçu d'équilibrage (circuits modifiés, déséquilibre avant/après) ; limité à 12 lignes de détail.</summary>
    public static string BalancePreviewText(PhasePreview preview)
    {
        var lines = new List<string> { $"{preview.Changes.Count} circuit(s) changeront de phase :" };
        lines.AddRange(preview.Changes.Take(12).Select(c => $"  {c.BoardTag}/{c.CircuitTag} : {c.Old} → {c.New}"));
        if (preview.Changes.Count > 12) lines.Add($"  … et {preview.Changes.Count - 12} autre(s)");
        lines.Add("Déséquilibre par tableau :");
        lines.AddRange(preview.Boards.Select(b => $"  {b.BoardTag} : {b.Before:0.#} % → {b.After:0.#} %"));
        return string.Join(Environment.NewLine, lines);
    }

    private void BalancePhases(object? p) => RunPower(() =>
    {
        var plan = PowerSvc.PlanPhases();
        if (plan.IsEmpty) { Log("Équilibrage : aucun changement."); return; }
        var preview = PowerSvc.Preview(plan);
        // p == true : application directe (scripts et tests) ; sinon aperçu et confirmation
        if (p is not true && !Ui.AskYesNo(BalancePreviewText(preview) + Environment.NewLine + Environment.NewLine + "Appliquer l'équilibrage ?")) return;
        int n = PowerSvc.ApplyPhases(plan);
        Log($"Équilibrage : {n} circuit(s) modifié(s). Régénérer les unifilaires pour mettre à jour les pages.");
    });

    // ---------- calculs ----------

    private void EditCalcSettings(object? p) => RunPower(() =>
    {
        CalcSettings s;
        if (p is CalcSettings given) s = given;
        else
        {
            var draft = CalcSettingsDraft.From(CalcSettings);
            if (!Form("Données de réseau pour les calculs", draft.Fields, () => { var d = draft.Apply(CalcSettings); NetworkSettingsService.Validate(d); return d; }, out s)) return;
        }
        if (!NetworkSvc.Write(s)) { Log("Données de réseau inchangées."); return; }
        Log("Données de réseau enregistrées dans le projet. Les résultats précédents sont périmés.");
        Power.Refresh();
        NotifyCalcBanner();
    });

    private void RunCalc(object? p) => RunPower(() =>
    {
        var calc = CalcSvc.Calculate(CalcSettings, p is EntityId b && Doc.Get<Board>(b) != null ? b : null);
        Power.SetCalculations(calc);
        int fail = calc.Count(c => c.Summary.Verdict == Domain.Power.CalcVerdict.Fail), refused = calc.Count(c => c.HasRefusedInput);
        Log($"Calcul indicatif : {calc.Count} circuit(s), {fail} avec critère non satisfait, {refused} avec entrée refusée. {CalcConstants.CalcDisclaimer}");
        if (calc.Any(c => c.ProvisionalCurrent)) Log(CalcText.ProvisionalNote);
        if (p is not false) Ui.ShowPowerWindow(this);
    });

    // ---------- unifilaire ----------

    private void GenerateSingleLine(object? p) => RunPower(() =>
    {
        var board = BoardFor(p) ?? throw new InvalidOperationException("sélectionnez un tableau");
        var calc = Power.Calculations?.Select(c => c.Summary).ToList();
        var outcome = PowerSvc.GenerateSingleLine(board, new SingleLineOptions(), calc);
        Log(outcome.Message);
        if (!outcome.Success) Ui.Warn(outcome.Message);
        NotifyCalcBanner();
    });

    // ---------- export ----------

    private void ExportPower(string? path)
    {
        path ??= Ui.PickSaveFile(PowerExportFilter, "Exporter le bilan de puissance", ".xlsx", "bilan-puissance");
        if (path == null) return;
        var entities = Doc.Entities.ToList();
        var calc = CalcSvc.Calculate(CalcSettings);
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) PowerExport.WritePdf(entities, calc, path);
        else PowerExport.WriteExcel(entities, calc, path);
        Log($"Export : {path}. {CalcConstants.CalcDisclaimer}");
    }
}
