using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P12 L1 : commandes d'édition au registre (raccourcis, I6), presse-papiers, transformations, renommer, vue, rechercher.</summary>
public class EditCommandsUiTests
{
    private static TextItem AddText(LammeCAD.UI.ViewModels.MainViewModel vm, double x, double y, string text)
    {
        var t = new TextItem { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, Position = new Point2(x, y), Text = text };
        using var tx = vm.Doc.Begin("t");
        tx.Add(t);
        tx.Commit();
        return t;
    }

    [Fact]
    public void I6_new_commands_have_their_shortcuts_and_no_default_shortcut_is_duplicated()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        var expected = new Dictionary<string, string?>
        {
            ["edit.cut"] = "Ctrl+X", ["edit.copy"] = "Ctrl+C", ["edit.paste"] = "Ctrl+V", ["edit.paste.in.place"] = "Ctrl+Shift+V",
            ["edit.duplicate"] = "Ctrl+D", ["edit.rotate"] = "R", ["edit.rotate.ccw"] = "Shift+R", ["edit.mirror"] = "M", ["edit.rename"] = "F2",
            ["edit.select.invert"] = "Ctrl+Shift+I", ["edit.find"] = "Ctrl+F", ["edit.find.replace"] = "Ctrl+H",
            ["view.grid.toggle"] = "F7", ["view.snap.toggle"] = "F9", ["view.rulers.toggle"] = "Ctrl+R",
            ["symbol.replace"] = null, ["component.replace"] = null, ["folio.rename"] = null,
        };
        foreach (var (id, sc) in expected) reg.Find(id)!.DefaultShortcut.Should().Be(sc, id);
        reg.CommandFor("F2").Should().Be("edit.rename");
        reg.All.Select(d => CommandRegistry.Normalize(d.DefaultShortcut)).Where(s => s != null).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Copy_then_paste_uses_the_paste_tool_one_click_one_step_then_returns_to_selection()
    {
        using var rig = new Rig();
        var clip = new FakeClipboard();
        var vm = rig.Vm(clipboard: clip);
        var f = vm.ActiveFolio!;
        var t = AddText(vm, 20, 20, "a");
        f.Selection.Set(new[] { t.Id });
        int rev = vm.Doc.Revision;
        vm.Registry.Execute("edit.copy").Should().BeTrue();
        vm.Doc.Revision.Should().Be(rev);
        clip.Data.Should().NotBeNull();
        vm.Registry.Execute("edit.paste").Should().BeTrue();
        f.Tool.Should().BeOfType<PasteTool>();
        f.PointerMove(new Point2(100, 100), ModifierKeys.None);
        f.PointerDown(new Point2(100, 100), ModifierKeys.None);
        f.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.paste"));
        vm.Doc.All<TextItem>().Should().HaveCount(2);
        f.Selection.Ids.Should().ContainSingle().Which.Should().NotBe(t.Id);
    }

    [Fact]
    public void Paste_with_an_empty_or_hostile_clipboard_warns_and_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var clip = new FakeClipboard { Data = System.Text.Encoding.UTF8.GetBytes("{\"format\":\"lammecad.fragment\",\"version\":1,\"fragment\":{\"Items\":[{\"$kind\":\"folio\"}]}}") };
        var vm = rig.Vm(ui, clip);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("edit.paste.in.place");
        vm.Registry.Execute("edit.paste");
        ui.Messages.Should().HaveCount(2).And.OnlyContain(m => m.StartsWith("warn:"));
        vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Cut_duplicate_and_paste_in_place_are_single_undo_steps()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        var t = AddText(vm, 20, 20, "a");
        f.Selection.Set(new[] { t.Id });
        vm.Registry.Execute("edit.duplicate");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.duplicate"));
        vm.Registry.Execute("edit.cut");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.cut"));
        vm.Registry.Execute("edit.paste.in.place");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.pasteinplace"));
        vm.Doc.All<TextItem>().Should().HaveCount(2);
    }

    [Fact]
    public void R_and_M_transform_the_selection_with_the_select_tool_and_go_to_the_active_tool_otherwise()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        var t = AddText(vm, 20, 20, "a");
        f.Selection.Set(new[] { t.Id });
        vm.Registry.Execute(vm.Registry.CommandFor("R")!);
        vm.Doc.Get<TextItem>(t.Id)!.Angle.Should().Be(90);
        vm.Registry.Execute(vm.Registry.CommandFor("Shift+R")!);
        vm.Doc.Get<TextItem>(t.Id)!.Angle.Should().Be(0);
        var t2 = AddText(vm, 40, 20, "b");
        f.Selection.Set(new[] { t.Id, t2.Id });
        vm.Registry.Execute(vm.Registry.CommandFor("M")!);
        vm.Doc.Get<TextItem>(t.Id)!.Position.Should().Be(new Point2(40, 20));
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.mirror"));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("draw.wire");
        vm.Registry.Execute("edit.rotate");
        vm.Registry.Execute("edit.mirror");
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        f.Tool.Should().BeOfType<WireTool>();
    }

    [Fact]
    public void F2_renames_the_folio_without_selection_and_the_text_of_a_selected_text()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "Commande" };
        var vm = rig.Vm(ui);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute(vm.Registry.CommandFor("F2")!);
        vm.Doc.Get<Folio>(f.FolioId)!.Name.Should().Be("Commande");
        var t = AddText(vm, 20, 20, "a");
        f.Selection.Set(new[] { t.Id });
        ui.Prompt = "b";
        vm.Registry.Execute("edit.rename");
        vm.Doc.Get<TextItem>(t.Id)!.Text.Should().Be("b");
        var w = new Wire { Id = EntityId.New(), FolioId = f.FolioId, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 0)) };
        using (var tx = vm.Doc.Begin("w")) { tx.Add(w); tx.Commit(); }
        f.Selection.Set(new[] { w.Id });
        vm.Registry.Execute("edit.rename");
        vm.Doc.Get<Wire>(w.Id)!.Should().Match<Wire>(x => x.Number == "b" && x.NumberLocked, "F2 sur un fil : wire.number.manual (P12 L2-b)");
    }

    [Fact]
    public void Invert_selection_twice_restores_it_without_transaction()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.ActiveFolio!;
        var a = AddText(vm, 20, 20, "a");
        var b = AddText(vm, 40, 20, "b");
        f.Selection.Set(new[] { a.Id });
        int rev = vm.Doc.Revision;
        vm.Registry.Execute("edit.select.invert");
        f.Selection.Ids.Should().BeEquivalentTo(new[] { b.Id });
        vm.Registry.Execute("edit.select.invert");
        f.Selection.Ids.Should().BeEquivalentTo(new[] { a.Id });
        vm.Doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void View_toggles_are_view_state_persisted_outside_the_document()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        int rev = vm.Doc.Revision;
        using (Text.Use(Text.French)) vm.SnapStatusText.Should().Contain("actif");
        vm.Registry.Execute("view.grid.toggle");
        vm.Registry.Execute("view.snap.toggle");
        vm.Registry.Execute("view.rulers.toggle");
        vm.Options.ShowGrid.Should().BeFalse();
        vm.Snapper.GridEnabled.Should().BeFalse();
        vm.Options.ShowRulers.Should().BeTrue();
        using (Text.Use(Text.French)) vm.SnapStatusText.Should().Contain("inactif");
        vm.Doc.Revision.Should().Be(rev);
        vm.Doc.UndoHistory.Should().BeEmpty();
        var saved = UiSettings.Load(rig.UiDir);
        (saved.ShowGrid, saved.SnapToGrid, saved.ShowRulers).Should().Be((false, false, true));
        var again = rig.Vm();
        (again.Options.ShowGrid, again.Snapper.GridEnabled, again.Options.ShowRulers).Should().Be((false, false, true));
    }

    [Fact]
    public void Find_replace_previews_then_applies_in_one_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = true, FormEdit = fields => { FakeUi.Fill(fields, Text.Get("p12.find.pattern"), "moteur"); FakeUi.Fill(fields, Text.Get("p12.find.replacement"), "pompe"); } };
        var vm = rig.Vm(ui);
        AddText(vm, 10, 10, "moteur 1");
        AddText(vm, 10, 20, "moteur 2");
        AddText(vm, 10, 30, "moteur 3");
        vm.Registry.Execute("edit.find.replace");
        vm.Doc.All<TextItem>().Select(t => t.Text).Should().BeEquivalentTo("pompe 1", "pompe 2", "pompe 3");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.findreplace"));
        vm.Registry.Execute("edit.find", "pompe");
        vm.Results.Should().Contain(r => r.Contains("3"));
        vm.ActiveFolio!.Selection.Count.Should().Be(1);
    }
}
