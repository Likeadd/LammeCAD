using System.Windows;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class NewProjectDialogTests
{
    private static NewProjectForm Form(string name, string folder = "") =>
        new() { Name = name, Folder = folder, Templates = new[] { ("", "Projet vierge"), ("tpl", "Modèle") } };

    [Fact]
    public void Form_requires_a_name_an_existing_folder_and_a_free_file_name()
    {
        using var rig = new Rig();
        Form("  ").Validate().Should().Be(Text.Get("newproj.err.name"));
        Form("Armoire").Validate().Should().BeNull("sans dossier : projet non enregistré");
        Form("Armoire").TargetPath.Should().BeNull();
        Form("Armoire", Path.Combine(rig.Root, "absent")).Validate().Should().Contain("absent");
        var ok = Form("Armoire: TGBT/1", rig.Root);
        ok.TargetPath.Should().Be(Path.Combine(rig.Root, "Armoire_ TGBT_1.vcad"));
        ok.Validate().Should().BeNull();
        File.WriteAllText(ok.TargetPath!, "");
        ok.Validate().Should().Contain(ok.TargetPath!);
        new NewProjectForm { Name = "x", TemplateId = "inconnu", Templates = Form("x").Templates }.Validate().Should().NotBeNull();
    }

    [Fact]
    public void Creating_from_the_dialog_applies_name_and_client_saves_into_the_folder_and_leaves_no_undo_history()
    {
        using var rig = new Rig();
        var ui = new FakeUi
        {
            NewProject = f =>
            {
                f.Templates[0].Id.Should().BeEmpty("le projet vierge est proposé en premier");
                f.Name = "Station de pompage"; f.Client = "Acme"; f.Folder = rig.Root;
                return true;
            },
        };
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            vm.Registry.Execute("file.new").Should().BeTrue();
            vm.Doc.Info!.Name.Should().Be("Station de pompage");
            vm.Doc.Info.Client.Should().Be("Acme");
            vm.CurrentPath.Should().Be(Path.Combine(rig.Root, "Station de pompage.vcad"));
            File.Exists(vm.CurrentPath).Should().BeTrue();
            vm.Doc.CanUndo.Should().BeFalse();
            return 0;
        });
    }

    [Fact]
    public void Cancelling_the_dialog_keeps_the_current_project_and_a_template_can_be_chosen()
    {
        using var rig = new Rig();
        var ui = new FakeUi { NewProject = _ => false };
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            var before = vm.Doc;
            var folios = vm.Doc.All<Folio>().Count();
            vm.Registry.Execute("file.new");
            vm.Doc.Should().BeSameAs(before);
            ui.Questions.Should().Be(0, "annuler ne pose aucune question");

            ui.NewProject = f => { f.TemplateId = f.Templates[1].Id; f.Name = "Depuis modèle"; return true; };
            vm.Registry.Execute("file.new");
            vm.Doc.Should().NotBeSameAs(before);
            vm.Doc.Info!.Name.Should().Be("Depuis modèle");
            vm.CurrentPath.Should().BeNull("aucun dossier : projet à enregistrer plus tard");
            vm.Doc.All<Folio>().Should().NotBeEmpty();
            folios.Should().BeGreaterThan(0);
            return 0;
        });
    }

    [Fact]
    public void Window_shows_one_tile_per_template_and_refuses_an_empty_name()
    {
        StaHost.Run(() =>
        {
            var form = Form("Projet");
            var window = new NewProjectWindow(form);
            window.TemplateTiles.Should().HaveCount(2);
            window.CreateButton.IsDefault.Should().BeTrue();
            window.TemplateTiles[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            form.TemplateId.Should().Be("tpl");
            window.NameBox.Text = "";
            window.Create();
            window.ErrorText.Should().Be(Text.Get("newproj.err.name"));
            window.Created.Should().BeFalse();
            window.NameBox.Text = "Armoire";
            window.Create();
            window.Created.Should().BeTrue();
            form.Name.Should().Be("Armoire");
            window.Close();
            return 0;
        });
    }
}
