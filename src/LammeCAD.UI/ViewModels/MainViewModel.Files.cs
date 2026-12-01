using System.Globalization;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.UI.Workspaces;

namespace LammeCAD.UI.ViewModels;

/// <summary>Spec 15 § 6 (L4-d) : enregistrer une copie, enregistrement automatique, récupération, sauvegardes de secours, espaces de travail.</summary>
public sealed partial class MainViewModel
{
    private BackupStore? _backups;
    private WorkspaceStore? _workspaces;

    /// <summary>Sauvegardes de secours (horloge système).</summary>
    internal BackupStore Backups => _backups ??= new BackupStore();

    /// <summary>Espaces de travail : à côté de <c>ui.json</c> (dossier d'interface injecté par les tests, profil utilisateur sinon).</summary>
    public WorkspaceStore Workspaces => _workspaces ??= new WorkspaceStore(_opt.UiSettingsDirectory == null ? null : Path.Combine(_opt.UiSettingsDirectory, "workspaces"));

    /// <summary>Capture la disposition courante (XML AvalonDock) ; posé par la fenêtre principale.</summary>
    public Func<string>? CaptureLayout { get; set; }

    /// <summary>Applique une disposition ; rend un message d'échec ou nul. La disposition courante reste inchangée en cas d'échec. Posé par la fenêtre principale.</summary>
    public Func<string, string?>? ApplyLayout { get; set; }

    /// <summary>Disposition par défaut, capturée au démarrage avant toute restauration.</summary>
    public string? DefaultLayout { get; set; }

    private void RegisterFileCommands()
    {
        const string F = "Fichier", T = "Outils", W = "Fenêtre";
        Reg("file.open.readonly", "Ouvrir en lecture seule…", F, "F-01", null, p => Open(p as string, readOnly: true));
        Registry.ReadOnlyRefused += (_, _) => Log(Text.Get("ro.refused"));
        Reg("file.save.copy", "Enregistrer une copie…", F, "F-01", null, _ => SaveCopyAs());
        Reg("file.autosave.toggle", "Enregistrement automatique", F, "F-01", null, _ => ToggleAutosave());
        Reg("file.recovery.list", "Copies de récupération…", F, "F-01", null, _ => RecoveryList());
        Reg("file.backup.create", "Créer une sauvegarde de secours", F, "F-14", null, _ => CreateBackup(), sep: true);
        Reg("file.backup.restore", "Restaurer une sauvegarde…", F, "F-14", null, p => RestoreBackup(p as string));
        Reg("env.autosave.config", "Configurer l'enregistrement automatique…", T, "F-21", null, _ => ConfigureAutosave());
        Reg("window.workspace.save", "Enregistrer l'espace de travail…", W, "F-20", null, p => SaveWorkspace(p as string), sep: true);
        Reg("window.workspace.load", "Charger un espace de travail…", W, "F-20", null, p => LoadWorkspace(p as string));
        Reg("window.workspace.delete", "Supprimer un espace de travail…", W, "F-20", null, p => DeleteWorkspace(p as string));
        Reg("window.workspace.reset", "Disposition par défaut", W, "F-20", null, _ => ResetWorkspace());
    }

    private static bool Io(Exception ex) => ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
        or ProjectCorruptedException or UnsupportedVersionException or ArgumentException;

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Liste déroulante d'un seul champ : indice choisi, ou nul si annulé.</summary>
    private int? ChooseIndex(string title, string label, IReadOnlyList<string> items)
    {
        string selected = items[0];
        var field = new FormField(label, () => selected, v => selected = v, items);
        if (!Ui.EditForm(title, new[] { field }, () => items.Contains(selected) ? null : Text.Get("p14.f.choice.bad"))) return null;
        int i = items.ToList().IndexOf(selected);
        return i < 0 ? null : i;
    }

    // ---------- enregistrer une copie ----------

    private void SaveCopyAs()
    {
        var chosen = Ui.PickSaveFile(FileFilter, Text.Get("p14.f.copy.title"), ".vcad", (Doc.Info?.Name ?? "projet") + "-copie");
        if (chosen == null) return;
        if (_path != null && SamePath(chosen, _path)) { Ui.Warn(Text.Get("p14.f.copy.same")); return; }
        // une copie vers un projet ouvert dans une autre instance est refusée ; le verrou n'est tenu que le temps de l'écriture
        using var guard = ProjectFileLock.TryAcquire(chosen);
        if (guard == null) { Ui.Warn(Text.Get("p14.f.copy.locked")); return; }
        try
        {
            ProjectStore.SaveCopy(Doc, Revisions, chosen);
            Log(Text.Format("p14.f.copy.done", chosen));
        }
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.f.copy.fail", ex.Message)); }
    }

    // ---------- enregistrement automatique ----------

    /// <summary>Intervalle effectif de la minuterie (secondes bornées à [30, 1 800]).</summary>
    public TimeSpan AutosaveInterval => TimeSpan.FromSeconds(AppSettings.ClampAutosaveSeconds(Settings.AutosaveIntervalSeconds));

    /// <summary>Vrai si la minuterie tourne (faux dans les tests sans minuterie).</summary>
    public bool AutosaveTimerRunning => _autosaveTimer?.IsEnabled ?? false;

    /// <summary>Applique les réglages d'enregistrement automatique : intervalle borné, minuterie arrêtée si désactivé, copie de session supprimée.</summary>
    public void ApplyAutosaveSettings()
    {
        Settings.AutosaveIntervalSeconds = AppSettings.ClampAutosaveSeconds(Settings.AutosaveIntervalSeconds);
        Settings.BackupKeep = BackupStore.ClampKeep(Settings.BackupKeep);
        if (_autosaveTimer != null)
        {
            _autosaveTimer.Interval = AutosaveInterval;
            if (Settings.AutosaveEnabled) _autosaveTimer.Start(); else _autosaveTimer.Stop();
        }
        if (!Settings.AutosaveEnabled)
        {
            try { _autosave.Discard(_path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.014") + ex.Message); }
        }
        OnPropertyChanged(nameof(AutosaveEnabled));
    }

    public bool AutosaveEnabled => Settings.AutosaveEnabled;

    private void ToggleAutosave()
    {
        Settings.AutosaveEnabled = !Settings.AutosaveEnabled;
        ApplyAutosaveSettings();
        SaveSettings();
        Log(Text.Get(Settings.AutosaveEnabled ? "p14.f.autosave.on" : "p14.f.autosave.off"));
        MenusChanged?.Invoke();
    }

    private void ConfigureAutosave()
    {
        string yes = Text.Get("p14.f.yes"), no = Text.Get("p14.f.no");
        string enabled = Settings.AutosaveEnabled ? yes : no, interval = Settings.AutosaveIntervalSeconds.ToString(CultureInfo.InvariantCulture), keep = Settings.BackupKeep.ToString(CultureInfo.InvariantCulture);
        int newInterval = 0, newKeep = 0;
        var fields = new List<FormField>
        {
            new(Text.Get("p14.f.autosave.enabled"), () => enabled, v => enabled = v, new[] { yes, no }),
            new(Text.Get("p14.f.autosave.interval"), () => interval, v => interval = v),
            new(Text.Get("p14.f.autosave.keep"), () => keep, v => keep = v),
        };
        string? Check()
        {
            if (!int.TryParse(interval.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out newInterval)) return Text.Format("p14.f.autosave.bad", interval);
            if (!int.TryParse(keep.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out newKeep)) return Text.Format("p14.f.autosave.bad", keep);
            return null;
        }
        if (!Ui.EditForm(Text.Get("p14.f.autosave.title"), fields, Check)) return;
        Settings.AutosaveEnabled = enabled == yes;
        Settings.AutosaveIntervalSeconds = newInterval;   // borné par ApplyAutosaveSettings
        Settings.BackupKeep = newKeep;
        ApplyAutosaveSettings();
        SaveSettings();
        Log(Text.Format("p14.f.autosave.saved", Text.Get(Settings.AutosaveEnabled ? "p14.f.on" : "p14.f.off"), Settings.AutosaveIntervalSeconds, Settings.BackupKeep));
        MenusChanged?.Invoke();
    }

    // ---------- récupération ----------

    private void RecoveryList()
    {
        var entries = _autosave.FindRecoverable();
        if (entries.Count == 0) { Ui.Info(Text.Get("p14.f.rec.none")); return; }
        RecoveryList(entries);
    }

    /// <summary>Toutes les copies récupérables : ouvrir celle choisie, la supprimer ou « plus tard » (rien n'est supprimé).</summary>
    private void RecoveryList(IReadOnlyList<RecoveryEntry> entries)
    {
        var items = entries.Select((e, i) => Text.Format("p14.f.rec.item", i + 1, e.SourcePath == "" ? Text.Get("mvm-commands.013") : Path.GetFileName(e.SourcePath),
            e.SavedUtc.ToLocalTime().ToString("g", Text.Current), e.EntityCount)).ToList();
        string open = Text.Get("p14.f.rec.open"), delete = Text.Get("p14.f.rec.delete"), later = Text.Get("p14.f.rec.later");
        string copy = items[0], action = open;
        var fields = new List<FormField>
        {
            new(Text.Get("p14.f.rec.copy"), () => copy, v => copy = v, items),
            new(Text.Get("p14.f.rec.action"), () => action, v => action = v, new[] { open, delete, later }),
        };
        if (!Ui.EditForm(Text.Get("p14.f.rec.title"), fields, () => items.Contains(copy) ? null : Text.Get("p14.f.choice.bad"))) return;
        int index = items.IndexOf(copy);
        if (index < 0 || action == later) return;
        var entry = entries[index];
        if (action == delete)
        {
            try { _autosave.DiscardEntry(entry); Log(Text.Format("p14.f.rec.deleted", items[index])); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Ui.Warn(Text.Format("mvm-commands.010", ex.Message)); }
            return;
        }
        OpenRecovery(entry);
    }

    /// <summary>Ouvre une copie de récupération : document « modifié », verrou d'origine pris si possible.</summary>
    private void OpenRecovery(RecoveryEntry entry)
    {
        if (!ConfirmDiscard()) return;
        string src = entry.SourcePath;
        try
        {
            var file = ProjectStore.OpenProject(entry.AutosavePath);
            var lk = src == "" ? null : ProjectFileLock.TryAcquire(src);
            SetDocument(file.Document, lk == null ? null : src, lk, true, file.Revisions);
            _autosave.Adopt(entry);   // seule la copie ouverte est adoptée (supprimée à l'enregistrement/fermeture) ; les autres restent
            Log(Text.Get("mvm-commands.011"));
        }
        catch (Exception ex)
        {
            Ui.Warn(Text.Format("mvm-commands.010", ex.Message));
        }
    }

    // ---------- sauvegardes de secours ----------

    private void CreateBackup()
    {
        if (_path == null) { Ui.Warn(Text.Get("p14.f.bk.unsaved")); return; }
        try { Log(Text.Format("p14.f.bk.created", Backups.Create(Doc, Revisions, _path, Settings.BackupKeep).Path)); }
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.f.bk.fail", ex.Message)); }
    }

    /// <summary>Restaure une sauvegarde (<paramref name="file"/> : fichier explicite, sinon choix dans la liste). L'état courant est d'abord sauvegardé.</summary>
    private void RestoreBackup(string? file)
    {
        if (_path == null) { Ui.Warn(Text.Get("p14.f.bk.unsaved")); return; }
        if (file == null)
        {
            var entries = Backups.List(_path);
            if (entries.Count == 0) file = Ui.PickOpenFile(FileFilter, Text.Get("p14.f.bk.pick"));
            else
            {
                var items = entries.Select((e, i) => Text.Format("p14.f.bk.item", i + 1, e.CreatedUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Math.Max(1, e.Bytes / 1024))).ToList();
                items.Add(Text.Get("p14.f.bk.other"));
                if (ChooseIndex(Text.Get("p14.f.bk.title"), Text.Get("p14.f.bk.field"), items) is not { } i) return;
                file = i < entries.Count ? entries[i].Path : Ui.PickOpenFile(FileFilter, Text.Get("p14.f.bk.pick"));
            }
            if (file == null) return;
        }
        ProjectFile restored;
        try { restored = ProjectStore.OpenProject(file); }   // integrity_check, migrations, chargement validé : document courant intact en cas d'échec
        catch (Exception ex) when (Io(ex) || ex is FileNotFoundException) { Ui.Error(Text.Format("p14.f.bk.bad", ex.Message)); return; }
        if (!Ui.AskYesNo(Text.Format("p14.f.bk.confirm", Path.GetFileName(file)), warning: true)) return;
        BackupEntry safety;
        try { safety = Backups.Create(Doc, Revisions, _path, Settings.BackupKeep, protect: file); }   // la restauration reste réversible
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.f.bk.fail", ex.Message)); return; }
        var keepLock = _lock;
        _lock = null;                                                                    // SetDocument libère le verrou précédent : on le transmet
        SetDocument(restored.Document, _path, keepLock, true, restored.Revisions);
        foreach (var w in restored.Warnings) Log(Text.Get("mvm-commands.021") + w);
        Log(Text.Format("p14.f.bk.restored", Path.GetFileName(file), Path.GetFileName(safety.Path)));
    }

    // ---------- espaces de travail ----------

    private void SaveWorkspace(string? name)
    {
        if (CaptureLayout == null) { Ui.Warn(Text.Get("p14.ws.unavailable")); return; }
        name ??= Ui.PromptText(Text.Get("p14.ws.save.title"), Text.Get("p14.ws.save.prompt"), UiPrefs.Workspace ?? "");
        if (name == null) return;
        name = name.Trim();
        if (WorkspaceStore.CheckName(name) is { } bad) { Ui.Warn(bad); return; }
        if (LayoutPresets.IsReservedName(name)) { Ui.Warn(Text.Get("layouts.name.preset")); return; }
        if (Workspaces.List().Contains(name, StringComparer.OrdinalIgnoreCase) && !Ui.AskYesNo(Text.Format("p14.ws.overwrite", name), warning: true)) return;
        try
        {
            Workspaces.Save(name, CaptureLayout());
            SetLastWorkspace(name);
            Log(Text.Format("p14.ws.saved", name));
        }
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.ws.apply.fail", ex.Message)); }
    }

    private void LoadWorkspace(string? name)
    {
        if (ApplyLayout == null) { Ui.Warn(Text.Get("p14.ws.unavailable")); return; }
        name ??= ChooseWorkspace();
        if (name == null) return;
        var r = Workspaces.Load(name);
        if (!r.IsOk) { Ui.Warn(Text.Format("p14.ws.apply.fail", r.Error)); return; }
        if (ApplyLayout(r.Value!) is { } error) { Ui.Warn(Text.Format("p14.ws.apply.fail", error)); return; }
        SetLastWorkspace(name);
        Log(Text.Format("p14.ws.loaded", name));
        // fichier antérieur aux préréglages (ou déposé à la main) : chargeable, mais signalé
        if (LayoutPresets.IsReservedName(name)) Ui.Warn(Text.Format("layouts.name.legacy", name));
    }

    private void DeleteWorkspace(string? name)
    {
        name ??= ChooseWorkspace();
        if (name == null) return;
        if (!Ui.AskYesNo(Text.Format("p14.ws.delete.confirm", name), warning: true)) return;
        try
        {
            Workspaces.Delete(name);
            if (string.Equals(UiPrefs.Workspace, name, StringComparison.OrdinalIgnoreCase)) SetLastWorkspace(null);
            Log(Text.Format("p14.ws.deleted", name));
        }
        catch (Exception ex) when (Io(ex)) { Ui.Error(Text.Format("p14.ws.apply.fail", ex.Message)); }
    }

    private string? ChooseWorkspace()
    {
        var names = Workspaces.List();
        if (names.Count == 0) { Ui.Info(Text.Get("p14.ws.none")); return null; }
        return ChooseIndex(Text.Get("p14.ws.pick"), Text.Get("p14.ws.pick"), names) is { } i ? names[i] : null;
    }

    private void ResetWorkspace()
    {
        if (ApplyLayout == null || DefaultLayout == null) { Ui.Warn(Text.Get("p14.ws.unavailable")); return; }
        // habillage épuré : la disposition par défaut est celle du préréglage « Épuré » (panneaux hors écran, ouverts par le rail)
        if (ApplyLayout(Chrome.IsEpure ? LayoutPresets.Xml("epure") : DefaultLayout) is { } error) { Ui.Warn(Text.Format("p14.ws.apply.fail", error)); return; }
        SetLastWorkspace(null);
        Log(Text.Get("p14.ws.reset"));
    }

    private void SetLastWorkspace(string? name)
    {
        UiPrefs.Workspace = name;
        try { UiPrefs.Save(_opt.UiSettingsDirectory); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log(Text.Get("mvm-commands.035") + ex.Message); }
    }

    /// <summary>Restaure la dernière disposition (démarrage) ; absente ou refusée : disposition par défaut conservée.</summary>
    public void RestoreLastLayout()
    {
        if (ApplyLayout == null) return;
        var r = Workspaces.LoadLast();
        if (!r.IsOk) return;
        if (ApplyLayout(r.Value!) is { } error) Log(Text.Format("p14.ws.apply.fail", error));
    }

    /// <summary>Enregistre la disposition courante comme dernière (fermeture).</summary>
    public void SaveLastLayout()
    {
        if (CaptureLayout == null) return;
        try { Workspaces.SaveLast(CaptureLayout()); }
        catch (Exception ex) when (Io(ex)) { Log(Text.Format("p14.ws.apply.fail", ex.Message)); }
    }
}
