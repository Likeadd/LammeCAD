using LammeCAD.Application.Localization;
using LammeCAD.Application.Revisions;
using LammeCAD.Application.Tools;
using LammeCAD.Application.Verification;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Persistence;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètres de <c>project.revision.create</c> (le paramètre nul ouvre la saisie).</summary>
public sealed record CreateRevisionArgs(string Name, string Note = "");

/// <summary>Révision visée par <c>project.revision.restore</c>, <c>project.revision.delete</c> ou <c>project.revision.compare</c> (<see cref="To"/> nul = état courant).</summary>
public sealed record RevisionArgs(Guid Id, Guid? To = null);

/// <summary>Vérificateur de projet, révisions et extensions (P9 : F-15, F-14, F-21).</summary>
public sealed partial class MainViewModel
{
    private static string CheckExportFilter => Text.Get("x.filter.CheckExportFilter");

    /// <summary>Journal des révisions du projet courant (hors historique d'annulation).</summary>
    public RevisionLog Revisions { get; private set; } = new();
    public RevisionService RevisionSvc { get; private set; } = null!;
    public VerificationService CheckSvc { get; private set; } = null!;
    public VerificationPanelViewModel CheckPanel { get; private set; } = null!;
    public RevisionsViewModel RevisionPanel { get; private set; } = null!;
    public PluginsViewModel Plugins { get; private set; } = null!;

    /// <summary>Dossier des extensions déclaratives (<c>%LOCALAPPDATA%\LammeCAD\plugins</c> par défaut).</summary>
    public string PluginsDirectory => _opt.PluginsDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LammeCAD", "plugins");

    /// <summary>Enregistre les préférences maintenant (approbation d'extensions).</summary>
    public void SaveSettingsNow() => SaveSettings();

    private void CreateVerificationServices(RevisionLog log)
    {
        if (Revisions != null) Revisions.Changed -= OnRevisionsChanged;
        Revisions = log;
        Revisions.Changed += OnRevisionsChanged;
        Plugins ??= new PluginsViewModel(this);
        CheckSvc = new VerificationService(Doc, () => Catalog, () => ArticleCatalog, () => Potentials.Result, () => Plugins.ApprovedRules());
        RevisionSvc = new RevisionService(Doc, Revisions, new SystemClock(), () => "");   // aucun champ auteur : jamais d'identité lue automatiquement
        CheckPanel ??= new VerificationPanelViewModel(this);
        RevisionPanel ??= new RevisionsViewModel(this);
        CheckPanel.Refresh();
        RevisionPanel.Refresh();
        Coherence.Reset();
        CoherenceStatus = "";
        ScheduleLiveCheck();
    }

    private void OnRevisionsChanged(object? sender, EventArgs e)
    {
        RevisionPanel?.Refresh();
        Refresh();
    }

    private void OnVerificationDocChanged()
    {
        CheckPanel?.MarkStaleIfChanged();
        ScheduleLiveCheck();
    }

    /// <summary>Dernier plan de réparation calculé (<c>project.repair</c>).</summary>
    public IReadOnlyList<RepairAction>? LastRepairPlan { get; private set; }

    /// <summary>
    /// Réparation automatique : liens vers un symbole ou un fil absent (<see cref="ProjectRepair"/>), listés dans le journal puis appliqués après
    /// confirmation (paramètre <c>true</c> : sans question) en UNE transaction.
    /// </summary>
    private void RepairProject(bool confirmed)
    {
        var plan = ProjectRepair.Plan(Doc.Entities);
        LastRepairPlan = plan;
        if (plan.Count == 0) { Log(Text.Get("repair.none")); return; }
        foreach (var a in plan) Log("  " + Text.Format("repair.kind." + a.Kind.ToString().ToLowerInvariant(), a.Detail.Length > 0 ? a.Detail : a.Subject.ToString()));
        if (!confirmed && !Ui.AskYesNo(Text.Format("repair.ask", plan.Count), warning: true)) return;
        using (var tx = Doc.Begin(Text.Get("cmd.project.repair")))
        {
            foreach (var a in plan) tx.Update(a.Updated);
            tx.Commit();
        }
        Log(Text.Format("repair.done", plan.Count));
    }

    private void RegisterVerificationCommands()
    {
        const string V = VerificationCommands.Menu, R = RevisionCommands.Menu;
        Reg(VerificationCommands.Project.Id, VerificationCommands.Project.Title, V, "F-15", null, _ => Guard(() => RunCheck(null)));
        Reg(VerificationCommands.Conformity.Id, VerificationCommands.Conformity.Title, V, "F-15", "F6", _ => Guard(() => RunConformity()));
        Reg(VerificationCommands.DuplicateTags.Id, VerificationCommands.DuplicateTags.Title, V, "F-15", null, _ => Guard(() => RunCheck(VerificationService.IsDuplicateTagRule)));
        Reg(VerificationCommands.Export.Id, VerificationCommands.Export.Title, V, "F-15", null, p => Guard(() => ExportCheck(p as string)), sep: true);
        Reg("project.repair", "Réparer le projet…", V, "F-23", null, p => Guard(() => RepairProject(p is true)), _ => !Doc.IsReadOnly);
        Reg(VerificationCommands.Settings.Id, VerificationCommands.Settings.Title, V, "F-15", null, p => Guard(() => EditCheckSettings(p as IReadOnlyDictionary<string, RuleSetting>)));
        Reg(VerificationCommands.Plugins.Id, VerificationCommands.Plugins.Title, V, "F-21", null, _ => Guard(() => { Plugins.Reload(); Ui.ShowPluginWindow(this); }), sep: true);

        Reg(RevisionCommands.Create.Id, RevisionCommands.Create.Title, R, "F-14", null, p => Guard(() => CreateRevision(p as CreateRevisionArgs)));
        Reg(RevisionCommands.List.Id, RevisionCommands.List.Title, R, "F-14", null, _ => Guard(() => { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); }));
        Reg(RevisionCommands.Compare.Id, RevisionCommands.Compare.Title, R, "F-14", null, p => Guard(() => CompareRevisions(p as RevisionArgs)));
        Reg(RevisionCommands.Restore.Id, RevisionCommands.Restore.Title, R, "F-14", null, p => Guard(() => RestoreRevision(p as RevisionArgs)));
        Reg(RevisionCommands.Delete.Id, RevisionCommands.Delete.Title, R, "F-14", null, p => Guard(() => DeleteRevision(p as RevisionArgs)));
    }

    // ---------- vérification ----------

    private void RunCheck(Func<string, bool>? filter)
    {
        var report = CheckSvc.Run(filter);
        CheckPanel.Refresh();
        Log(Text.Format("mvm-verification.018", report.Count(Severity.Error), report.Count(Severity.Warning), report.Count(Severity.Info)));
        ResultsTabRequested?.Invoke(VerificationTab);
    }

    /// <summary>Contrôles avant fabrication, avec le rappel qu'il s'agit d'une vérification logique.</summary>
    private void RunConformity()
    {
        RunCheck(VerificationCommands.IsConformityRule);
        Notify(Text.Get("check.conformity.notice"));
    }

    private void ExportCheck(string? path)
    {
        if (CheckSvc.IsStale) RunCheck(CheckSvc.LastFilter);   // rapport périmé : recalcul avant export
        path ??= Ui.PickSaveFile(CheckExportFilter, Text.Get("mvm-verification.017"), ".xlsx", "verification");
        if (path == null) return;
        var format = ExportFormats.FromExtension(path) ?? throw new ArgumentException(Text.Get("mvm-verification.016"));
        VerificationExport.Write(CheckSvc.LastReport!, CheckSvc.LastContext, path, format);
        Log(Text.Format("mvm-verification.015", path));
    }

    private void EditCheckSettings(IReadOnlyDictionary<string, RuleSetting>? changes)
    {
        if (changes != null) { CheckSvc.SetRules(changes); return; }
        var rules = CheckSvc.AllRules();
        var fields = rules.Select(r =>
        {
            var current = RuleChoices.Of(CheckSvc.SettingOf(r.Id));
            return new FormField($"{r.Id} — {r.Title}", () => current, s => current = s, RuleChoices.All);
        }).ToList();
        if (!Ui.EditForm(Text.Get("mvm-verification.014"), fields, () => null)) return;
        var diff = new Dictionary<string, RuleSetting>(StringComparer.Ordinal);
        for (int i = 0; i < rules.Count; i++)
        {
            var wanted = RuleChoices.Parse(fields[i].Get());
            if (wanted != CheckSvc.SettingOf(rules[i].Id)) diff[rules[i].Id] = wanted;
        }
        if (diff.Count > 0) CheckSvc.SetRules(diff);   // une seule étape d'annulation
    }

    /// <summary>Navigation depuis le panneau Vérification : entité dessinée, sinon sélection de l'objet logique. Faux si l'objet n'existe plus.</summary>
    public bool NavigateToFinding(FindingRow row)
    {
        if (row.Target is not { } id) return false;
        return GoToEntity(id);
    }

    /// <summary>Active le folio de l'entité et la sélectionne ; objet logique non dessiné : sélection dans les arbres. Faux si l'entité n'existe plus.</summary>
    public bool GoToEntity(EntityId id)
    {
        if (Doc.Get(id) == null) return false;
        if (NavigateTo(id)) return true;
        if (Doc.Get(id) is FolioEntity) return false;
        SelectLogical(id);
        return true;
    }

    // ---------- révisions ----------

    private void CreateRevision(CreateRevisionArgs? args)
    {
        string name, note;
        if (args != null) (name, note) = (args.Name, args.Note);
        else
        {
            var n = Ui.PromptText(Text.Get("mvm-verification.013"), Text.Get("mvm-verification.006"));
            if (n == null) return;
            name = n;
            note = Ui.PromptText(Text.Get("mvm-verification.013"), Text.Get("mvm-verification.004")) ?? "";
        }
        var entry = RevisionSvc.Create(name, note);
        Log(Text.Format("mvm-verification.012", entry.Info.Name, entry.Info.EntityCount));
    }

    private Guid? PickRevision(RevisionArgs? args) => args?.Id ?? RevisionPanel.SelectedId;

    private void CompareRevisions(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } from) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        RevisionPanel.Compare(from, args?.To);
        Log(Text.Format("mvm-verification.011", RevisionPanel.DiffSummary));
    }

    private void RestoreRevision(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } id) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException(Text.Get("mvm-verification.003"));
        var preview = RevisionSvc.PreviewRestore(id);
        if (preview.IsEmpty) { Ui.Info(Text.Format("mvm-verification.010", entry.Info.Name)); return; }
        var msg = Text.Format("mvm-verification.009", entry.Info.Name, preview.Count(DiffKind.Added), preview.Count(DiffKind.Removed)) +
                  Text.Format("mvm-verification.008", preview.Count(DiffKind.Modified));
        if (!Ui.AskYesNo(msg, warning: true)) return;
        foreach (var f in Folios) ReturnToSelect(f);   // un outil en cours (aperçu de fil) est annulé avant la restauration
        var net = RevisionSvc.Restore(id);
        Log(Text.Format("mvm-verification.007", entry.Info.Name, net.Count(DiffKind.Added), net.Count(DiffKind.Removed), net.Count(DiffKind.Modified)));
        foreach (var warning in RevisionSvc.LastRestoreWarnings) Log(warning);
    }

    /// <summary>Renomme une révision (nom et note saisis) ; hors historique d'annulation.</summary>
    public void RenameRevision(Guid id) => Guard(() =>
    {
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException(Text.Get("mvm-verification.003"));
        var name = Ui.PromptText(Text.Get("mvm-verification.005"), Text.Get("mvm-verification.006"), entry.Info.Name);
        if (name == null) return;
        var note = Ui.PromptText(Text.Get("mvm-verification.005"), Text.Get("mvm-verification.004"), entry.Info.Note) ?? entry.Info.Note;
        RevisionSvc.Rename(id, name, note);
    });

    private void DeleteRevision(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } id) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException(Text.Get("mvm-verification.003"));
        if (!Ui.AskYesNo(Text.Format("mvm-verification.002", entry.Info.Name), warning: true)) return;
        RevisionSvc.Delete(id);
        Log(Text.Format("mvm-verification.001", entry.Info.Name));
    }
}
