using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P14 § 5.4 (L4-c) : <c>block.create</c>, <c>block.insert</c>, <c>block.library</c> sans fenêtre.</summary>
public class BlockCommandsUiTests
{
    private static (TextItem T, Wire W) Draw(MainViewModel vm)
    {
        var f = vm.ActiveFolio!.FolioId;
        var t = new TextItem { Id = EntityId.New(), FolioId = f, Position = new Point2(20, 20), Text = "K1" };
        var w = new Wire { Id = EntityId.New(), FolioId = f, Points = ValueList.Of(new Point2(20, 30), new Point2(20, 60)), Number = "3", NumberLocked = true };
        using var tx = vm.Doc.Begin("init");
        tx.Add(t); tx.Add(w);
        tx.Commit();
        return (t, w);
    }

    [Fact]
    public void Commands_are_registered_in_the_insertion_menu_with_titles_in_both_languages_and_no_default_shortcut()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "block.create", "block.insert", "block.library" })
        {
            var d = reg.Find(id);
            d.Should().NotBeNull(id);
            d!.Menu.Should().Be("Insertion");
            d.Module.Should().Be("F-13");
            d.DefaultShortcut.Should().BeNull();
            Text.Get("cmd." + id, new System.Globalization.CultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, new System.Globalization.CultureInfo("fr")).Should().NotBe("cmd." + id);
        }
        reg.Find("macro.record").Should().NotBeNull("enregistrement de commandes : menu Outils, pas Insertion");
    }

    [Fact]
    public void Create_writes_a_vblock_without_touching_the_project_and_lists_it_in_the_library()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (t, w) = Draw(vm);
        vm.ActiveFolio!.Selection.Set(new[] { t.Id, w.Id });
        int rev = vm.Doc.Revision, steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("block.create", new BlockCreateArgs("Démarreur", "Moteurs", "départ direct")).Should().BeTrue();

        vm.Doc.Revision.Should().Be(rev);
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        var list = vm.BlockStore.List();
        list.Should().ContainSingle().Which.Header.Should().Match<BlockHeader>(h => h.Name == "Démarreur" && h.Category == "Moteurs" && h.Description == "départ direct");
        Directory.GetFiles(Path.Combine(rig.Root, "blocks"), "*.vblock").Should().ContainSingle();
        vm.Results.Should().Contain(r => r.Contains("Démarreur"));
    }

    [Fact]
    public void Create_through_the_form_validates_the_header_and_cancel_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var (t, _) = Draw(vm);
        vm.ActiveFolio!.Selection.Set(new[] { t.Id });

        vm.Registry.Execute("block.create");   // formulaire annulé
        vm.BlockStore.List().Should().BeEmpty();

        ui.FormEdit = fields => { FakeUi.Fill(fields, Text.Get("p14.l4c.create.name"), ""); };
        vm.Registry.Execute("block.create");
        ui.Messages.Should().Contain(m => m.StartsWith("form:"));
        vm.BlockStore.List().Should().BeEmpty();

        ui.FormEdit = fields => { FakeUi.Fill(fields, Text.Get("p14.l4c.create.name"), "  Note  "); FakeUi.Fill(fields, Text.Get("p14.l4c.create.category"), "Divers"); };
        vm.Registry.Execute("block.create");
        vm.BlockStore.List().Should().ContainSingle().Which.Header.Name.Should().Be("Note");
    }

    [Fact]
    public void Create_refusals_warn_and_an_existing_name_asks_before_replacing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = rig.Vm(ui);
        var (t, w) = Draw(vm);
        vm.ActiveFolio!.Selection.Set(new[] { t.Id });
        vm.Registry.Execute("block.create", new BlockCreateArgs("Un"));
        vm.ActiveFolio.Selection.Set(new[] { t.Id, w.Id });
        vm.Registry.Execute("block.create", new BlockCreateArgs("un")).Should().BeTrue();
        ui.Questions.Should().Be(1);
        vm.BlockStore.Load("Un").Value!.Fragment.Items.Should().HaveCount(1, "refus de remplacer");
        vm.Registry.Execute("block.create", new BlockCreateArgs("UN", Overwrite: true));
        ui.Questions.Should().Be(1);
        vm.BlockStore.Load("Un").Value!.Fragment.Items.Should().HaveCount(2);
        vm.Registry.Execute("block.create", new BlockCreateArgs(new string('x', 65)));
        ui.Messages.Should().Contain(m => m.StartsWith("warn:"));
        vm.BlockStore.List().Should().ContainSingle();
    }

    [Fact]
    public void Create_needs_a_selection()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.CanExecute("block.create").Should().BeFalse();
    }

    [Fact]
    public void Insert_uses_the_paste_tool_one_click_one_undo_step_named_after_the_block()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (t, w) = Draw(vm);
        var f = vm.ActiveFolio!;
        f.Selection.Set(new[] { t.Id, w.Id });
        vm.Registry.Execute("block.create", new BlockCreateArgs("Repère"));
        int steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("block.insert", new BlockInsertArgs("repère")).Should().BeTrue();
        f.Tool.Should().BeOfType<PasteTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        f.PointerMove(new Point2(100, 100), System.Windows.Input.ModifierKeys.None);
        f.PointerDown(new Point2(100, 100), System.Windows.Input.ModifierKeys.None);

        f.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps + 1);
        vm.Doc.UndoName.Should().Be("Insérer le bloc « Repère »");
        vm.Doc.All<TextItem>().Should().HaveCount(2);
        vm.Doc.All<Wire>().Where(x => x.Id != w.Id).Should().ContainSingle().Which.Number.Should().BeNull();
    }

    [Fact]
    public void Insert_of_an_unknown_block_warns_and_changes_nothing_and_without_name_opens_the_window()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var opened = new List<bool>();
        vm.BlockWindowOpener = (_, insert) => opened.Add(insert);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("block.insert", new BlockInsertArgs("absent"));
        ui.Messages.Should().ContainSingle().Which.Should().StartWith("warn:");
        vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        vm.Registry.Execute("block.insert");
        vm.Registry.Execute("block.library");
        opened.Should().Equal(true, false);
    }

    [Fact]
    public void Library_renames_deletes_imports_and_exports_with_refusals_as_warnings()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var (t, _) = Draw(vm);
        vm.ActiveFolio!.Selection.Set(new[] { t.Id });
        vm.Registry.Execute("block.create", new BlockCreateArgs("A"));
        vm.Registry.Execute("block.create", new BlockCreateArgs("B"));

        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Rename, "A", "B"));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Rename, "A", "C"));
        vm.BlockStore.List().Select(e => e.Header.Name).Should().Equal("B", "C");

        var path = Path.Combine(rig.Root, "export.vblock");
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Export, "C", path));
        File.Exists(path).Should().BeTrue();
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Delete, "C", Confirmed: true));
        vm.BlockStore.List().Select(e => e.Header.Name).Should().Equal("B");
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Import, "", path));
        vm.BlockStore.List().Select(e => e.Header.Name).Should().Equal("B", "C");

        ui.YesNo = false;
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Delete, "C"));
        vm.BlockStore.List().Should().HaveCount(2, "suppression non confirmée");

        File.WriteAllText(path, "pas un bloc");
        int warns = ui.Messages.Count(m => m.StartsWith("warn:"));
        vm.Registry.Execute("block.library", new BlockLibraryArgs(BlockLibraryAction.Import, "", path));
        ui.Messages.Count(m => m.StartsWith("warn:")).Should().Be(warns + 1);
        vm.BlockStore.List().Should().HaveCount(2);
    }

    [Fact]
    public void Preview_renders_a_png_of_the_block_with_the_skia_engine()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (t, w) = Draw(vm);
        vm.ActiveFolio!.Selection.Set(new[] { t.Id, w.Id });
        var block = vm.BlockSvc.Create(vm.ActiveFolio.FolioId, vm.ActiveFolio.Selection.Ids.ToList(), new BlockHeader("p", "", "", DateTimeOffset.UtcNow)).Value!;

        var png = BlockPreview.RenderPng(block, vm.Catalog, 320, 200);

        png.Take(8).Should().Equal(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A);
        BlockPreview.RenderPng(block, vm.Catalog, 320, 200).Should().Equal(png, "déterministe");
        var blank = BlockPreview.RenderPng(block with { Fragment = block.Fragment with { Items = ValueList<FolioEntity>.Empty } }, vm.Catalog, 320, 200);
        blank.Should().NotEqual(png);
        vm.Doc.All<TextItem>().Should().ContainSingle("le projet courant n'est pas modifié par l'aperçu");
    }
}
