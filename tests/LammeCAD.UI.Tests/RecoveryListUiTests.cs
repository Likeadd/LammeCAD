using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec 15 § 6 (D6) : toutes les copies de récupération sont listées ; ouvrir, supprimer ou « plus tard ».</summary>
public class RecoveryListUiTests
{
    private static string[] Copies(Rig rig) => Directory.Exists(rig.Autosave) ? Directory.GetFiles(rig.Autosave, "*.autosave.vcad") : Array.Empty<string>();

    /// <summary>Deux copies : un projet sans fichier (1 folio ajouté) et un projet enregistré (2 folios ajoutés), après arrêts brutaux.</summary>
    private static void TwoCrashes(Rig rig)
    {
        var a = rig.Vm();
        a.Registry.Execute("folio.add");
        a.AutosaveNow();
        a.AbandonWithoutCleanup();
        var b = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        b.Save().Should().BeTrue();
        b.Registry.Execute("folio.add");
        b.Registry.Execute("folio.add");
        b.AutosaveNow();
        b.AbandonWithoutCleanup();
    }

    [Fact]
    public void D6_two_recoverable_copies_are_both_listed_and_later_deletes_nothing()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        Copies(rig).Should().HaveCount(2);

        List<string>? seen = null;
        var ui = new FakeUi { FormEdit = f => seen = f[0].Choices!.ToList() };
        ui.FormEdit = f => { seen = f[0].Choices!.ToList(); f[1].Text = Text.Get("p14.f.rec.later"); };
        var vm = rig.Vm(ui);
        vm.Startup(null);

        seen.Should().HaveCount(2);
        vm.Folios.Should().HaveCount(1, "rien n'est ouvert");
        ui.Questions.Should().Be(0);
        Copies(rig).Should().HaveCount(2, "« plus tard » ne supprime rien");

        var cancelled = new FakeUi();                                         // formulaire annulé = plus tard
        rig.Vm(cancelled).Startup(null);
        Copies(rig).Should().HaveCount(2);
    }

    [Fact]
    public void B1_later_then_clean_shutdown_keeps_every_copy()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        var ui = new FakeUi { FormEdit = f => f[1].Text = Text.Get("p14.f.rec.later") };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.Registry.Execute("file.recovery.list");
        vm.Registry.Execute("file.new");
        vm.Shutdown();
        Copies(rig).Should().HaveCount(2, "« plus tard » ne supprime rien, même après une fermeture propre");
    }

    [Fact]
    public void B1_opening_one_copy_then_new_project_and_shutdown_keeps_the_other()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        var ui = new FakeUi
        {
            FormEdit = f =>
            {
                if (f[0].Choices is not { } choices) return;   // propriétés du nouveau projet : laissées telles quelles
                f[0].Text = choices.Single(i => i.Contains("p.vcad"));
                f[1].Text = Text.Get("p14.f.rec.open");
            },
        };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.Registry.Execute("file.new");
        vm.Shutdown();
        var left = new LammeCAD.Infrastructure.Recovery.AutosaveManager(rig.Autosave).FindRecoverable();
        left.Should().ContainSingle().Which.SourcePath.Should().Be("", "la copie du projet sans fichier, jamais choisie, subsiste");
    }

    [Fact]
    public void D6_opening_the_second_copy_loads_it_as_modified_under_its_original_path()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        List<string>? items = null;
        var ui = new FakeUi
        {
            FormEdit = f =>
            {
                items = f[0].Choices!.ToList();
                f[0].Text = items.Single(i => i.Contains("p.vcad"));
                f[1].Text = Text.Get("p14.f.rec.open");
            },
        };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        vm.Folios.Should().HaveCount(3);
        vm.IsModified.Should().BeTrue();
        vm.CurrentPath.Should().Be(rig.Project());
    }

    [Fact]
    public void Deleting_one_copy_removes_only_that_copy()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        var ui = new FakeUi
        {
            FormEdit = f =>
            {
                f[0].Text = f[0].Choices!.Single(i => i.Contains("p.vcad"));
                f[1].Text = Text.Get("p14.f.rec.delete");
            },
        };
        rig.Vm(ui).Startup(null);
        var left = Copies(rig);
        left.Should().HaveCount(1);
        var remaining = new LammeCAD.Infrastructure.Recovery.AutosaveManager(rig.Autosave).FindRecoverable().Single();
        remaining.SourcePath.Should().Be("", "la copie du projet sans fichier subsiste");
    }

    [Fact]
    public void Recovery_command_lists_copies_on_demand_and_reports_when_there_are_none()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("file.recovery.list");
        ui.Messages.Last().Should().StartWith("info:");

        TwoCrashes(rig);
        var ui2 = new FakeUi { FormEdit = f => f[1].Text = Text.Get("p14.f.rec.open") };
        var vm2 = rig.Vm(ui2);
        vm2.Registry.Execute("file.recovery.list");
        vm2.IsModified.Should().BeTrue("la première entrée (la plus récente) est ouverte");
    }

    [Fact]
    public void Unreadable_copy_is_never_listed()
    {
        using var rig = new Rig();
        TwoCrashes(rig);
        var file = Copies(rig).First();
        var bytes = File.ReadAllBytes(file);
        File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]);
        List<string>? seen = null;
        var ui = new FakeUi { FormEdit = f => seen = f[0].Choices!.ToList() };
        var vm = rig.Vm(ui);
        vm.Startup(null);
        seen.Should().BeNull("une seule copie lisible : question classique, pas de liste");
        ui.Questions.Should().Be(1);
    }
}
