using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain.Entities;

namespace LammeCAD.UI.ViewModels;

/// <summary>Repérage, numérotation des fils, composants et renvois croisés (F-05) : commandes du registre et panneaux.</summary>
public sealed partial class MainViewModel
{
    private string _tagIssueSummary = Text.Get("mvm-tagging.013");

    public TaggingService Tagging { get; private set; } = null!;
    public CrossReferenceService CrossRefs { get; private set; } = null!;
    public ComponentTreeViewModel Components { get; }

    /// <summary>Anomalies de repérage et de renvois croisés ; double-clic = <see cref="NavigateTo(EntityId)"/>.</summary>
    public ObservableCollection<TagIssueRow> TagIssues { get; } = new();
    public string TagIssueSummary { get => _tagIssueSummary; private set => SetProperty(ref _tagIssueSummary, value); }

    private void RegisterTaggingCommands()
    {
        const string C = "Composants", W = "Fils/Câbles";
        Reg("tag.auto", "Repérer tout le projet", C, "F-05", "N", p => RunTagging(() => { if (p != null || ConfirmRetag()) ReportTags(Tagging.AutoTag(p is true)); }));
        Reg("component.number.reset", "Réinitialiser la numérotation des repères…", C, "F-05", null, p => RunTagging(() => ResetNumbering(p is true)));
        Reg("tag.auto.selection", "Repérer la sélection", C, "F-05", null, p => RunTagging(() => ReportTags(Tagging.AutoTag(p is true, SelectedSymbols()))), HasSymbolSelection);
        Reg("tag.clear", "Effacer les repères de la sélection", C, "F-05", null,
            _ => RunTagging(() => Log(Text.Format("mvm-tagging.012", Tagging.ClearTags(SelectedSymbols())))), HasSymbolSelection);
        Reg("component.assign", "Rattacher la sélection à un composant…", C, "F-05", null, AssignComponent, HasSymbolSelection, sep: true);
        Reg("component.rename", "Renommer le composant…", C, "F-05", null, RenameComponent, HasOneSymbol);
        Reg("tag.lock", "Verrouiller le repère", C, "F-05", null, _ => RunTagging(() => Tagging.SetLocked(SelectedSymbols(), true)), HasSymbolSelection, sep: true);
        Reg("tag.unlock", "Déverrouiller le repère", C, "F-05", null, _ => RunTagging(() => Tagging.SetLocked(SelectedSymbols(), false)), HasSymbolSelection);
        Reg("tag.xref.goto", "Aller au renvoi (contact ↔ bobine, renvoi de folio)", C, "F-06", "Ctrl+Shift+X", _ => GoToCrossReference(), HasOneSymbol);
        Reg("tag.settings", "Réglages de repérage…", C, "F-05", null, _ => EditTagSettings(), null, sep: true);
        Reg("wire.number.auto", "Numéroter les fils automatiquement", W, "F-04", "Shift+N",
            p => RunTagging(() => Log(Tagging.AutoNumberWires(p is true) is var n and > 0 ? Text.Format("mvm-tagging.011", n) : Text.Get("mvm-tagging.010"))));
    }

    // dernière destination atteinte depuis chaque symbole : une bobine fait défiler ses contacts, un renvoi ses extrémités d'en face
    private readonly Dictionary<EntityId, EntityId> _xrefLast = new();

    /// <summary>
    /// Saut par renvoi depuis le symbole sélectionné (Ctrl+Maj+X) : contact → bobine ; bobine → contact suivant ; renvoi de folio → extrémité
    /// suivante. Le folio d'arrivée est ouvert, l'élément sélectionné et cadré.
    /// </summary>
    private void GoToCrossReference()
    {
        if (SelectedSymbols() is not [var from]) return;
        CrossRefs.Flush();
        var previous = _xrefLast.TryGetValue(from, out var p) ? p : (EntityId?)null;
        if (LammeCAD.Domain.CrossRef.CrossRefNavigation.Next(CrossRefs.Current, from, previous) is not { } target || !NavigateTo(target))
        {
            Log(Text.Get("xref.goto.none"));
            return;
        }
        _xrefLast[from] = target;
    }
    /// <summary>Au-delà de ce nombre de repères existants modifiés, « Repérer tout le projet » lancé sans paramètre (touche N, menu) demande confirmation.</summary>
    public const int RetagConfirmThreshold = 10;

    /// <summary>
    /// Renumérote tous les repères non verrouillés du projet depuis le début de chaque famille (repérage avec renumérotation de l'existant) ;
    /// le nombre de repères changés est montré avant (paramètre <c>true</c> : sans question). Une étape d'annulation.
    /// </summary>
    private void ResetNumbering(bool confirmed)
    {
        int n = Tagging.PlanTags(true).Changes.Count;
        if (n == 0) { Log(Text.Get("number.reset.none")); return; }
        if (!confirmed && !Ui.AskYesNo(Text.Format("number.reset.ask", n), warning: true)) return;
        ReportTags(Tagging.AutoTag(true));
    }

    private bool ConfirmRetag()
    {
        int n = Tagging.PlanTags(false).Changes.Count(c => c.OldTag.Length > 0);
        return n <= RetagConfirmThreshold || Ui.AskYesNo(Text.Format("tag.auto.confirm", n), warning: true);
    }

    private bool HasSymbolSelection(object? _) => ActiveFolio != null && SelectedSymbols().Count > 0;
    private bool HasOneSymbol(object? _) => ActiveFolio is { Selection.Count: 1 } && SelectedSymbols().Count == 1;

    private IReadOnlyList<EntityId> SelectedSymbols() =>
        ActiveFolio == null ? Array.Empty<EntityId>() : ActiveFolio.Selection.Ids.Where(id => Doc.Get(id) is SymbolInstance).ToList();

    /// <summary>Exécute une opération de repérage ; les refus du service (repère pris, réglages invalides…) sont affichés, jamais propagés.</summary>
    private void RunTagging(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    private void ReportTags(int changes) => Log(changes > 0 ? Text.Format("mvm-tagging.009", changes) : Text.Get("mvm-tagging.008"));

    private void AssignComponent(object? p)
    {
        var tag = p as string ?? Ui.PromptText(Text.Get("mvm-tagging.007"), Text.Get("mvm-tagging.006"));
        if (string.IsNullOrWhiteSpace(tag)) return;
        RunTagging(() => Log(Text.Format("mvm-tagging.005", Tagging.AssignToComponent(SelectedSymbols(), tag).Tag)));
    }

    private void RenameComponent(object? p)
    {
        var sym = SelectedSymbols()[0];
        var tag = p as string ?? Ui.PromptText(Text.Get("mvm-tagging.004"), Text.Get("mvm-tagging.003"), TagOf(Doc.Get<SymbolInstance>(sym)!));
        if (string.IsNullOrWhiteSpace(tag)) return;
        RunTagging(() => Tagging.RenameComponent(sym, tag));
    }

    /// <summary>Repère affiché d'un symbole : celui de son composant s'il en a un.</summary>
    internal string TagOf(SymbolInstance s) =>
        s.ComponentId is { } c && Doc.Get<Component>(c) is { } comp ? comp.Tag : s.Tag;

    private void EditTagSettings()
    {
        var draft = TagSettingsDraft.Load(Doc, ActiveFolio?.FolioId);
        if (!Ui.EditTagSettings(draft)) return;
        RunTagging(() =>
        {
            Tagging.UpdateSettings(draft.ToChanges());
            Log(Text.Get("mvm-tagging.002"));
        });
    }

    private void OnCrossRefsUpdated(object? sender, EventArgs e) => RefreshCrossRefs();

    /// <summary>Donne les renvois au rendu, reconstruit l'arbre des composants et la liste des anomalies de repérage.</summary>
    private void RefreshCrossRefs()
    {
        Options.CrossRefs = CrossRefs.Current;
        Components.Rebuild(CrossRefs.Devices, Catalog);
        TagIssues.Clear();
        foreach (var i in CrossRefs.Current.Issues)
        {
            var row = TagIssueRow.From(i, CrossRefs.Devices, Doc);
            if (row.Target is { } t && LammeCAD.Application.Power.GeneratedContent.IsGenerated(Doc.Get(t))) continue; // calques gen.* : pas de double comptage
            TagIssues.Add(row);
        }
        TagIssueSummary = Text.Format("mvm-tagging.001", TagIssues.Count);
        foreach (var f in Folios) f.RaiseRedraw();
    }

    /// <summary>Navigation vers une anomalie de repérage. Faux sans cible ou si l'entité n'existe plus.</summary>
    public bool NavigateTo(TagIssueRow row) => row.Target is { } id && NavigateTo(id);
}
