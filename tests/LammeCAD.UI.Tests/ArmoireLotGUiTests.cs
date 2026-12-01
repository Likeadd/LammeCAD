using System.Text;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>Lot G : commande « Position d'une porte » et ouverture par double-clic des .vlib et .vtb (arguments de démarrage).</summary>
public class ArmoireLotGUiTests
{
    // ---------- position de porte ----------

    private static MainViewModel LayoutVm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Doors = 2 })).Should().BeTrue();
        return vm;
    }

    [Fact]
    public void The_door_position_command_has_a_title_in_both_languages_and_a_button()
    {
        using var rig = new Rig();
        LayoutVm(rig).Registry.Find("layout.door.position").Should().NotBeNull();
        Text.Has("cmd.layout.door.position", Text.English).Should().BeTrue();
        Text.Has("cmd.layout.door.position", Text.French).Should().BeTrue();
        Text.Has("cab.btn.doorpos", Text.English).Should().BeTrue();
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src/LammeCAD.UI/LayoutWindow.cs"))) dir = dir.Parent;
        File.ReadAllText(Path.Combine(dir!.FullName, "src/LammeCAD.UI/LayoutWindow.cs")).Should().Contain("\"layout.door.position\"");
    }

    [Fact]
    public void The_door_position_command_writes_one_undo_step_and_refuses_a_door_outside_the_enclosure()
    {
        using var rig = new Rig();
        var vm = LayoutVm(rig);
        var enc = vm.Doc.All<Enclosure>().Single();
        vm.Registry.Execute("layout.door.size", new DoorSizeArgs(enc.Id, 2, 300, 800)).Should().BeTrue();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.door.position", new DoorPositionArgs(enc.Id, 2, 300, 0)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<Enclosure>(enc.Id)!.DoorPosition(2).Should().Be(new Point2(300, 0));
        vm.Registry.Execute("layout.door.position", new DoorPositionArgs(enc.Id, 2, 400, 0));   // sort de l'armoire : refus journalisé par Guard
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<Enclosure>(enc.Id)!.DoorPosition(2).Should().Be(new Point2(300, 0));
    }

    // ---------- ouverture par double-clic ----------

    [Fact]
    public void The_startup_argument_accepts_projects_article_databases_and_title_blocks()
    {
        MainViewModel.StartupFileOf(new[] { "--x", @"C:\a\b.VLIB" }).Should().Be(@"C:\a\b.VLIB");
        MainViewModel.StartupFileOf(new[] { "c.vtb", "d.vcad" }).Should().Be("c.vtb");
        MainViewModel.StartupFileOf(new[] { "e.dxf" }).Should().BeNull();
        MainViewModel.StartupFileOf(Array.Empty<string>()).Should().BeNull();
    }

    [Fact]
    public void Double_clicking_an_article_database_opens_it_like_the_catalog_open_command()
    {
        using var rig = new Rig();
        var path = Path.Combine(rig.Root, "mes-articles.vlib");
        SqliteArticleCatalog.Create(path, "EUR");
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Startup(path);
        vm.ArticleCatalogPath.Should().Be(path);
        ui.Messages.Should().NotContain(m => m.StartsWith("warn:", StringComparison.Ordinal));
        vm.Folios.Should().HaveCount(1, "le projet vierge reste ouvert");
    }

    [Theory]
    [InlineData("faux.vlib", true)]
    [InlineData("absent.vlib", false)]
    public void An_invalid_article_database_gives_a_clear_message(string name, bool exists)
    {
        using var rig = new Rig();
        var path = Path.Combine(rig.Root, name);
        if (exists) File.WriteAllBytes(path, Encoding.UTF8.GetBytes("ceci n'est pas une base SQLite"));
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Startup(path);
        vm.ArticleCatalog.Should().BeNull();
        ui.Messages.Should().Contain(m => m.StartsWith("warn: ", StringComparison.Ordinal) && m.Contains(Text.Format("shell.open.vlib", name, "").TrimEnd()));
    }

    private static TitleBlockTemplate Custom() => new("perso", 100, 20, 10, 10,
        ValueList.Of(new Rect2(0, 10, 100, 0)),
        ValueList.Of(new TitleBlockCell(new Rect2(2, 8, 0, 0), "Lieu : ", "var.Lieu", 3, false, TextAnchor.BottomLeft, 20)));

    [Fact]
    public void Double_clicking_a_title_block_imports_it_like_the_import_command()
    {
        using var rig = new Rig();
        var path = Path.Combine(rig.Root, "perso.vtb");
        File.WriteAllBytes(path, TitleBlocks.Encode(Custom()));
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Startup(path);
        vm.PrintSvc.Definitions.Should().ContainSingle(d => d.Template.Id == "perso");
        ui.Messages.Should().NotContain(m => m.StartsWith("warn:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"format\":\"autre\"}")]
    [InlineData("pas du JSON")]
    public void An_invalid_title_block_gives_a_clear_message_and_imports_nothing(string content)
    {
        using var rig = new Rig();
        var path = Path.Combine(rig.Root, "casse.vtb");
        File.WriteAllText(path, content);
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        int before = vm.Doc.UndoHistory.Count;
        vm.Startup(path);
        vm.PrintSvc.Definitions.Should().BeEmpty();
        vm.Doc.UndoHistory.Count.Should().Be(before);
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn: ", StringComparison.Ordinal) && m.Contains("casse.vtb"));
    }
}
