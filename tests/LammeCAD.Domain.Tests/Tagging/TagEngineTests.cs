using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

public class TagEngineTests
{
    private static Dictionary<EntityId, string> Run(List<Entity> es, TagSettings? s = null, bool all = true) =>
        TagsAfter(TagEngine.Plan(es, Catalog, s, all), es);

    [Fact]
    public void Sequential_numbers_by_folio_then_column_then_row_per_letter()
    {
        var f1 = F(1); var f2 = F(2);
        var a = S(f2, Coil, 1); var b = S(f1, Coil, 10); var c = S(f1, Coil, 3, y: 200); var d = S(f1, Coil, 3, y: 20);
        var pb = S(f2, Push, 4); var m = S(f1, Motor, 20);
        var es = new List<Entity> { f1, f2, a, b, c, d, pb, m };
        var t = Run(es);
        (t[d.Id], t[c.Id], t[b.Id], t[a.Id], t[pb.Id], t[m.Id]).Should().Be(("K1", "K2", "K3", "K4", "S1", "M1"));
    }

    [Fact]
    public void Locked_tags_are_kept_and_skipped()
    {
        var f = F(1);
        var a = S(f, Coil, 1); var b = S(f, Coil, 2, tag: "K2", locked: true); var c = S(f, Coil, 3, tag: "K7");
        var plan = TagEngine.Plan(new List<Entity> { f, a, b, c }, Catalog);
        plan.Changes.Should().NotContain(x => x.Entity == b.Id);
        var t = TagsAfter(plan, new List<Entity> { f, a, b, c });
        (t[a.Id], t[b.Id], t[c.Id]).Should().Be(("K1", "K2", "K3"));
    }

    [Fact]
    public void Lock_on_a_single_contact_locks_the_whole_component()
    {
        var f = F(1); var k = C("K9");
        var coil = S(f, Coil, 1, component: k.Id); var no = S(f, No, 2, component: k.Id, locked: true);
        TagEngine.Plan(new List<Entity> { f, k, coil, no }, Catalog).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Rename_is_propagated_to_every_representation()
    {
        var f1 = F(1); var f3 = F(3); var k = C("KOLD");
        var coil = S(f1, Coil, 5, component: k.Id);                 // vide : affiche le repère du composant
        var no = S(f3, No, 2, tag: "K9", component: k.Id);           // incohérent : corrigé
        var free = S(f3, Nc, 3, tag: "KOLD");                        // rattaché par repère
        var es = new List<Entity> { f1, f3, k, coil, no, free };
        var plan = TagEngine.Plan(es, Catalog);
        var t = TagsAfter(plan, es);
        (t[k.Id], t[coil.Id], t[no.Id], t[free.Id]).Should().Be(("K1", "", "K1", "K1"));
        plan.Changes.Select(c => c.Entity).Should().BeEquivalentTo(new[] { k.Id, no.Id, free.Id });
    }

    [Fact]
    public void Implicit_group_by_identical_tag_is_one_device()
    {
        var f = F(1);
        var coil = S(f, Coil, 9, tag: "KA"); var no = S(f, No, 1, tag: "KA"); var other = S(f, Coil, 2);
        var es = new List<Entity> { f, coil, no, other };
        var t = Run(es);
        (t[other.Id], t[coil.Id], t[no.Id]).Should().Be(("K1", "K2", "K2")); // ancre = bobine (col. 9), pas le contact (col. 1)
    }

    [Fact]
    public void Per_folio_scheme()
    {
        var f3 = F(3); var f4 = F(4);
        var a = S(f3, Coil, 1); var b = S(f3, Coil, 2); var c = S(f4, Coil, 1);
        var t = Run(new List<Entity> { f3, f4, a, b, c, Project(("tag.scheme", "perFolio")) });
        (t[a.Id], t[b.Id], t[c.Id]).Should().Be(("K301", "K302", "K401"));
    }

    [Fact]
    public void Folio_column_scheme_suffixes_second_device_in_same_column()
    {
        var f3 = F(3);
        var a = S(f3, Coil, 5, y: 20); var b = S(f3, Coil, 5, y: 120); var c = S(f3, Coil, 12);
        var t = Run(new List<Entity> { f3, a, b, c, Project(("tag.scheme", "FOLIOCOLUMN")) });
        (t[a.Id], t[b.Id], t[c.Id]).Should().Be(("K305", "K305.2", "K312"));
    }

    [Fact]
    public void Iec81346_aspects_inherited_from_folio_overridden_by_entity_or_project_default()
    {
        var f1 = F(1); var f2 = F(2);
        var p = Project(("tag.scheme", "iec81346"), ($"tag.folio.{f1.Id}.function", "A1"), ($"tag.folio.{f1.Id}.location", "L2"), ("tag.function", "P"));
        var a = S(f1, Coil, 1); var b = S(f1, Coil, 2);
        var k = C(attrs: ValueMap.Empty.With(TagEngine.LocationAttribute, "L9"));
        var c = S(f1, Coil, 3, component: k.Id);
        var d = S(f2, Coil, 1);
        var e = S(f2, Push, 2, attrs: ValueMap.Empty.With(TagEngine.FunctionAttribute, "B7"));
        var t = Run(new List<Entity> { p, f1, f2, a, b, k, c, d, e });
        (t[a.Id], t[b.Id], t[k.Id], t[d.Id], t[e.Id]).Should().Be(("=A1+L2-K1", "=A1+L2-K2", "=A1+L9-K1", "=P-K1", "=B7-S1"));
    }

    [Fact]
    public void Ansi_prefixes_with_function_code_used_verbatim()
    {
        var f = F(1); var starter = C(function: "M");
        var a = S(f, Coil, 1); var b = S(f, Coil, 2, component: starter.Id); var c = S(f, Coil, 3); var pb = S(f, Push, 4); var mot = S(f, Motor, 5);
        var t = Run(new List<Entity> { f, starter, a, b, c, pb, mot, Project(("tag.scheme", "ansi"), ("tag.letter.S", "SS")) });
        (t[a.Id], t[starter.Id], t[c.Id], t[pb.Id], t[mot.Id]).Should().Be(("1CR", "1M", "2CR", "1SS", "1MTR"));
    }

    [Fact]
    public void Custom_template_overrides_scheme()
    {
        var f = F(2); var a = S(f, Coil, 3, y: 100);
        Run(new List<Entity> { f, a, Project(("tag.template", "{L}-{F}{R}{N:3}")) })[a.Id].Should().Be("K-2C001");
    }

    [Fact]
    public void New_only_mode_keeps_free_existing_tags_first_wins()
    {
        var f = F(1); var k1 = C("K5"); var k2 = C("K5");
        var a = S(f, Coil, 1); var b = S(f, Coil, 2, component: k1.Id); var c = S(f, Coil, 3, component: k2.Id); var d = S(f, Coil, 4, tag: "K1");
        var es = new List<Entity> { f, k1, k2, a, b, c, d };
        var t = Run(es, all: false);
        (t[a.Id], t[k1.Id], t[k2.Id], t[d.Id]).Should().Be(("K2", "K5", "K3", "K1"));
    }

    [Fact]
    public void Untaggable_devices_and_excluded_roles_are_untouched_and_their_tags_reserved()
    {
        var f = F(1);
        var unk = S(f, Unknown, 9, tag: "K1"); var term = S(f, Term, 1, tag: "X1"); var earth = S(f, Earth, 2); var coil = S(f, Coil, 3);
        var plan = TagEngine.Plan(new List<Entity> { f, unk, term, earth, coil }, Catalog);
        plan.Changes.Should().ContainSingle().Which.Should().Be(new TagChange(coil.Id, "", "K2"));
    }

    [Fact]
    public void Issues_duplicate_orphan_multiple_coils_missing_component()
    {
        var f = F(1); var k1 = C("K1"); var k2 = C("K1");
        var free = S(f, No, 5, tag: "K1");                 // plusieurs composants K1 : rattaché au plus petit Id
        var c1 = S(f, Coil, 1, component: k1.Id); var c2 = S(f, Coil, 2, component: k2.Id);
        var orphan = S(f, Nc, 3, tag: "K8"); var push = S(f, Push, 4, tag: "S1");
        var twin1 = S(f, Coil, 6, tag: "K3"); var twin2 = S(f, Coil, 7, tag: "K3");
        var ghost = EntityId.New(); var lost = S(f, Coil, 8, component: ghost);
        var m = DeviceModel.Build(new List<Entity> { f, k1, k2, free, c1, c2, orphan, push, twin1, twin2, lost }, Catalog);
        var small = k1.Id.Value.CompareTo(k2.Id.Value) < 0 ? k1 : k2;
        m.DeviceOf(free.Id)!.Component.Should().Be(small);
        m.Issues.Should().BeEquivalentTo(new[]
        {
            new TagIssue(TagIssueKind.DuplicateTag, k1.Id, "K1"), new TagIssue(TagIssueKind.DuplicateTag, k2.Id, "K1"),
            new TagIssue(TagIssueKind.MultipleCoils, m.DeviceOf(twin1.Id)!.Id, "K3"),
            new TagIssue(TagIssueKind.OrphanContact, orphan.Id, "K8"),
            new TagIssue(TagIssueKind.MissingComponent, lost.Id, ghost.ToString()),
        });
        m.Issues.Should().BeInAscendingOrder(i => i.Kind);
    }

    [Fact]
    public void Device_locked_with_empty_tag_stays_empty_and_component_without_symbol_is_ignored()
    {
        var f = F(1); var empty = C(); var a = S(f, Coil, 1, locked: true);
        TagEngine.Plan(new List<Entity> { f, empty, a }, Catalog).IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData("tag.scheme", "bogus")]
    [InlineData("tag.scheme", "3")]
    [InlineData("tag.template", "{X}{N}")]
    [InlineData("tag.template", "{N:0}")]
    [InlineData("tag.template", "{L")]
    [InlineData("tag.template", "L}")]
    public void Invalid_settings_throw_naming_the_key(string key, string value)
    {
        var act = () => TagSettings.FromSettings(ValueMap.Empty.With(key, value));
        act.Should().Throw<FormatException>().WithMessage($"{key}*");
    }

    [Fact]
    public void Template_parse_rejects_empty_and_pads_numbers_only()
    {
        ((Action)(() => TagTemplate.Parse(" ", TagSettings.Fields))).Should().Throw<FormatException>();
        var t = TagTemplate.Parse("{L:3}{F:3}", TagSettings.Fields);
        t.HasCounter.Should().BeFalse();
        t.Render(f => f == "L" ? "K" : "7", null).Should().Be("K007");
    }

    [Fact]
    public void Duplicate_entity_id_and_mismatched_apply_are_contract_violations()
    {
        var f = F(1); var a = S(f, Coil, 1);
        ((Action)(() => TagEngine.Plan(new List<Entity> { f, a, a }, Catalog))).Should().Throw<ArgumentException>();
        ((Action)(() => TagPlan.Apply(f, new TagChange(a.Id, "", "K1")))).Should().Throw<ArgumentException>();
        ((Action)(() => TagPlan.Apply(f, new TagChange(f.Id, "", "K1")))).Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(34.49, 48.37, 1, 1)]
    [InlineData(34.5, 48.375, 2, 2)]   // traits du cadre intérieur : 15 + 19,5 et 15 + 33,375
    [InlineData(5, 5, 1, 1)]           // marge : case la plus proche
    [InlineData(420, 297, 20, 8)]
    [InlineData(1e12, -5, 20, 1)]
    [InlineData(double.NaN, double.PositiveInfinity, 1, 1)]
    public void Grid_location_is_clamped_and_total(double x, double y, int col, int row)
    {
        var f = F(3);
        FolioGrid.Locate(f, f.Id, new Point2(x, y)).Should().Be(new GridLocation(f.Id, 3, col, row));
    }

    [Fact]
    public void Grid_location_degenerate_folio_and_missing_folio()
    {
        var f = F(2) with { Columns = 0, Width = -1 };
        FolioGrid.Locate(f, f.Id, new Point2(300, 0)).Column.Should().Be(1);
        var id = EntityId.New();
        FolioGrid.Locate(null, id, new Point2(100, 0)).Should().Be(new GridLocation(id, 0, 5, 1));
        new GridLocation(id, 1, 1, 27).RowLetter.Should().Be("AA");
        new GridLocation(id, 1, 1, 3).RowLetter.Should().Be("C");
    }
}
