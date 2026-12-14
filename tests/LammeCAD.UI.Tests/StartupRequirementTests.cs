using FluentAssertions;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Lancement sans fichier : un projet enregistré sur disque est exigé avant de travailler.</summary>
public sealed class StartupRequirementTests
{
    [Fact]
    public void Closing_the_start_screen_quits_the_application()
    {
        using var rig = new Rig();
        var ui = new FakeUi { RequiredStarts = new() };
        var vm = rig.Vm(ui);
        int exits = 0;
        vm.ExitRequested += () => exits++;
        vm.Startup(null);
        exits.Should().Be(1);
        ui.RequiredStartScreens.Should().Be(1);
    }

    [Fact]
    public void A_new_project_must_be_saved_before_work_starts()
    {
        using var rig = new Rig();
        var ui = new FakeUi { RequiredStarts = new(new[] { ("file.new", (object?)null) }), SaveFile = rig.Project("nouveau.vcad") };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.CurrentPath.Should().Be(rig.Project("nouveau.vcad"));
        File.Exists(rig.Project("nouveau.vcad")).Should().BeTrue();
        ui.RequiredStartScreens.Should().Be(1);
    }

    [Fact]
    public void Refusing_to_save_brings_the_start_screen_back()
    {
        using var rig = new Rig();
        var ui = new FakeUi { RequiredStarts = new(new[] { ("file.new", (object?)null) }), SaveFile = null };
        var vm = rig.Vm(ui);
        int exits = 0;
        vm.ExitRequested += () => exits++;
        vm.Startup(null);
        ui.Messages.Should().Contain(m => m.StartsWith("info: "));
        ui.RequiredStartScreens.Should().Be(2);   // revenu à l'écran d'accueil, puis fermé
        exits.Should().Be(1);
        vm.CurrentPath.Should().BeNull();
    }

    [Fact]
    public void Opening_an_existing_project_satisfies_the_requirement()
    {
        using var rig = new Rig();
        var seed = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        seed.Save();
        seed.Shutdown();
        var ui = new FakeUi { RequiredStarts = new(new[] { ("file.open", (object?)rig.Project()) }) };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.CurrentPath.Should().Be(rig.Project());
        ui.RequiredStartScreens.Should().Be(1);
    }

    /// <summary>Arrêt brutal d'un projet jamais enregistré : une copie de récupération sans fichier d'origine reste au prochain lancement.</summary>
    private static void CrashUnsaved(Rig rig)
    {
        var a = rig.Vm();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.AbandonWithoutCleanup();
    }

    [Fact]
    public void A_restored_unsaved_copy_must_be_saved_before_work_starts()
    {
        using var rig = new Rig();
        CrashUnsaved(rig);
        var ui = new FakeUi { RequiredStarts = new(), YesNo = true, SaveFile = rig.Project("recupere.vcad") };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.Folios.Should().HaveCount(2, "copie restaurée");
        vm.CurrentPath.Should().Be(rig.Project("recupere.vcad"));
        File.Exists(rig.Project("recupere.vcad")).Should().BeTrue();
        ui.RequiredStartScreens.Should().Be(0);
    }

    [Fact]
    public void Refusing_to_save_a_restored_copy_brings_the_start_screen()
    {
        using var rig = new Rig();
        CrashUnsaved(rig);
        var ui = new FakeUi { RequiredStarts = new(), YesNo = true, SaveFile = null };
        var vm = rig.Vm(ui);
        int exits = 0;
        vm.ExitRequested += () => exits++;
        vm.Startup(null);
        ui.Messages.Should().Contain(m => m.StartsWith("info: "));
        ui.RequiredStartScreens.Should().Be(1);
        exits.Should().Be(1);
    }

    [Fact]
    public void Declining_the_recovery_shows_the_start_screen()
    {
        using var rig = new Rig();
        CrashUnsaved(rig);
        var ui = new FakeUi { RequiredStarts = new(), YesNo = false };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        ui.RequiredStartScreens.Should().Be(1);
    }

    [Fact]
    public void A_command_that_creates_no_project_shows_the_start_screen_again()
    {
        using var rig = new Rig();
        var ui = new FakeUi { RequiredStarts = new(new[] { ("help.shortcuts.sheet", (object?)null) }) };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        ui.RequiredStartScreens.Should().Be(2);
        ui.Messages.Should().NotContain(m => m.StartsWith("info: "));
    }
}
