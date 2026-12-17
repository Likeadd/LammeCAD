using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Connectivité V6 : insertion par article (symbole maître + repères de bornes), contrôle et application des repères.</summary>
public class ConnectivityUiTests
{
    private const string Coil = "t.coil";

    private static InMemorySymbolCatalog Symbols() => new(ElectricalScene.Catalog().All.Append(new SymbolDefinition
    {
        Key = Coil, Name = Coil, Role = SymbolRole.Coil, FunctionLetter = "K",
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
    }));

    private static MainViewModel Scene(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(Symbols());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        vm.ArticleCatalog!.Upsert(new Article
        {
            Reference = "BT-2", Designation = "Borne fictive",
            Channels = ValueList.Of(new ArticleChannel("coil", Coil, Pins: ValueList.Of("A", "B"), Master: true)),
        });
        return vm;
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "article.insert", "article.pins.check", "article.pins.apply" })
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Pins_survive_the_article_database_round_trip()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var a = vm.ArticleCatalog!.Find("BT-2")!;
        a.Channels[0].Pins.Should().Equal("A", "B");
        a.Channels[0].Master.Should().BeTrue();
    }

    [Fact]
    public void Insert_by_article_places_the_master_symbol_with_the_article_and_its_pin_labels_in_one_step()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        vm.Registry.Execute("article.insert", new ArticleInsertArgs("BT-2")).Should().BeTrue();
        var tool = vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>().Subject;
        tool.SymbolKey.Should().Be(Coil);
        int steps = vm.Doc.UndoHistory.Count;
        tool.PointerDown(new PointerInfo(new Point2(100, 100)));
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "pose, article et repères : une seule étape");
        var s = vm.Doc.All<SymbolInstance>().Single();
        ProjectArticleRefs.Read(s).Should().Be("BT-2");
        var def = Symbols().Find(Coil)!;
        def.ConnectionPoints.Select(cp => PinLabelOverrides.LabelOf(def, s, cp.Id)).Should().Equal("A", "B");
        vm.ArticleSvc.CheckPins().Should().BeEmpty();
    }

    [Fact]
    public void Apply_pins_fixes_a_mismatch_in_one_step()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = Coil, Tag = "K1", Attributes = ValueMap.Empty.With(ProjectArticleRefs.Attribute, "BT-2") };
        using (var tx = vm.Doc.Begin("test")) { tx.Add(s); tx.Commit(); }
        vm.ArticleSvc.CheckPins().Should().ContainSingle();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("article.pins.apply", new List<EntityId> { s.Id }).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.ArticleSvc.CheckPins().Should().BeEmpty();
        vm.ArticleSvc.ApplyPins().Should().Be(0, "déjà à jour : aucune étape");
        vm.Doc.Undo();
        vm.ArticleSvc.CheckPins().Should().ContainSingle();
    }
}
