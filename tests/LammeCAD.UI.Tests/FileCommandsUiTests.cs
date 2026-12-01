using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec 15 § 6 (D1, D3-D5, D7) : copie, enregistrement automatique, sauvegardes de secours, espaces de travail. Aucun dossier réel (Rig), aucune attente temporelle.</summary>
public class FileCommandsUiTests
{
    private static string[] AutosaveFiles(Rig rig) => Directory.Exists(rig.Autosave) ? Directory.GetFiles(rig.Autosave, "*.autosave.vcad") : Array.Empty<string>();

    private static MainViewModel Saved(Rig rig, FakeUi ui)
    {
        ui.SaveFile = rig.Project();
        var vm = rig.Vm(ui);
        vm.Save().Should().BeTrue();
        return vm;
    }

    // ---------- enregistrer une copie ----------

    [Fact]
    public void Save_copy_writes_the_current_state_and_keeps_path_modified_state_and_lock()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        vm.Registry.Execute("folio.add");
        vm.IsModified.Should().BeTrue();
        var copy = rig.Project("copie.vcad");
        ui.SaveFile = copy;
        vm.Registry.Execute("file.save.copy");

        ProjectStore.OpenProject(copy).Document.Folios.Should().HaveCount(2);
        ProjectStore.OpenProject(rig.Project()).Document.Folios.Should().HaveCount(1, "le projet n'est pas réécrit");
        vm.CurrentPath.Should().Be(rig.Project());
        vm.IsModified.Should().BeTrue();
        ProjectFileLock.TryAcquire(rig.Project()).Should().BeNull("le verrou du projet est conservé");
        using var free = ProjectFileLock.TryAcquire(copy);
        free.Should().NotBeNull("le verrou de la destination n'est tenu que pendant l'écriture");
    }

    [Fact]
    public void Save_copy_onto_the_current_path_is_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        vm.Registry.Execute("folio.add");
        var before = File.ReadAllBytes(rig.Project());
        ui.SaveFile = rig.Project();
        vm.Registry.Execute("file.save.copy");
        ui.Messages.Last().Should().StartWith("warn:");
        File.ReadAllBytes(rig.Project()).Should().Equal(before);
        vm.IsModified.Should().BeTrue();
    }

    [Fact]
    public void Save_copy_onto_a_project_locked_by_another_instance_is_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        var other = rig.Project("autre.vcad");
        using var held = ProjectFileLock.TryAcquire(other);
        ui.SaveFile = other;
        vm.Registry.Execute("file.save.copy");
        ui.Messages.Last().Should().StartWith("warn:");
        File.Exists(other).Should().BeFalse();
    }

    // ---------- enregistrement automatique (D5) ----------

    [Fact]
    public void D5_toggle_off_stops_writing_deletes_the_session_copy_and_persists_the_setting()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        vm.AutosaveNow();
        AutosaveFiles(rig).Should().HaveCount(1);

        vm.Registry.Execute("file.autosave.toggle");
        vm.Settings.AutosaveEnabled.Should().BeFalse();
        AutosaveFiles(rig).Should().BeEmpty("la copie de la session est supprimée");
        vm.AutosaveNow();
        AutosaveFiles(rig).Should().BeEmpty("la bascule désactivée : rien n'est écrit");
        AppSettings.Load(rig.Settings).AutosaveEnabled.Should().BeFalse();

        vm.Registry.Execute("file.autosave.toggle");
        vm.AutosaveNow();
        AutosaveFiles(rig).Should().HaveCount(1);
    }

    [Fact]
    public void D5_config_clamps_interval_and_keep_and_rejects_non_numbers()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(60), "défaut inchangé");
        ui.FormEdit = f => { FakeUi.Fill(f, Text.Get("p14.f.autosave.interval"), "10"); FakeUi.Fill(f, Text.Get("p14.f.autosave.keep"), "500"); };
        vm.Registry.Execute("env.autosave.config");
        vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(30));
        vm.Settings.AutosaveIntervalSeconds.Should().Be(30);
        vm.Settings.BackupKeep.Should().Be(100);
        AppSettings.Load(rig.Settings).AutosaveIntervalSeconds.Should().Be(30);

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.f.autosave.interval"), "99999");
        vm.Registry.Execute("env.autosave.config");
        vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(1800));

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.f.autosave.interval"), "abc");
        vm.Registry.Execute("env.autosave.config");
        ui.Messages.Last().Should().StartWith("form:");
        vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(1800), "refus : réglage inchangé");

        ui.FormEdit = f => FakeUi.Fill(f, Text.Get("p14.f.autosave.enabled"), Text.Get("p14.f.no"));
        vm.Registry.Execute("env.autosave.config");
        vm.Settings.AutosaveEnabled.Should().BeFalse();
    }

    [Fact]
    public void D5_timer_follows_the_toggle_and_the_clamped_interval()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Settings);
        new AppSettings { AutosaveIntervalSeconds = 10, AutosaveEnabled = false }.Save(rig.Settings);
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = new FakeUi(), AutosaveTimer = true, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(),
        });
        try
        {
            vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(30), "10 s est borné à 30 s");
            vm.AutosaveTimerRunning.Should().BeFalse("désactivé au démarrage");
            vm.Registry.Execute("file.autosave.toggle");
            vm.AutosaveTimerRunning.Should().BeTrue();
            vm.Registry.Execute("file.autosave.toggle");
            vm.AutosaveTimerRunning.Should().BeFalse();
        }
        finally { vm.Shutdown(); }
    }

    // ---------- sauvegardes de secours (D3, D4) ----------

    [Fact]
    public void Backup_of_an_unsaved_project_is_refused()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("file.backup.create");
        ui.Messages.Last().Should().StartWith("warn:");
        vm.Registry.Execute("file.backup.restore");
        ui.Messages.Last().Should().StartWith("warn:");
    }

    [Fact]
    public void Backup_create_writes_next_to_the_project_and_rotates_with_the_configured_count()
    {
        using var rig = new Rig();
        var vm = Saved(rig, new FakeUi());
        vm.Settings.BackupKeep = 2;
        for (int i = 0; i < 3; i++) vm.Registry.Execute("file.backup.create");
        var folder = BackupStore.FolderFor(rig.Project());
        Directory.GetFiles(folder, "*.vcad").Should().HaveCount(2);
        vm.IsModified.Should().BeFalse("une sauvegarde de secours ne marque rien « enregistré » ni « modifié »");
    }

    [Fact]
    public void D4_restore_saves_the_current_state_first_then_replaces_the_document_as_modified_with_an_empty_undo_stack()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        vm.Registry.Execute("file.backup.create");                     // sauvegarde : 1 folio
        vm.Registry.Execute("folio.add");                              // état courant : 2 folios
        vm.Folios.Should().HaveCount(2);
        var folder = BackupStore.FolderFor(rig.Project());
        var older = Directory.GetFiles(folder, "*.vcad").Single();

        ui.FormEdit = _ => { };                                        // première entrée de la liste
        vm.Registry.Execute("file.backup.restore");

        vm.Folios.Should().HaveCount(1);
        vm.IsModified.Should().BeTrue();
        vm.CurrentPath.Should().Be(rig.Project());
        vm.Doc.CanUndo.Should().BeFalse();
        ProjectFileLock.TryAcquire(rig.Project()).Should().BeNull("le verrou d'origine est conservé");
        var all = Directory.GetFiles(folder, "*.vcad");
        all.Should().HaveCount(2, "l'état courant a été sauvegardé avant la restauration");
        var safety = all.Single(f => f != older);
        ProjectStore.OpenProject(safety).Document.Folios.Should().HaveCount(2, "la restauration est réversible");

        vm.Save().Should().BeTrue();
        ProjectStore.OpenProject(rig.Project()).Document.Folios.Should().HaveCount(1);
        vm.IsModified.Should().BeFalse();
    }

    [Fact]
    public void D4_corrupted_backup_is_refused_and_leaves_document_and_backups_untouched()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        vm.Registry.Execute("file.backup.create");
        vm.Registry.Execute("folio.add");
        var folder = BackupStore.FolderFor(rig.Project());
        var backup = Directory.GetFiles(folder, "*.vcad").Single();
        var bytes = File.ReadAllBytes(backup);
        File.WriteAllBytes(backup, bytes[..(bytes.Length / 2)]);

        ui.FormEdit = _ => { };
        vm.Registry.Execute("file.backup.restore");

        ui.Messages.Last().Should().StartWith("error:");
        vm.Folios.Should().HaveCount(2);
        vm.Doc.CanUndo.Should().BeTrue("document inchangé : pile d'annulation conservée");
        Directory.GetFiles(folder, "*.vcad").Should().HaveCount(1, "aucune sauvegarde de secours créée pour un refus");
    }

    [Fact]
    public void D4_declined_confirmation_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        vm.Registry.Execute("file.backup.create");
        vm.Registry.Execute("folio.add");
        ui.YesNo = false;
        ui.FormEdit = _ => { };
        vm.Registry.Execute("file.backup.restore");
        vm.Folios.Should().HaveCount(2);
        Directory.GetFiles(BackupStore.FolderFor(rig.Project()), "*.vcad").Should().HaveCount(1);
    }

    [Fact]
    public void Restore_accepts_an_explicit_backup_file_outside_the_list()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Saved(rig, ui);
        var other = rig.Project("ancien.vcad");
        File.Copy(rig.Project(), other);
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("file.backup.restore", other);
        vm.Folios.Should().HaveCount(1);
        vm.CurrentPath.Should().Be(rig.Project());
        vm.IsModified.Should().BeTrue();
    }

    // ---------- espaces de travail (D7, volet commandes) ----------

    private const string Layout = "<LayoutRoot><RootPanel Orientation=\"Horizontal\"><LayoutAnchorablePane DockWidth=\"200\"><LayoutAnchorable ContentId=\"explorer\" /></LayoutAnchorablePane></RootPanel></LayoutRoot>";

    private sealed class Window
    {
        public string Current { get; set; } = Layout;
        public int Applied { get; set; }
        public string? Fail { get; set; }
    }

    private static Window Attach(MainViewModel vm)
    {
        var w = new Window();
        vm.CaptureLayout = () => w.Current;
        vm.ApplyLayout = xml => { if (w.Fail != null) return w.Fail; w.Current = xml; w.Applied++; return null; };
        vm.DefaultLayout = Layout;
        return w;
    }

    [Fact]
    public void D7_workspace_saved_then_loaded_applies_the_same_layout_and_remembers_the_name()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "Dessin" };
        var vm = rig.Vm(ui);
        var w = Attach(vm);
        var custom = Layout.Replace("200", "321");
        w.Current = custom;
        vm.Registry.Execute("window.workspace.save");
        vm.Workspaces.List().Should().Equal("Dessin");
        File.Exists(Path.Combine(rig.UiDir, "workspaces", "Dessin.layout.xml")).Should().BeTrue("dossier dérivé du dossier d'interface injecté");
        UiSettings.Load(rig.UiDir).Workspace.Should().Be("Dessin");

        w.Current = Layout;
        vm.Registry.Execute("window.workspace.load", "Dessin");
        w.Current.Should().Be(custom);
        w.Applied.Should().Be(1);

        vm.Registry.Execute("window.workspace.reset");
        w.Current.Should().Be(Layout);
        UiSettings.Load(rig.UiDir).Workspace.Should().BeNull();

        vm.Registry.Execute("window.workspace.delete", "Dessin");
        vm.Workspaces.List().Should().BeEmpty();
    }

    [Fact]
    public void Workspace_with_an_invalid_name_or_hostile_file_is_refused_and_the_layout_is_unchanged()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "a/b" };
        var vm = rig.Vm(ui);
        var w = Attach(vm);
        vm.Registry.Execute("window.workspace.save");
        ui.Messages.Last().Should().StartWith("warn:");
        vm.Workspaces.List().Should().BeEmpty();

        var dir = Path.Combine(rig.UiDir, "workspaces");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "piege.layout.xml"), "<!DOCTYPE LayoutRoot [<!ENTITY x \"y\">]><LayoutRoot>&x;</LayoutRoot>");
        vm.Registry.Execute("window.workspace.load", "piege");
        ui.Messages.Last().Should().StartWith("warn:");
        w.Applied.Should().Be(0);
        w.Current.Should().Be(Layout);

        vm.Workspaces.Save("bon", Layout);
        w.Fail = "boom";
        vm.Registry.Execute("window.workspace.load", "bon");
        ui.Messages.Last().Should().StartWith("warn:").And.Contain("boom");
        UiSettings.Load(rig.UiDir).Workspace.Should().BeNull("un échec ne change pas l'espace courant");
    }

    [Fact]
    public void Workspace_overwrite_asks_for_confirmation_and_deleting_asks_too()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "x" };
        var vm = rig.Vm(ui);
        var w = Attach(vm);
        vm.Registry.Execute("window.workspace.save");
        w.Current = Layout.Replace("200", "999");
        ui.YesNo = false;
        vm.Registry.Execute("window.workspace.save");
        vm.Workspaces.Load("x").Value.Should().Be(Layout, "écrasement refusé");
        vm.Registry.Execute("window.workspace.delete", "x");
        vm.Workspaces.List().Should().Equal(new[] { "x" }, "suppression refusée");
        ui.YesNo = true;
        vm.Registry.Execute("window.workspace.delete", "x");
        vm.Workspaces.List().Should().BeEmpty();
    }

    [Fact]
    public void Last_layout_is_saved_on_close_and_restored_at_startup_and_a_hostile_one_is_ignored()
    {
        using var rig = new Rig();
        var a = rig.Vm();
        var wa = Attach(a);
        wa.Current = Layout.Replace("200", "444");
        a.SaveLastLayout();

        var b = rig.Vm();
        var wb = Attach(b);
        b.RestoreLastLayout();
        wb.Current.Should().Contain("444");

        File.WriteAllText(Path.Combine(rig.UiDir, "workspaces", "last.layout.xml"), "<LayoutRoot>");
        var c = rig.Vm();
        var wc = Attach(c);
        FluentActions.Invoking(() => c.RestoreLastLayout()).Should().NotThrow();
        wc.Applied.Should().Be(0);
    }
}
