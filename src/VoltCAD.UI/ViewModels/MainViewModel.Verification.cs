using VoltCAD.Application.Revisions;
using VoltCAD.Application.Tools;
using VoltCAD.Application.Verification;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Revisions;
using VoltCAD.Domain.Verification;
using VoltCAD.Infrastructure.Export;
using VoltCAD.Infrastructure.Persistence;

namespace VoltCAD.UI.ViewModels;

/// <summary>Paramètres de <c>project.revision.create</c> (le paramètre nul ouvre la saisie).</summary>
public sealed record CreateRevisionArgs(string Name, string Note = "");

/// <summary>Révision visée par <c>project.revision.restore</c>, <c>project.revision.delete</c> ou <c>project.revision.compare</c> (<see cref="To"/> nul = état courant).</summary>
public sealed record RevisionArgs(Guid Id, Guid? To = null);

/// <summary>Vérificateur de projet, révisions et extensions (P9 : F-15, F-14, F-21).</summary>
public sealed partial class MainViewModel
{
    private const string CheckExportFilter = "Classeur Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv|Document PDF (*.pdf)|*.pdf|JSON (*.json)|*.json";

    /// <summary>Journal des révisions du projet courant (hors historique d'annulation).</summary>
    public RevisionLog Revisions { get; private set; } = new();
    public RevisionService RevisionSvc { get; private set; } = null!;
    public VerificationService CheckSvc { get; private set; } = null!;
    public VerificationPanelViewModel CheckPanel { get; private set; } = null!;
    public RevisionsViewModel RevisionPanel { get; private set; } = null!;
    public PluginsViewModel Plugins { get; private set; } = null!;

    /// <summary>Dossier des extensions déclaratives (<c>%LOCALAPPDATA%\VoltCAD\plugins</c> par défaut).</summary>
    public string PluginsDirectory => _opt.PluginsDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoltCAD", "plugins");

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
    }

    private void OnRevisionsChanged(object? sender, EventArgs e)
    {
        RevisionPanel?.Refresh();
        Refresh();
    }

    private void OnVerificationDocChanged() => CheckPanel?.MarkStaleIfChanged();

    private void RegisterVerificationCommands()
    {
        const string V = VerificationCommands.Menu, R = RevisionCommands.Menu;
        Reg(VerificationCommands.Project.Id, VerificationCommands.Project.Title, V, "F-15", null, _ => Guard(() => RunCheck(null)));
        Reg(VerificationCommands.DuplicateTags.Id, VerificationCommands.DuplicateTags.Title, V, "F-15", null, _ => Guard(() => RunCheck(VerificationService.IsDuplicateTagRule)));
        Reg(VerificationCommands.Export.Id, VerificationCommands.Export.Title, V, "F-15", null, p => Guard(() => ExportCheck(p as string)), sep: true);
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
        Log($"Vérification : {report.Count(Severity.Error)} erreur(s), {report.Count(Severity.Warning)} avertissement(s), {report.Count(Severity.Info)} information(s).");
        ResultsTabRequested?.Invoke(5);
    }

    private void ExportCheck(string? path)
    {
        if (CheckSvc.IsStale) RunCheck(CheckSvc.LastFilter);   // rapport périmé : recalcul avant export
        path ??= Ui.PickSaveFile(CheckExportFilter, "Exporter le rapport de vérification", ".xlsx", "verification");
        if (path == null) return;
        var format = ExportFormats.FromExtension(path) ?? throw new ArgumentException("extension non prise en charge (xlsx, csv, pdf, json)");
        VerificationExport.Write(CheckSvc.LastReport!, CheckSvc.LastContext, path, format);
        Log($"Rapport de vérification exporté : {path}");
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
        if (!Ui.EditForm("Réglages de vérification", fields, () => null)) return;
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
            var n = Ui.PromptText("Créer une révision", "Nom de la révision :");
            if (n == null) return;
            name = n;
            note = Ui.PromptText("Créer une révision", "Note (facultative) :") ?? "";
        }
        var entry = RevisionSvc.Create(name, note);
        Log($"Révision créée : « {entry.Info.Name} » ({entry.Info.EntityCount} entités). Elle n'est pas annulable ; enregistrez le projet pour la conserver.");
    }

    private Guid? PickRevision(RevisionArgs? args) => args?.Id ?? RevisionPanel.SelectedId;

    private void CompareRevisions(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } from) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        RevisionPanel.Compare(from, args?.To);
        Log($"Comparaison : {RevisionPanel.DiffSummary}.");
    }

    private void RestoreRevision(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } id) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException("révision introuvable");
        var preview = RevisionSvc.PreviewRestore(id);
        if (preview.IsEmpty) { Ui.Info($"L'état courant est identique à la révision « {entry.Info.Name} » : rien à restaurer."); return; }
        var msg = $"Restaurer la révision « {entry.Info.Name} » ?\n{preview.Count(DiffKind.Added)} entité(s) ajoutée(s), {preview.Count(DiffKind.Removed)} supprimée(s), " +
                  $"{preview.Count(DiffKind.Modified)} modifiée(s). La restauration s'annule en une étape (Ctrl+Z).";
        if (!Ui.AskYesNo(msg, warning: true)) return;
        foreach (var f in Folios) ReturnToSelect(f);   // un outil en cours (aperçu de fil) est annulé avant la restauration
        var net = RevisionSvc.Restore(id);
        Log($"Révision « {entry.Info.Name} » restaurée : {net.Count(DiffKind.Added)} ajoutée(s), {net.Count(DiffKind.Removed)} supprimée(s), {net.Count(DiffKind.Modified)} modifiée(s).");
    }

    /// <summary>Renomme une révision (nom et note saisis) ; hors historique d'annulation.</summary>
    public void RenameRevision(Guid id) => Guard(() =>
    {
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException("révision introuvable");
        var name = Ui.PromptText("Renommer la révision", "Nom de la révision :", entry.Info.Name);
        if (name == null) return;
        var note = Ui.PromptText("Renommer la révision", "Note (facultative) :", entry.Info.Note) ?? entry.Info.Note;
        RevisionSvc.Rename(id, name, note);
    });

    private void DeleteRevision(RevisionArgs? args)
    {
        if (PickRevision(args) is not { } id) { RevisionPanel.Refresh(); Ui.ShowRevisionWindow(this); return; }
        var entry = Revisions.Find(id) ?? throw new InvalidOperationException("révision introuvable");
        if (!Ui.AskYesNo($"Supprimer la révision « {entry.Info.Name} » ?\nAction non annulable.", warning: true)) return;
        RevisionSvc.Delete(id);
        Log($"Révision supprimée : « {entry.Info.Name} ».");
    }
}
