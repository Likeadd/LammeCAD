using LammeCAD.Application.Documents;
using LammeCAD.Application.Layers;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètre de <c>layer.new</c> (tests, scripts) ; sans paramètre, un formulaire demande le nom.</summary>
public sealed record LayerNewArgs(string Name, bool Visible = true, bool Locked = false, uint? Color = null, string Description = "");

/// <summary>Paramètre de <c>layer.rename</c> ; sans paramètre : calque sélectionné du panneau puis saisie du nouveau nom.</summary>
public sealed record LayerRenameArgs(string From, string To);

/// <summary>Paramètre de <c>layer.delete</c> ; <see cref="MoveTo"/> : calque qui reçoit les entités (« 0 » par défaut).</summary>
public sealed record LayerDeleteArgs(string Name, string MoveTo = LayerTable.Default);

/// <summary>Paramètre de <c>layer.assign</c> : calque cible de la sélection.</summary>
public sealed record LayerAssignArgs(string Name);

/// <summary>Paramètre de <c>layer.current</c> : calque courant.</summary>
public sealed record LayerCurrentArgs(string Name);

/// <summary>Calques (spec P14 L4-e, menu « Affichage », F-17) : panneau, création, renommage, suppression, affectation, calque courant.</summary>
public sealed partial class MainViewModel
{
    private LayersViewModel? _layersVm;

    /// <summary>Demande l'affichage / le masquage du panneau « Calques » (fenêtre principale).</summary>
    public event Action? LayersPanelToggleRequested;

    public LayersViewModel Layers
    {
        get
        {
            if (_layersVm != null) return _layersVm;
            _layersVm = new LayersViewModel(this);
            _layersVm.Rebuild();
            return _layersVm;
        }
    }

    private LayerService LayerSvc => new(Doc);

    private (ProjectDocument Doc, int Revision, LayerTable Table)? _layerTable;

    /// <summary>
    /// Table des calques de l'état courant (barre d'état, panneau des calques, explorateur), construite une fois par révision du document ;
    /// jamais mémorisée pendant une transaction, dont les écritures ne changent pas encore la révision.
    /// </summary>
    internal LayerTable CurrentLayers
    {
        get
        {
            if (!Doc.InTransaction && _layerTable is { } kept && ReferenceEquals(kept.Doc, Doc) && kept.Revision == Doc.Revision) return kept.Table;
            var table = LayerTable.Build(Doc.Entities);
            if (!Doc.InTransaction) _layerTable = (Doc, Doc.Revision, table);
            return table;
        }
    }

    private void RegisterLayerCommands()
    {
        const string V = "Affichage", M = "F-17";
        Reg("view.layers.panel", "Panneau des calques", V, M, null, _ => LayersPanelToggleRequested?.Invoke(), sep: true);
        Reg("layer.new", "Nouveau calque", V, M, null, p => RunLayer(() => NewLayer(p as LayerNewArgs)));
        Reg("layer.rename", "Renommer le calque", V, M, null, p => RunLayer(() => RenameLayer(p as LayerRenameArgs)));
        Reg("layer.delete", "Supprimer le calque", V, M, null, p => RunLayer(() => DeleteLayer(p as LayerDeleteArgs)));
        Reg("layer.assign", "Affecter au calque", V, M, null, p => RunLayer(() => AssignLayer(p as LayerAssignArgs)), HasSelection);
        Reg("layer.current", "Définir le calque courant", V, M, null, p => RunLayer(() => SetCurrentLayer(p as LayerCurrentArgs)));
    }

    private void RunLayer(Action a)
    {
        try { a(); }
        catch (StalePlanException) { Refuse(Text.Get("reporttexts.StalePlan")); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Refuse(ex.Message);
        }
    }

    /// <summary>Applique un plan : refus = message sans ChangeSet ; sinon une transaction nommée.</summary>
    private bool ApplyLayerPlan(LayerPlan plan, string transaction)
    {
        if (plan.IsRefused) { Refuse(string.Join(" ; ", plan.Refusals)); return false; }
        return LayerSvc.Apply(plan, transaction);
    }

    /// <summary>Bascule de la grille : 1 transaction.</summary>
    internal void ToggleLayer(string name, bool? visible, bool? locked)
    {
        RunLayer(() =>
        {
            var svc = LayerSvc;
            ApplyLayerPlan(svc.PlanUpdate(name, visible, locked, null, false),
                Text.Format(visible != null ? "p14.l4e.tx.visible" : "p14.l4e.tx.lock", name));
        });
    }

    private string? AskLayerName(string key, string initial = "")
    {
        var v = Ui.PromptText(Text.Get("cmd." + key), Text.Get("p14.l4e.prompt.name"), initial);
        return v?.Trim();
    }

    private string? PickedLayerOrAsk(string cmd) => Layers.Selected?.Name ?? AskLayerName(cmd);

    private void NewLayer(LayerNewArgs? given)
    {
        var a = given;
        if (a == null)
        {
            var name = AskLayerName("layer.new");
            if (string.IsNullOrEmpty(name)) return;
            a = new LayerNewArgs(name);
        }
        ApplyLayerPlan(LayerSvc.PlanDefine(a.Name, a.Visible, a.Locked, a.Color, a.Description), Text.Format("p14.l4e.tx.new", a.Name));
    }

    private void RenameLayer(LayerRenameArgs? given)
    {
        var a = given;
        if (a == null)
        {
            var from = PickedLayerOrAsk("layer.rename");
            if (string.IsNullOrEmpty(from)) return;
            var to = AskLayerName("layer.rename", from);
            if (string.IsNullOrEmpty(to)) return;
            a = new LayerRenameArgs(from, to);
        }
        ApplyLayerPlan(LayerSvc.PlanRename(a.From, a.To), Text.Format("p14.l4e.tx.rename", a.From, a.To));
    }

    private void DeleteLayer(LayerDeleteArgs? given)
    {
        var a = given;
        if (a == null)
        {
            var name = PickedLayerOrAsk("layer.delete");
            if (string.IsNullOrEmpty(name)) return;
            var others = LayerTable.Build(Doc.Entities).All.Select(s => s.Name).Where(n => !string.Equals(n, name, StringComparison.OrdinalIgnoreCase) && !LayerTable.IsReserved(n)).ToList();
            string target = LayerTable.Default;
            var fields = new List<FormField> { new(Text.Get("p14.l4e.prompt.moveto"), () => target, v => target = v, others) };
            if (!Ui.EditForm(Text.Get("cmd.layer.delete"), fields, () => others.Contains(target) ? null : Text.Get("p14.l4e.prompt.unknown"))) return;
            a = new LayerDeleteArgs(name, target);
        }
        ApplyLayerPlan(LayerSvc.PlanDelete(a.Name, a.MoveTo), Text.Format("p14.l4e.tx.delete", a.Name));
    }

    private void AssignLayer(LayerAssignArgs? given)
    {
        var name = given?.Name ?? AskLayerName("layer.assign", Layers.Selected?.Name ?? LayerTable.Build(Doc.Entities).Current);
        if (string.IsNullOrEmpty(name)) return;
        var ids = ActiveFolio!.Selection.Ids.ToList();
        ApplyLayerPlan(LayerSvc.PlanAssign(ids, name), Text.Format("p14.l4e.tx.assign", name));
    }

    private void SetCurrentLayer(LayerCurrentArgs? given)
    {
        var name = given?.Name ?? PickedLayerOrAsk("layer.current");
        if (string.IsNullOrEmpty(name)) return;
        ApplyLayerPlan(LayerSvc.PlanSetCurrent(name), Text.Format("p14.l4e.tx.current", name));
    }

    /// <summary>
    /// Avertissement (journal) quand une opération — outil de dessin, collage, insertion de bloc — crée des entités sur un calque masqué ou verrouillé
    /// (création autorisée, spec § 7.3). Aucune écriture.
    /// </summary>
    private void OnLayersDocChanged(DocumentChangedEventArgs e)
    {
        if (e.Kind != ChangeKind.Commit) return;
        var added = e.Effective.Changes.Where(c => c.Before == null && c.After is FolioEntity).Select(c => (FolioEntity)c.After!).ToList();
        if (added.Count == 0) return;
        var table = CurrentLayers;
        if (!table.HasEffect) return;
        foreach (var g in added.Where(x => !table.IsPickable(x)).GroupBy(x => table.Get(x.Layer).Name, StringComparer.OrdinalIgnoreCase))
            Log(Text.Format("p14.l4e.warn.created", g.Count(), g.Key));
    }
}
