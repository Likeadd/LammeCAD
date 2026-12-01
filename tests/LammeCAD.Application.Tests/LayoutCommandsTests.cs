using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Layout;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;
using Random = System.Random;

namespace LammeCAD.Application.Tests;

/// <summary>T7 [CRITIQUE] : commandes d'implantation (une transaction chacune, undo exact), service en cache et liste « À placer ».</summary>
public class LayoutCommandsTests
{
    // ---------- armoire ----------

    [Fact]
    public void PlaceEnclosure_creates_the_enclosure_and_two_views_in_one_undo_step_at_the_smallest_fitting_scale()
    {
        var env = new LayoutEnv(false);
        var (enc, front, plate) = env.Cmd.PlaceEnclosure(Cabinet(), env.Folio.Id);
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Doc.UndoName.Should().Be("Placer une armoire");
        front.Face.Should().Be(LayoutFace.Front);
        plate.Face.Should().Be(LayoutFace.MountingPlate);
        front.ScaleDenominator.Should().Be(5, "A3 : 600 × 800 mm ne tient qu'à partir de 1:5");
        plate.ScaleDenominator.Should().Be(5);
        plate.Origin.X.Should().BeGreaterThan(front.Origin.X + (600 / 5.0), "côte à côte");
        plate.Origin.Y.Should().Be(front.Origin.Y);
        env.Doc.All<LayoutView>().Should().HaveCount(2).And.OnlyContain(v => v.EnclosureId == enc.Id && v.FolioId == env.Folio.Id);
        env.Doc.Undo();
        env.Doc.Count.Should().Be(2);
    }

    [Fact]
    public void Chosen_scale_makes_both_faces_fit_inside_the_frame()
    {
        var folio = new Folio { Id = Id(1), Kind = FolioKind.Layout };
        var inner = FolioFrame.Of(folio).Inner;
        foreach (var (w, h) in new[] { (300.0, 300.0), (600.0, 800.0), (1000.0, 2000.0), (2000.0, 600.0) })
        {
            var e = Cabinet() with { Width = w, Height = h, Depth = 250, PlateWidth = w, PlateHeight = h };
            var n = LayoutCommands.ChooseScale(folio, e);
            if (n is not { } scale) continue;
            (2 * w / scale).Should().BeLessThan(inner.Width - 32);
            (h / scale).Should().BeLessThan(inner.Height - 44);
            foreach (var smaller in LayoutCommands.Scales.Where(s => s < scale))
                (((2 * w) / smaller) > inner.Width - 32 || (h / smaller) > inner.Height - 44).Should().BeTrue($"1:{smaller} ne tient pas pour {w} × {h}");
        }
    }

    [Fact]
    public void PlaceEnclosure_refuses_a_non_layout_folio_an_invalid_template_and_an_enclosure_too_big_for_any_scale()
    {
        var env = new LayoutEnv(false);
        env.Add(new Folio { Id = Id(910), Number = 2, Name = "Schéma", Kind = FolioKind.Multiwire });
        FluentActions.Invoking(() => env.Cmd.PlaceEnclosure(Cabinet(), Id(910))).Should().Throw<InvalidOperationException>().WithMessage("*pas un folio d'implantation*");
        FluentActions.Invoking(() => env.Cmd.PlaceEnclosure(Cabinet(), Id(999))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.PlaceEnclosure(Cabinet() with { Width = -1 }, env.Folio.Id)).Should().Throw<ArgumentException>();
        var huge = Cabinet() with { Width = 100_000, Height = 100_000, Depth = 100_000, PlateWidth = 100_000, PlateHeight = 100_000 };
        FluentActions.Invoking(() => env.Cmd.PlaceEnclosure(huge, env.Folio.Id)).Should().Throw<InvalidOperationException>().WithMessage("*aucune échelle*");
        env.Doc.All<Enclosure>().Should().BeEmpty();
        env.Doc.UndoHistory.Should().HaveCount(1, "seul l'ajout du folio de schéma");
    }

    [Fact]
    public void AddLayoutFolio_creates_a_layout_folio_with_the_next_number()
    {
        var env = new LayoutEnv(false);
        var f = env.Cmd.AddLayoutFolio("Armoire A");
        f.Kind.Should().Be(FolioKind.Layout);
        f.Number.Should().Be(2);
        env.Doc.UndoHistory.Should().HaveCount(1);
    }

    [Fact]
    public void EditEnclosure_updates_validates_and_is_one_step()
    {
        var env = new LayoutEnv();
        env.Cmd.EditEnclosure(env.Enc with { Location = "CAB9", Rules = new LayoutRules(2, 3) });
        env.Get<Enclosure>(env.Enc.Id).Location.Should().Be("CAB9");
        env.Doc.UndoHistory.Should().HaveCount(1);
        FluentActions.Invoking(() => env.Cmd.EditEnclosure(env.Enc with { PlateWidth = 9999 })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.EditEnclosure(Cabinet(77))).Should().Throw<InvalidOperationException>();
        env.Doc.UndoHistory.Should().HaveCount(1);
    }

    [Fact]
    public void DeleteEnclosure_cascades_and_undo_restores_exactly()
    {
        var env = new LayoutEnv();
        env.Add(View(500, env.Enc, env.Folio.Id));
        var before = env.Snapshot();
        env.Cmd.DeleteEnclosure(env.Enc.Id);
        env.Doc.All<LayoutItem>().Should().BeEmpty();
        env.Doc.All<LayoutView>().Should().BeEmpty();
        env.Doc.All<Enclosure>().Should().BeEmpty();
        env.Doc.Undo();
        env.Snapshot().Should().Equal(before);
    }

    // ---------- éléments ----------

    [Fact]
    public void PlaceItem_adds_a_weak_link_to_the_target_and_validates_it()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        var c = Comp(1, "K1", Contactor);
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        env.Add(enc, c, strip);
        var item = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c.Id, new Point2(100, 100));
        item.Target.Should().Be(c.Id);
        item.ArticleRef.Should().BeNull("rien n'est recopié");
        item.Size.Should().BeNull();
        env.Doc.UndoName.Should().Be("Placer un appareil");
        FluentActions.Invoking(() => env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, strip.Id, new Point2(0, 0))).Should().Throw<InvalidOperationException>().WithMessage("*ne peut pas être placé*");
        FluentActions.Invoking(() => env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, Id(404), new Point2(0, 0))).Should().Throw<InvalidOperationException>().WithMessage("*introuvable*");
        FluentActions.Invoking(() => env.Cmd.PlaceItem(Id(77), LayoutFace.Front, LayoutItemKind.Device, c.Id, new Point2(0, 0))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Rail, c.Id, new Point2(0, 0))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, c.Id, new Point2(double.NaN, 0))).Should().Throw<ArgumentException>();
        env.Doc.UndoHistory.Should().HaveCount(2);
    }

    [Fact]
    public void PlaceItem_on_a_rail_requires_the_same_enclosure_and_face()
    {
        var env = new LayoutEnv();
        var c = Comp(50, "K50", Contactor);
        env.Add(c);
        var ok = env.Cmd.PlaceItem(env.Enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c.Id, new Point2(300, 105), mountedOn: env.Rail.Id);
        ok.MountedOn.Should().Be(env.Rail.Id);
        FluentActions.Invoking(() => env.Cmd.PlaceItem(env.Enc.Id, LayoutFace.Front, LayoutItemKind.Device, c.Id, new Point2(0, 0), mountedOn: env.Rail.Id)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.PlaceItem(env.Enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c.Id, new Point2(0, 0), mountedOn: Id(11))).Should().Throw<InvalidOperationException>("Id(11) n'est pas un rail");
    }

    [Fact]
    public void AddRail_Duct_Accessory_take_their_dimensions_from_the_caller()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        env.Add(enc);
        var rail = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(25, 100), new Dimensions(500, 35, 7.5), "DEMO-RAIL-TS35", "Rail 1");
        var duct = env.Cmd.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(25, 200), new Dimensions(500, 40, 60), DemoDuct());
        var acc = env.Cmd.AddAccessory(enc.Id, LayoutFace.Front, new Point2(25, 200), new Dimensions(20, 20, 10), null, "Voyant");
        (rail.Kind, duct.Kind, acc.Kind).Should().Be((LayoutItemKind.Rail, LayoutItemKind.Duct, LayoutItemKind.Accessory));
        rail.Size.Should().Be(new Dimensions(500, 35, 7.5));
        rail.ArticleRef.Should().Be("DEMO-RAIL-TS35");
        acc.ArticleRef.Should().BeNull();
        FluentActions.Invoking(() => env.Cmd.AddRail(enc.Id, LayoutFace.Front, new Point2(0, 0), new Dimensions(0, 35, 7.5))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.AddRail(enc.Id, LayoutFace.Front, new Point2(0, 0), null!)).Should().Throw<ArgumentNullException>();
        env.Doc.UndoHistory.Should().HaveCount(4);
    }

    private static string DemoDuct() => Duct;

    [Fact]
    public void Moving_a_rail_drags_its_devices_in_one_undo_step()
    {
        var env = new LayoutEnv();
        var before = env.Snapshot();
        int n = env.Cmd.Move(new[] { env.Rail.Id }, new Vector2(30, 50));
        n.Should().Be(4, "le rail, Q6, Q7 et Q8 posés dessus");
        env.Get<LayoutItem>(env.Rail.Id).Position.Should().Be(new Point2(55, 150));
        env.Get<LayoutItem>(Id(16)).Position.Should().Be(new Point2(130, 155));
        env.Get<LayoutItem>(Id(11)).Position.Should().Be(new Point2(512, 300), "Q1 n'est pas sur le rail");
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Doc.UndoName.Should().Be("Déplacer");
        env.Doc.Undo();
        env.Snapshot().Should().Equal(before);
    }

    [Fact]
    public void Moving_the_rail_and_a_device_together_moves_the_device_once()
    {
        var env = new LayoutEnv();
        env.Cmd.Move(new[] { env.Rail.Id, Id(16) }, new Vector2(10, 0));
        env.Get<LayoutItem>(Id(16)).Position.Should().Be(new Point2(110, 105));
    }

    [Fact]
    public void Move_with_reattach_keeps_replaces_or_clears_the_rail()
    {
        var env = new LayoutEnv();
        var r2 = RailItem(150, env.Enc, 25, 300, 500);
        var c = Comp(60, "K60", Contactor);
        var dev = Item(160, env.Enc, LayoutItemKind.Device, c.Id, 100, 305, new Dimensions(40, 20, 30), env.Rail.Id) with { Position = new Point2(100, 105) };
        env.Add(r2, c, dev);
        // toujours sur son rail : conservé
        env.Cmd.Move(new[] { dev.Id }, new Vector2(50, 5), reattach: true);
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().Be(env.Rail.Id);
        // sous l'axe du second rail (y 300–335, axe 317,5) : remplacé
        env.Cmd.Move(new[] { dev.Id }, new Vector2(0, 205), reattach: true);
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().Be(r2.Id);
        // hors de tout rail : remis à nul
        env.Cmd.Move(new[] { dev.Id }, new Vector2(0, 150), reattach: true);
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().BeNull();
        env.Doc.UndoHistory.Should().HaveCount(4);
        // sans reattach, le lien n'est jamais modifié
        env.Cmd.Mount(dev.Id, env.Rail.Id);
        env.Cmd.Move(new[] { dev.Id }, new Vector2(0, 1));
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().Be(env.Rail.Id);
    }

    [Fact]
    public void Move_moves_dimensions_and_refuses_nothing_to_move_or_out_of_bounds()
    {
        var env = new LayoutEnv();
        var dim = env.Cmd.AddDimension(env.Enc.Id, LayoutFace.MountingPlate, new Point2(0, 0), new Point2(100, 0));
        env.Cmd.Move(new[] { dim.Id }, new Vector2(5, 7));
        env.Get<LayoutDimension>(dim.Id).Start.Should().Be(new Point2(5, 7));
        env.Cmd.Move(new[] { Id(11) }, new Vector2(0, 0)).Should().Be(0);
        FluentActions.Invoking(() => env.Cmd.Move(new[] { Id(404) }, new Vector2(1, 1))).Should().Throw<InvalidOperationException>();
        var count = env.Doc.UndoHistory.Count;
        FluentActions.Invoking(() => env.Cmd.Move(new[] { Id(11) }, new Vector2(2e6, 0))).Should().Throw<ArgumentException>();
        env.Doc.UndoHistory.Count.Should().Be(count);
        env.Get<LayoutItem>(Id(11)).Position.Should().Be(new Point2(512, 300));
    }

    [Fact]
    public void Rotate_turns_around_the_footprint_centre_and_four_turns_restore_the_item()
    {
        var env = new LayoutEnv();
        var q = env.Get<LayoutItem>(Id(16));           // 40 × 60 en (100 ; 105)
        var r1 = env.Cmd.Rotate(q.Id);
        r1.Rotation.Should().Be(Rotation90.R90);
        (r1.Position.X, r1.Position.Y).Should().Be((90.0, 115.0));   // centre (120 ; 135) conservé, emprise 60 × 40
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Cmd.Rotate(q.Id); env.Cmd.Rotate(q.Id); var r4 = env.Cmd.Rotate(q.Id);
        r4.Rotation.Should().Be(Rotation90.R0);
        r4.Position.X.Should().BeApproximately(q.Position.X, 1e-9);
        r4.Position.Y.Should().BeApproximately(q.Position.Y, 1e-9);
        FluentActions.Invoking(() => env.Cmd.Rotate(Id(404))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Rotate_of_an_unknown_size_only_changes_the_rotation()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        var c = Comp(1, "K1", NoSize);
        env.Add(enc, c);
        var it = env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, c.Id, new Point2(50, 60));
        var r = env.Cmd.Rotate(it.Id);
        r.Rotation.Should().Be(Rotation90.R90);
        r.Position.Should().Be(new Point2(50, 60));
    }

    [Fact]
    public void Mount_and_Unmount_set_the_link_without_moving_the_item()
    {
        var env = new LayoutEnv();
        env.Cmd.Unmount(Id(11));                                                      // déjà libre : aucune étape
        env.Doc.CanUndo.Should().BeFalse();
        env.Cmd.Mount(Id(11), env.Rail.Id);
        env.Get<LayoutItem>(Id(11)).MountedOn.Should().Be(env.Rail.Id);
        env.Get<LayoutItem>(Id(11)).Position.Should().Be(new Point2(512, 300));
        env.Cmd.Unmount(Id(11));
        env.Get<LayoutItem>(Id(11)).MountedOn.Should().BeNull();
        env.Doc.UndoHistory.Should().HaveCount(2);
        FluentActions.Invoking(() => env.Cmd.Mount(env.Rail.Id, env.Rail.Id)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.Mount(Id(11), Id(12))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => env.Cmd.Mount(Id(404), env.Rail.Id)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void DeleteItems_clears_the_links_to_a_deleted_rail_in_the_same_transaction()
    {
        var env = new LayoutEnv();
        var before = env.Snapshot();
        env.Cmd.DeleteItems(new[] { env.Rail.Id, Id(11) }).Should().Be(2);
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Doc.Contains(env.Rail.Id).Should().BeFalse();
        env.Get<LayoutItem>(Id(16)).MountedOn.Should().BeNull();
        env.Get<LayoutItem>(Id(17)).MountedOn.Should().BeNull();
        env.Service.Report.Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.MissingRail, "aucun lien pendant");
        env.Doc.Undo();
        env.Snapshot().Should().Equal(before);
        FluentActions.Invoking(() => env.Cmd.DeleteItems(new[] { Id(404), env.Folio.Id })).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddDimension_validates_and_is_one_step()
    {
        var env = new LayoutEnv();
        var d = env.Cmd.AddDimension(env.Enc.Id, LayoutFace.Front, new Point2(0, 0), new Point2(600, 0), -15);
        d.Offset.Should().Be(-15);
        FluentActions.Invoking(() => env.Cmd.AddDimension(env.Enc.Id, LayoutFace.Front, new Point2(1, 1), new Point2(1, 1))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.AddDimension(Id(77), LayoutFace.Front, new Point2(0, 0), new Point2(1, 0))).Should().Throw<InvalidOperationException>();
        env.Doc.UndoHistory.Should().HaveCount(1);
    }

    [Fact]
    public void A_command_called_inside_an_outer_transaction_merges_into_it()
    {
        var env = new LayoutEnv();
        using (var tx = env.Doc.Begin("Externe"))
        {
            env.Cmd.Rotate(Id(11));
            env.Cmd.Move(new[] { Id(12) }, new Vector2(1, 1));
            tx.Commit();
        }
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Doc.UndoName.Should().Be("Externe");
    }

    // ---------- service ----------

    [Fact]
    public void Service_caches_by_document_revision_and_sees_catalog_changes_without_a_transaction()
    {
        var env = new LayoutEnv();
        var ctx1 = env.Service.Context;
        env.Service.Context.Should().BeSameAs(ctx1, "même révision");
        env.Service.Report.Issues.Should().HaveCount(6);
        env.Cmd.Rotate(Id(11));
        env.Service.Context.Should().NotBeSameAs(ctx1);
        // le catalogue change : les emprises sont recalculées, aucune donnée persistée ne bouge
        var c = Comp(70, "K70", "DEMO-X");
        env.Add(c);
        var it = env.Cmd.PlaceItem(env.Enc.Id, LayoutFace.Front, LayoutItemKind.Device, c.Id, new Point2(10, 10));
        var rev = env.Doc.Revision;
        env.Service.Report.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.UnknownSize && i.Subject == it.Id);
        env.Articles.Upsert(new Article { Reference = "DEMO-X", Size = new Dimensions(10, 10, 10) });
        int raised = 0;
        env.Service.Invalidated += (_, _) => raised++;
        env.Service.InvalidateCatalog();
        raised.Should().Be(1);
        env.Doc.Revision.Should().Be(rev);
        env.Service.Report.Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.UnknownSize);
        LayoutSizes.Resolve(it, env.Service.Context).Width.Should().Be(10);
    }

    [Fact]
    public void ToPlace_lists_unplaced_targets_first_then_the_other_unplaced_by_natural_tag()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet(1, "CAB1");
        var k10 = Comp(10, "K10", location: "CAB1"); var k2 = Comp(2, "K2", location: "CAB1"); var z1 = Comp(3, "Z1", location: "CAB9"); var a1 = Comp(4, "A1");
        var placed = Comp(5, "K5", location: "CAB1");
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1", Location = "+CAB1" };
        var plc = new PlcDevice { Id = Id(40), Tag = "A9" };
        env.Add(enc, k10, k2, z1, a1, placed, strip, plc);
        env.Cmd.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, placed.Id, new Point2(0, 0));
        env.Service.ToPlace.Select(p => p.Tag).Should().Equal("K2", "K10", "X1", "A1", "A9", "Z1");
        env.Service.ToPlace.Select(p => p.Kind).Should().Equal(LayoutItemKind.Device, LayoutItemKind.Device, LayoutItemKind.TerminalStrip, LayoutItemKind.Device, LayoutItemKind.Plc, LayoutItemKind.Device);
        LayoutService.Disclaimer.Should().Contain("ni vérification IEC 61439");
    }

    // ---------- propriété : annuler restaure l'égalité structurelle ----------

    [Property(MaxTest = 80)]
    public Property Every_command_is_one_undo_step_and_undo_restores_the_document(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var env = new LayoutEnv();
        var comps = new List<Component>();
        for (int i = 0; i < 4; i++) { var c = Comp(80 + i, "N" + i, i % 2 == 0 ? Contactor : null); comps.Add(c); env.Add(c); }
        var checkpoints = new List<(int Steps, List<Entity> State)>();
        var errors = new List<string>();
        for (int step = 0; step < 25; step++)
        {
            var items = env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).ToList();
            var rails = items.Where(i => i.Kind == LayoutItemKind.Rail).ToList();
            var movable = items.Where(i => !i.IsOwn).ToList();
            int before = env.Doc.UndoHistory.Count;
            var state = env.Snapshot();
            try
            {
                switch (r.Next(9))
                {
                    case 0: env.Cmd.PlaceItem(env.Enc.Id, (LayoutFace)r.Next(2), LayoutItemKind.Device, comps[r.Next(comps.Count)].Id, new Point2(r.Next(0, 500), r.Next(0, 700)), (Rotation90)(90 * r.Next(4))); break;
                    case 1: env.Cmd.Move(items.OrderBy(_ => r.Next()).Take(r.Next(1, 4)).Select(i => i.Id), new Vector2(r.Next(-30, 30), r.Next(-30, 30)), r.Next(2) == 0); break;
                    case 2: env.Cmd.Rotate(items[r.Next(items.Count)].Id); break;
                    case 3: env.Cmd.Mount(movable[r.Next(movable.Count)].Id, rails[r.Next(rails.Count)].Id); break;
                    case 4: env.Cmd.Unmount(movable[r.Next(movable.Count)].Id); break;
                    case 5: env.Cmd.DeleteItems(items.OrderBy(_ => r.Next()).Take(r.Next(1, 3)).Select(i => i.Id)); break;
                    case 6: env.Cmd.AddRail(env.Enc.Id, (LayoutFace)r.Next(2), new Point2(r.Next(0, 300), r.Next(0, 600)), new Dimensions(r.Next(50, 400), 35, 7.5)); break;
                    case 7: env.Cmd.AddDimension(env.Enc.Id, LayoutFace.Front, new Point2(0, r.Next(0, 50)), new Point2(r.Next(10, 500), r.Next(0, 50)), r.Next(-20, 20)); break;
                    default: env.Cmd.AddAccessory(env.Enc.Id, (LayoutFace)r.Next(2), new Point2(r.Next(0, 300), r.Next(0, 600)), new Dimensions(r.Next(5, 80), r.Next(5, 80), 10), null, "A"); break;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ArgumentOutOfRangeException)
            {
                if (env.Doc.UndoHistory.Count != before) errors.Add($"refus à l'étape {step} : étape d'annulation créée");
                if (!env.Snapshot().SequenceEqual(state)) errors.Add($"refus à l'étape {step} : document modifié");
                continue;
            }
            int added = env.Doc.UndoHistory.Count - before;
            if (added > 1) errors.Add($"étape {step} : {added} étapes d'annulation");
            if (added == 1)
            {
                env.Doc.Undo();
                if (!env.Snapshot().SequenceEqual(state)) errors.Add($"étape {step} : annulation inexacte");
                env.Doc.Redo();
            }
            checkpoints.Add((env.Doc.UndoHistory.Count, env.Snapshot()));
        }
        // annulation en série jusqu'à l'état de départ
        while (env.Doc.CanUndo) env.Doc.Undo();
        var (es0, _, _, _) = G2();
        if (!env.Snapshot().SequenceEqual(es0.OrderBy(e => e.Id.Value))) errors.Add("annulation en série : état initial non restauré");
        return (errors.Count == 0).Label($"graine {graine.Item} : {string.Join(" | ", errors)}");
    }
}

/// <summary>Invariant 8 : quatre quarts de tour rendent l'élément d'origine (position et emprise).</summary>
public class LayoutRotationPropertyTests
{
    [Property(MaxTest = 100)]
    public Property Four_rotations_restore_position_and_footprint(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var env = new LayoutEnv();
        var it = env.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).ElementAt(r.Next(env.Doc.All<LayoutItem>().Count()));
        using (var tx = env.Doc.Begin("position")) { tx.Update(it with { Position = new Point2(r.Next(-500, 500) + r.NextDouble(), r.Next(-500, 500) + r.NextDouble()) }); tx.Commit(); }
        var start = env.Get<LayoutItem>(it.Id);
        var size = LayoutSizes.Resolve(start, env.Service.Context);
        for (int i = 0; i < 4; i++) env.Cmd.Rotate(it.Id);
        var end = env.Get<LayoutItem>(it.Id);
        var a = LayoutSizes.Footprint(start, size);
        var b = LayoutSizes.Footprint(end, size);
        bool ok = end.Rotation == start.Rotation && Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6 && Math.Abs(a.Width - b.Width) < 1e-9 && Math.Abs(a.Height - b.Height) < 1e-9;
        return ok.Label($"graine {graine.Item}");
    }
}
