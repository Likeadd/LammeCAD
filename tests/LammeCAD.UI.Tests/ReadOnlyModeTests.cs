using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Locking;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Mode lecture seule (P20 / f) : aucune transaction possible, navigation et export permis, « Enregistrer sous » rend une copie modifiable.</summary>
public class ReadOnlyModeTests
{
    private static string SavedProject(Rig rig)
    {
        var ui = new FakeUi { SaveFile = rig.Project() };
        var vm = rig.Vm(ui);
        vm.Save().Should().BeTrue();
        vm.Registry.Execute("file.new");      // libère le verrou du projet enregistré
        return rig.Project();
    }

    [Fact]
    public void A_read_only_document_refuses_every_transaction_before_writing_anything()
    {
        var doc = ProjectDocument.CreateNew("p");
        doc.IsReadOnly = true;
        int before = doc.Count;
        var act = () => doc.Begin("ajout");
        act.Should().Throw<DocumentReadOnlyException>().Which.Operation.Should().Be("ajout");
        doc.InTransaction.Should().BeFalse();
        doc.Count.Should().Be(before);
        doc.CanUndo.Should().BeFalse();
        doc.Invoking(d => d.Undo()).Should().Throw<DocumentReadOnlyException>();
    }

    [Fact]
    public void Clearing_the_history_keeps_the_modified_state()
    {
        var doc = ProjectDocument.CreateNew("p");
        doc.MarkSaved();
        using (var tx = doc.Begin("dossier")) { tx.Add(new Folio { Id = EntityId.New(), Name = "F2", Number = 2 }); tx.Commit(); }
        doc.IsDirty.Should().BeTrue();
        doc.ClearHistory();
        doc.CanUndo.Should().BeFalse();
        doc.IsDirty.Should().BeTrue("vider l'historique n'enregistre rien");
    }

    [Fact]
    public void Open_read_only_refuses_changes_allows_export_and_save_as_makes_an_editable_copy()
    {
        using var rig = new Rig();
        var path = SavedProject(rig);
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("file.open.readonly", path).Should().BeTrue();

        vm.IsReadOnly.Should().BeTrue();
        vm.Title.Should().Contain(LammeCAD.Application.Localization.Text.Get("ro.title"));
        vm.ReadOnlyBannerVisibility.Should().Be(System.Windows.Visibility.Visible);
        int folios = vm.Doc.Folios.Count();
        vm.Registry.Execute("folio.add").Should().BeFalse("le document refuse la transaction");
        vm.Doc.Folios.Should().HaveCount(folios);
        vm.IsModified.Should().BeFalse();
        using (var free = ProjectFileLock.TryAcquire(path)) free.Should().NotBeNull("aucun verrou pris en lecture seule");

        var copy = rig.Project("copie.vcad");
        ui.SaveFile = path;
        vm.Save().Should().BeFalse("le fichier ouvert en lecture seule n'est jamais écrasé");
        ui.SaveFile = copy;
        vm.Save().Should().BeTrue("Enregistrer passe par Enregistrer sous");
        vm.IsReadOnly.Should().BeFalse();
        vm.CurrentPath.Should().Be(copy);
        vm.Registry.Execute("folio.add").Should().BeTrue();
        vm.Doc.Folios.Should().HaveCount(folios + 1);
        ProjectStore.OpenProject(path).Document.Folios.Should().HaveCount(folios, "l'original n'est pas modifié");
    }

    [Fact]
    public void A_project_locked_by_another_instance_opens_read_only_when_accepted_or_not_at_all()
    {
        using var rig = new Rig();
        var path = SavedProject(rig);
        using var held = ProjectFileLock.TryAcquire(path);
        held.Should().NotBeNull();

        var ui = new FakeUi { YesNo = false };
        var vm = rig.Vm(ui);
        vm.Open(path);
        vm.CurrentPath.Should().NotBe(path, "refusé par l'utilisateur : rien n'est ouvert");

        ui.YesNo = true;
        vm.Open(path);
        vm.CurrentPath.Should().Be(path);
        vm.IsReadOnly.Should().BeTrue();
    }

    [Fact]
    public void A_file_read_only_on_disk_opens_read_only()
    {
        using var rig = new Rig();
        var path = SavedProject(rig);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        try
        {
            var vm = rig.Vm(new FakeUi());
            vm.Open(path);
            vm.IsReadOnly.Should().BeTrue();
        }
        finally { File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly); }
    }
}
