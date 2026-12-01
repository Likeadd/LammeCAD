using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P14 § 7.4 (L4-e) : commandes de calques et panneau, sans fenêtre.</summary>
public class LayerCommandsUiTests
{
    private static TextItem Draw(MainViewModel vm, string layer = "0", double x = 20)
    {
        var t = new TextItem { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, Position = new Point2(x, 20), Text = "K1", Layer = layer };
        using var tx = vm.Doc.Begin("init");
        tx.Add(t);
        tx.Commit();
        return t;
    }

    [Fact]
    public void Commands_are_registered_in_the_view_menu_with_titles_in_both_languages_and_no_default_shortcut()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "view.layers.panel", "layer.new", "layer.rename", "layer.delete", "layer.assign", "layer.current" })
        {
            var d = reg.Find(id);
            d.Should().NotBeNull(id);
            d!.Menu.Should().Be("Affichage");
            d.Module.Should().Be("F-17");
            d.DefaultShortcut.Should().BeNull();
            Text.Get("cmd." + id, new System.Globalization.CultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, new System.Globalization.CultureInfo("fr")).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void New_rename_assign_current_delete_each_write_one_undo_step_and_the_panel_follows()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var t = Draw(vm);
        int steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("layer.new", new LayerNewArgs("Annot")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Layers.Rows.Select(r => r.Name).Should().Equal("0", "Annot");

        vm.ActiveFolio!.Selection.Set(new[] { t.Id });
        vm.Registry.Execute("layer.assign", new LayerAssignArgs("annot"));
        vm.Doc.Get<TextItem>(t.Id)!.Layer.Should().Be("Annot");
        vm.Layers.Rows.Single(r => r.Name == "Annot").Count.Should().Be(1);

        vm.Registry.Execute("layer.rename", new LayerRenameArgs("Annot", "Notes"));
        vm.Doc.Get<TextItem>(t.Id)!.Layer.Should().Be("Notes");

        vm.Registry.Execute("layer.current", new LayerCurrentArgs("Notes"));
        vm.Layers.Rows.Single(r => r.Name == "Notes").IsCurrent.Should().BeTrue();

        vm.Registry.Execute("layer.delete", new LayerDeleteArgs("Notes"));
        vm.Doc.Get<TextItem>(t.Id)!.Layer.Should().Be("0");
        vm.Doc.Info!.Settings.ContainsKey("layers.current").Should().BeFalse();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 5);
    }

    [Fact]
    public void Panel_toggles_are_one_transaction_each_and_hiding_purges_the_selection()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var t = Draw(vm, "Cache");
        vm.ActiveFolio!.Selection.Set(new[] { t.Id });
        vm.Layers.Rebuild();
        int steps = vm.Doc.UndoHistory.Count;

        vm.Layers.Rows.Single(r => r.Name == "Cache").IsVisible = false;
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.ActiveFolio.Selection.Count.Should().Be(0);
        vm.Layers.Rows.Single(r => r.Name == "Cache").IsVisible.Should().BeFalse();

        vm.Layers.Rows.Single(r => r.Name == "Cache").IsLocked = true;
        vm.Doc.UndoHistory.Count.Should().Be(steps + 2);
        vm.Doc.Undo(); vm.Doc.Undo();
        vm.Layers.Rows.Single(r => r.Name == "Cache").IsVisible.Should().BeTrue();
    }

    [Fact]
    public void Refusals_warn_and_write_no_changeset()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        Draw(vm, "A");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layer.new", new LayerNewArgs("VC_X"));
        vm.Registry.Execute("layer.new", new LayerNewArgs(""));
        vm.Registry.Execute("layer.rename", new LayerRenameArgs("0", "Z"));
        vm.Registry.Execute("layer.delete", new LayerDeleteArgs("0"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Count(m => m.StartsWith("warn:")).Should().Be(4);
    }

    [Fact]
    public void Creating_on_a_hidden_current_layer_is_allowed_with_a_log_warning()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("layer.new", new LayerNewArgs("Masque", Visible: false));
        vm.Registry.Execute("layer.current", new LayerCurrentArgs("Masque"));
        int log = vm.Results.Count;
        Draw(vm, "Masque");
        vm.Results.Skip(log).Should().Contain(m => m.Contains("Masque"));
    }

    [Fact]
    public void Select_all_skips_hidden_and_locked_layers()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var a = Draw(vm, "0"); Draw(vm, "L", 60); Draw(vm, "H", 100);
        vm.Registry.Execute("layer.new", new LayerNewArgs("L", Locked: true));
        vm.Registry.Execute("layer.new", new LayerNewArgs("H", Visible: false));
        vm.Registry.Execute("edit.select.all");
        vm.ActiveFolio!.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id });
    }
}
