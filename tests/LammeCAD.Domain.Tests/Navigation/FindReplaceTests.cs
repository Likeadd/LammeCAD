using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Navigation;

/// <summary>Spec P12 § 5.3 : recherche et remplacement purs ; § 4 miroir ; § 5.1 plan de remplacement de symbole.</summary>
public class FindReplaceTests
{
    private static readonly EntityId F = EntityId.New();

    private static TextItem Txt(string s) => new() { Id = EntityId.New(), FolioId = F, Text = s };

    private static (List<Entity> All, Component K1, SymbolInstance Coil) Scene()
    {
        var info = new ProjectInfo { Id = EntityId.New() };
        var folio = new Folio { Id = F, Title = "Commande moteur" };
        var k1 = new Component { Id = EntityId.New(), Tag = "K1" };
        var coil = new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = "c", ComponentId = k1.Id, Tag = "K1", Attributes = ValueMap.Empty.With("note", "moteur 1") };
        var k2 = new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = "c", Tag = "K2" };
        var w1 = new Wire { Id = EntityId.New(), FolioId = F, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 0)), Number = "12" };
        var w2 = new Wire { Id = EntityId.New(), FolioId = F, Points = ValueList.Of(new Point2(0, 5), new Point2(5, 5)), Number = "13", NumberLocked = true };
        return (new List<Entity> { info, folio, k1, coil, k2, w1, w2, Txt("moteur 1"), Txt("Moteur 2"), Txt("pompe") }, k1, coil);
    }

    [Fact]
    public void Finds_in_every_field_with_case_and_whole_word_options()
    {
        var (all, _, _) = Scene();
        FindReplace.Find(all, new FindQuery("moteur")).Value!.Should().HaveCount(4);   // 2 textes, 1 attribut, 1 titre
        FindReplace.Find(all, new FindQuery("moteur", MatchCase: true)).Value!.Should().HaveCount(3);
        FindReplace.Find(all, new FindQuery("K", WholeWord: true)).Value!.Should().BeEmpty();
        FindReplace.Find(all, new FindQuery("K\\d", UseRegex: true, Fields: FindFields.Tags)).Value!.Should().HaveCount(2);
        FindReplace.Find(all, new FindQuery("1", Fields: FindFields.WireNumbers)).Value!.Should().HaveCount(2);
    }

    [Fact]
    public void Three_texts_and_a_tag_form_one_plan_applied_to_every_representation()
    {
        var (all, k1, coil) = Scene();
        var r = FindReplace.Plan(all, new FindQuery("moteur|K1", Fields: FindFields.Texts | FindFields.Tags, UseRegex: true), "M");
        r.IsOk.Should().BeTrue(r.Error);
        var plan = r.Value!;
        plan.Accepted.Should().Be(3);   // « moteur 1 », « Moteur 2 » (casse ignorée) et K1
        plan.Edit.Changes.Should().Contain(c => c.Entity == k1.Id && c.New == "M").And.Contain(c => c.Entity == coil.Id && c.New == "M");
        plan.IsStale(all).Should().BeFalse();
        var changed = all.Select(e => e.Id == coil.Id ? coil with { Tag = "X" } : e).ToList();
        plan.IsStale(changed).Should().BeTrue();
    }

    private static Wire W(double x0, double y0, double x1, double y1, string n, bool locked) =>
        new() { Id = EntityId.New(), FolioId = F, Points = ValueList.Of(new Point2(x0, y0), new Point2(x1, y1)), Number = n, NumberLocked = locked };

    [Fact]
    public void Locked_wire_numbers_never_end_up_on_two_potentials()
    {
        var head = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, new Folio { Id = F } };
        var one = W(0, 0, 5, 0, "1", true); var two = W(0, 10, 5, 10, "2", true); var free = W(0, 20, 5, 20, "7", false);
        var all = head.Concat(new Entity[] { one, two, free }).ToList();

        var merge = FindReplace.Plan(all, new FindQuery("[12]", Fields: FindFields.WireNumbers, UseRegex: true), "X").Value!;
        merge.Rows.Should().HaveCount(2).And.OnlyContain(r => r.Refusal != null && r.Refusal.Contains("X"));
        merge.Edit.Changes.Should().BeEmpty();

        var onto = FindReplace.Plan(all, new FindQuery("1", Fields: FindFields.WireNumbers), "7").Value!;
        onto.Rows.Single().Refusal.Should().Contain("7");
        onto.Edit.Changes.Should().BeEmpty();

        // deux fils verrouillés d'un même potentiel renommés ensemble : accepté
        var a = W(0, 0, 5, 0, "1", true); var b = W(5, 0, 5, 5, "1", true);
        var same = head.Concat(new Entity[] { a, b, free }).ToList();
        var ok = FindReplace.Plan(same, new FindQuery("1", Fields: FindFields.WireNumbers), "X").Value!;
        ok.Accepted.Should().Be(2);
        ok.Edit.Changes.Should().HaveCount(2);
    }

    [Fact]
    public void Duplicate_tag_empty_tag_and_locked_wire_numbers_are_refused_per_row()
    {
        var (all, _, _) = Scene();
        var dup = FindReplace.Plan(all, new FindQuery("K1", Fields: FindFields.Tags), "K2").Value!;
        dup.Rows.Single().Refusal.Should().Contain("K2");
        dup.Edit.IsEmpty.Should().BeTrue();
        FindReplace.Plan(all, new FindQuery("K2", Fields: FindFields.Tags), "").Value!.Rows.Single().Refusal.Should().Be("repère vide");
        var wires = FindReplace.Plan(all, new FindQuery("12", Fields: FindFields.WireNumbers), "13").Value!;
        wires.Rows.Single().Refusal.Should().Contain("verrouillé");
        var swap = FindReplace.Plan(all, new FindQuery("13", Fields: FindFields.WireNumbers), "99").Value!;
        swap.Rows.Single().Locked.Should().BeTrue();
        swap.Rows.Single().Refusal.Should().BeNull();
    }

    [Fact]
    public void Generated_content_is_refused()
    {
        var all = new List<Entity> { new Folio { Id = F }, Txt("abc") with { Layer = "gen.sld" } };
        FindReplace.Plan(all, new FindQuery("abc"), "x").Value!.Rows.Single().Refusal.Should().Be("contenu généré");
    }

    [Fact]
    public void Pathological_pattern_answers_within_a_second_and_bad_patterns_are_refused()
    {
        var all = new List<Entity> { new Folio { Id = F }, Txt(new string('a', 10_000)) };
        var sw = Stopwatch.StartNew();
        var r = FindReplace.Plan(all, new FindQuery("(a+)+$", UseRegex: true), "b");
        sw.ElapsedMilliseconds.Should().BeLessThan(1000);
        r.IsOk.Should().BeTrue(r.Error);
        FindReplace.Compile(new FindQuery(new string('a', 501))).IsOk.Should().BeFalse();
        FindReplace.Compile(new FindQuery("")).IsOk.Should().BeFalse();
        FindReplace.Compile(new FindQuery("(a)\\1", UseRegex: true)).IsOk.Should().BeFalse();   // retour arrière non pris en charge
        FindReplace.Compile(new FindQuery("(", UseRegex: true)).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Literal_replacement_does_not_expand_substitutions()
    {
        var all = new List<Entity> { new Folio { Id = F }, Txt("a.b") };
        FindReplace.Plan(all, new FindQuery("."), "$1").Value!.Rows.Single().After.Should().Be("a$1b");
        FindReplace.Plan(all, new FindQuery("(a)", UseRegex: true), "<$1>").Value!.Rows.Single().After.Should().Be("<a>.b");
    }

    [Fact]
    public void Mirror_twice_is_identity_and_mirror_conjugates_symbol_rotation()
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = "k", Position = new Point2(15, 20), Rotation = Rotation90.R90 };
        var m = (SymbolInstance)s.MirrorAcross(10);
        m.Position.Should().Be(new Point2(5, 20));
        m.Mirror.Should().BeTrue();
        m.Rotation.Should().Be(Rotation90.R270);
        var local = new Point2(1, 0);
        var world = s.Transform.Apply(local);
        m.Transform.Apply(local).Should().Be(new Point2(20 - world.X, world.Y));
        m.MirrorAcross(10).Should().Be(s);
        var arc = new GraphicShape { Id = EntityId.New(), FolioId = F, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(20, 0)), Radius = 5, StartAngle = 30, SweepAngle = 90 };
        var ma = (GraphicShape)arc.MirrorAcross(10);
        (ma.StartAngle, ma.SweepAngle).Should().Be((150d, -90d));
        ma.MirrorAcross(10).Should().Be(arc);
        var t = new TextItem { Id = EntityId.New(), FolioId = F, Position = new Point2(12, 3), Angle = 90, Text = "A" };
        ((TextItem)t.MirrorAcross(10)).Should().Be(t with { Position = new Point2(8, 3) });
    }

    [Fact]
    public void Symbol_replace_plan_keeps_identity_refuses_missing_connected_pins_and_role_family_change()
    {
        static ConnectionPoint Cp(string id, double x, double y) => new() { Id = id, Position = new Point2(x, y) };
        var cat = new InMemorySymbolCatalog(new[]
        {
            new SymbolDefinition { Key = "no", Role = SymbolRole.ContactNo, ConnectionPoints = ValueList.Of(Cp("1", 0, -10), Cp("2", 0, 10)) },
            new SymbolDefinition { Key = "nc", Role = SymbolRole.ContactNc, ConnectionPoints = ValueList.Of(Cp("1", 0, -10), Cp("2", 0, 15)) },
            new SymbolDefinition { Key = "x", Role = SymbolRole.ContactNo, ConnectionPoints = ValueList.Of(Cp("1", 0, -10)) },
            new SymbolDefinition { Key = "t", Role = SymbolRole.Terminal, ConnectionPoints = ValueList.Of(Cp("1", 0, -10), Cp("2", 0, 10)) },
        });
        var comp = new Component { Id = EntityId.New(), Tag = "K1" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = F, SymbolKey = "no", Position = new Point2(50, 50), ComponentId = comp.Id, Tag = "K1" };
        var w = new Wire { Id = EntityId.New(), FolioId = F, Points = ValueList.Of(new Point2(50, 60), new Point2(50, 80)) };
        var all = new List<Entity> { new Folio { Id = F }, comp, s, w };

        var ok = SymbolReplace.Plan(all, cat, new[] { s.Id }, "nc", false).Items.Single();
        ok.Refusal.Should().BeNull();
        ok.After.Should().Be(s with { SymbolKey = "nc" });
        ok.Moves.Should().Equal(new PinMove("2", new Point2(50, 60), new Point2(50, 65)));

        var missing = SymbolReplace.Plan(all, cat, new[] { s.Id }, "x", false).Items.Single();
        missing.Refusal.Should().Contain("2");
        missing.MissingPins.Should().Equal("2");
        SymbolReplace.Plan(all, cat, new[] { s.Id }, "x", true).Items.Single().Refusal.Should().BeNull();

        SymbolReplace.Plan(all, cat, new[] { s.Id }, "t", false).Items.Single().Refusal.Should().Contain("famille");
        SymbolReplace.Plan(all, cat, new[] { s.Id }, "zz", false).Items.Single().Refusal.Should().Contain("inconnu");
        SymbolReplace.Plan(all, cat, new[] { s.Id }, "no", false).Items.Single().Refusal.Should().Be("même symbole");
        SymbolReplace.Plan(all, cat, new[] { w.Id }, "nc", false).Items.Single().Refusal.Should().Be("pas un symbole");
        SymbolReplace.Occurrences(all, "no").Should().Equal(s.Id);
    }
}
