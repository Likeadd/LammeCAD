using FluentAssertions;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Non-régression de la revue P8 (docs/reviews/review-p8-layout.md) : M1, M2, M4, m2, m6.</summary>
public class LayoutReviewFixesTests
{
    // ---------- M1 : un geste = un déplacement ----------

    [Fact]
    public void M1_window_selection_of_a_view_and_its_items_moves_the_view_only()
    {
        var env = new LayoutEnv();
        var view = LammeCAD.TestSupport.LayoutKit.View(500, env.Enc, env.Folio.Id, LayoutFace.MountingPlate, 5, 20, 20);
        env.Add(view);
        var index = new SceneIndex(env.Doc, SymbolCatalog()) { Layout = env.Service };
        var selection = new Selection();
        selection.Attach(env.Doc);
        var ctx = new ToolContext(env.Doc, selection, index, new Snapper(env.Doc, index), env.Folio.Id) { Zoom = 3, Layout = env.Cmd };
        var tool = new SelectTool(ctx);

        tool.PointerDown(new PointerInfo(new Point2(10, 10), false));
        tool.PointerMove(new PointerInfo(new Point2(100, 100), false));
        tool.PointerUp(new PointerInfo(new Point2(200, 200), false));
        selection.Ids.Should().Contain(new[] { view.Id, Id(11), Id(100) }, "fenêtre englobant la vue et ses éléments");

        var itemsBefore = env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).ToList();
        int baseline = env.Doc.UndoHistory.Count;
        var q1 = new Point2(20 + (537 / 5.0), 20 + (325 / 5.0));
        tool.PointerDown(new PointerInfo(q1, false));
        tool.PointerMove(new PointerInfo(new Point2(q1.X + 5, q1.Y), false));
        tool.PointerMove(new PointerInfo(new Point2(q1.X + 10, q1.Y), false));
        tool.Preview.Should().HaveCount(selection.Ids.Count(i => env.Doc.Get(i) is not LayoutItem), "aucun aperçu en double pour les éléments de la vue déplacée");
        tool.PointerUp(new PointerInfo(new Point2(q1.X + 10, q1.Y), false));

        env.Get<LayoutView>(view.Id).Origin.Should().Be(new Point2(30, 20), "un geste de +10 mm papier");
        env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).Should().Equal(itemsBefore, "les mm de face ne changent pas");
        env.Doc.UndoHistory.Should().HaveCount(baseline + 1);
        env.Doc.Undo();
        env.Get<LayoutView>(view.Id).Origin.Should().Be(new Point2(20, 20));
    }

    // ---------- M2 : identité stable d'un équipement sans composant ----------

    private static (LayoutEnv Env, Enclosure Enc, LayoutItem Item) K1Env()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        var sch = new Folio { Id = Id(910), Number = 2, Name = "Schéma", Kind = FolioKind.Multiwire };
        var s1 = new SymbolInstance { Id = Id(0x32), FolioId = sch.Id, SymbolKey = "k.coil", Tag = "K1", Position = new Point2(10, 10) };
        var s2 = new SymbolInstance { Id = Id(0x3C), FolioId = sch.Id, SymbolKey = "k.coil", Tag = "K1", Position = new Point2(60, 10) };
        env.Add(sch, enc, s1, s2);
        env.Service.ToPlace.Should().ContainSingle(p => p.Tag == "K1").Which.Target.Should().Be(Id(0x32), "l'ancien Id du plus petit symbole");
        int baseline = env.Doc.UndoHistory.Count;
        var item = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, Id(0x32), new Point2(100, 100), size: new Dimensions(45, 80, 75));
        env.Doc.UndoHistory.Should().HaveCount(baseline + 1, "composant, rattachement et élément : une seule étape d'annulation");
        return (env, enc, item);
    }

    [Fact]
    public void M2_placing_an_implicit_device_targets_a_new_component_attached_to_all_its_symbols()
    {
        var (env, _, item) = K1Env();
        var comp = env.Doc.Get<Component>(item.Target!.Value)!;
        comp.Tag.Should().Be("K1");
        env.Get<SymbolInstance>(Id(0x32)).ComponentId.Should().Be(comp.Id);
        env.Get<SymbolInstance>(Id(0x3C)).ComponentId.Should().Be(comp.Id);
        env.Service.Context.Target(item).DeviceId.Should().Be(comp.Id);
        env.Service.Report.Issues.Should().BeEmpty();
        env.Service.ToPlace.Should().BeEmpty();
        env.Doc.Undo();
        env.Doc.All<Component>().Should().BeEmpty();
        env.Get<SymbolInstance>(Id(0x32)).ComponentId.Should().BeNull();
    }

    [Fact]
    public void M2_deleting_the_smallest_symbol_keeps_the_placement_valid()
    {
        var (env, _, item) = K1Env();
        using (var tx = env.Doc.Begin("Supprimer le symbole")) { tx.Remove(Id(0x32)); tx.Commit(); }
        env.Service.Report.Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.MissingTarget || i.Kind == LayoutIssueKind.InvalidTarget || i.Kind == LayoutIssueKind.Unplaced);
        env.Service.Context.Target(item).Valid.Should().BeTrue();
        env.Service.Context.Target(item).Tag.Should().Be("K1");
        env.Service.ToPlace.Should().BeEmpty("K1 n'est pas redevenu « à placer »");
    }

    [Fact]
    public void M2_renaming_the_smallest_symbol_does_not_change_the_identity_of_the_placed_item()
    {
        var (env, _, item) = K1Env();
        using (var tx = env.Doc.Begin("Renommer")) { tx.Update(env.Get<SymbolInstance>(Id(0x32)) with { Tag = "K9" }); tx.Commit(); }
        env.Service.Context.Target(item).Tag.Should().Be("K1", "l'élément placé représente toujours K1, pas K9");
        env.Service.Report.Issues.Should().BeEmpty();
        env.Service.ToPlace.Should().BeEmpty();
    }

    // ---------- M4 : recréer la vue d'une armoire orpheline ----------

    [Fact]
    public void M4_AddView_recreates_the_views_of_an_orphan_enclosure_without_touching_its_items()
    {
        var env = new LayoutEnv(false);
        var (enc, front, plate) = env.Cmd.PlaceEnclosure(Cabinet(), env.Folio.Id);
        env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(25, 100), new Dimensions(500, 35, 7.5), label: "R1");
        var hitsBefore = LayoutProjector.Project(plate, env.Service.Context).Hits.Where(h => h.Source != plate.Id).Select(h => (h.Source, h.PaperBounds)).ToList();
        var itemsBefore = env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).ToList();

        using (var tx = env.Doc.Begin("Tout supprimer")) { tx.RemoveCascade(env.Folio.Id); tx.Commit(); }
        env.Doc.All<LayoutView>().Should().BeEmpty();
        env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).Should().Equal(itemsBefore, "l'armoire reste dans le projet");

        var folio2 = env.Cmd.AddLayoutFolio();
        int baseline = env.Doc.UndoHistory.Count;
        var again = env.Cmd.AddView(enc.Id, LayoutFace.MountingPlate, folio2.Id, plate.Origin, plate.ScaleDenominator);
        env.Doc.UndoHistory.Should().HaveCount(baseline + 1);
        again.FolioId.Should().Be(folio2.Id);
        env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).Should().Equal(itemsBefore);
        LayoutProjector.Project(again, env.Service.Context).Hits.Where(h => h.Source != again.Id).Select(h => (h.Source, h.PaperBounds)).Should().Equal(hitsBefore, "même projection");
        env.Cmd.AddView(enc.Id, LayoutFace.Front, folio2.Id).ScaleDenominator.Should().BePositive("échelle choisie pour la face seule");
        front.Face.Should().Be(LayoutFace.Front);
    }

    [Fact]
    public void M4_AddView_refuses_a_non_layout_folio_an_unknown_enclosure_and_a_bad_scale_without_writing()
    {
        var env = new LayoutEnv(false);
        var (enc, _, _) = env.Cmd.PlaceEnclosure(Cabinet(), env.Folio.Id);
        env.Add(new Folio { Id = Id(910), Number = 2, Kind = FolioKind.Multiwire });
        int count = env.Doc.Count, history = env.Doc.UndoHistory.Count;
        FluentActions.Invoking(() => env.Cmd.AddView(enc.Id, LayoutFace.Front, Id(910))).Should().Throw<InvalidOperationException>().WithMessage("*pas un folio d'implantation*");
        FluentActions.Invoking(() => env.Cmd.AddView(Id(999), LayoutFace.Front, env.Folio.Id)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.AddView(enc.Id, LayoutFace.Front, Id(999))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.AddView(enc.Id, LayoutFace.Front, env.Folio.Id, null, 3)).Should().Throw<ArgumentException>();
        env.Doc.Count.Should().Be(count);
        env.Doc.UndoHistory.Should().HaveCount(history);
    }

    // ---------- m2 : quatre quarts de tour ----------

    [Fact]
    public void M2minor_four_quarter_turns_return_the_exact_original_item()
    {
        var env = new LayoutEnv(false);
        var (enc, _, _) = env.Cmd.PlaceEnclosure(Cabinet(), env.Folio.Id);
        var acc = env.Cmd.AddAccessory(enc.Id, LayoutFace.MountingPlate, new Point2(0.1, 0.7), new Dimensions(33.3, 17.7, 10));
        for (int i = 0; i < 4; i++) env.Cmd.Rotate(acc.Id);
        env.Get<LayoutItem>(acc.Id).Should().Be(acc);
    }

    // ---------- m6 : chargement d'un fichier forgé ----------

    [Fact]
    public void M6_load_refuses_a_forged_dimension_and_a_forged_view_origin()
    {
        var env = new LayoutEnv();
        var before = env.Snapshot();
        var forgedDim = new LayoutDimension { Id = Id(700), EnclosureId = env.Enc.Id, Start = new Point2(1e308, 0), End = new Point2(-1e308, 0) };
        var forgedView = LammeCAD.TestSupport.LayoutKit.View(701, env.Enc, env.Folio.Id) with { Origin = new Point2(1e9, 0) };
        foreach (var bad in new Entity[] { forgedDim, forgedView })
            FluentActions.Invoking(() => env.Doc.Load(before.Append(bad))).Should().Throw<InvalidDataException>();
        env.Snapshot().Should().Equal(before);
    }
}
