using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Navigation;

/// <summary>Non-régression de la revue P6 (docs/reviews/review-p6-reports-catalog.md) : édition en masse, « Aller à », explorateur.</summary>
public class NavigationReviewTests
{
    private static List<Entity> Replace(List<Entity> es, Entity e) => es.Select(x => x.Id == e.Id ? e : x).ToList();

    // ---- M3 : verrous et équipements regroupés par repère ----

    [Fact]
    public void M3_lock_on_any_member_blocks_tag_edit_through_component_or_symbol()
    {
        var (es, by) = Golden();
        var locked = Replace(es, (SymbolInstance)by["K1.no"] with { Attributes = ValueMap.Empty.With(TagEngine.LockedAttribute, "true") });
        foreach (var row in new[] { by["K1"].Id, by["K1.coil"].Id, by["K1.no"].Id })
        {
            var plan = BulkEdit.Plan(locked, new[] { row }, BulkEdit.Tag, "K9", symbols: Lib);
            plan.Changes.Should().BeEmpty();
            plan.Rejected.Should().ContainSingle().Which.Should().Be(new BulkEditRejected(row, BulkEditRejection.Locked, "K1"));
        }
    }

    [Theory]
    [InlineData("attr.tagLocked")]
    [InlineData("attr.TAGLOCKED")]
    [InlineData("attr.article")]
    public void M3_lock_and_article_attributes_are_not_bulk_editable(string field)
    {
        var (es, by) = Golden();
        BulkEdit.IsField(field).Should().BeFalse();
        FluentActions.Invoking(() => BulkEdit.Plan(es, new[] { by["K1"].Id }, field, "")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void M3_renaming_a_tag_grouped_device_renames_every_member()
    {
        var f = F(1);
        var coil = S(f, Coil, 10, 10, "K5");
        var contact = S(f, No, 50, 10, "K5");
        var es = new List<Entity> { f, coil, contact };
        var plan = BulkEdit.Plan(es, new[] { coil.Id }, BulkEdit.Tag, "K7", symbols: Lib);
        plan.Changes.Select(c => c.Entity).Should().BeEquivalentTo(new[] { coil.Id, contact.Id });
        var applied = plan.ApplyTo(es);
        DeviceModel.Build(applied, Lib).Devices.Should().ContainSingle().Which.Tag.Should().Be("K7");
        BulkEdit.Plan(es, new[] { coil.Id, contact.Id }, BulkEdit.Tag, "K7", symbols: Lib).Changes.Should().HaveCount(2, "les deux symboles = un seul objet");
        BulkEdit.Plan(applied, new[] { coil.Id }, BulkEdit.Tag, "K7", symbols: Lib).IsEmpty.Should().BeTrue();
    }

    // ---- Mineurs 9, 10 ----

    [Fact]
    public void Minor9_description_and_location_of_an_attached_symbol_go_to_the_component()
    {
        var (es, by) = Golden();
        BulkEdit.Plan(es, new[] { by["K2.coil"].Id }, BulkEdit.Description, "Moteur pompe", symbols: Lib).Changes.Single().Entity.Should().Be(by["K2"].Id);
        BulkEdit.Plan(es, new[] { by["K2.coil"].Id }, BulkEdit.Location, "CAB2", symbols: Lib).Changes.Single().Entity.Should().Be(by["K2"].Id);
    }

    [Fact]
    public void Minor10_tag_of_another_device_type_warns_and_rejections_carry_row_ids()
    {
        var (es, by) = Golden();
        BulkEdit.Plan(es, new[] { by["M1"].Id }, BulkEdit.Tag, "K1", symbols: Lib).Warnings.Should().Equal("repère déjà utilisé : K1");
        BulkEdit.Plan(es, new[] { by["K1.coil"].Id, by["K2.coil"].Id }, BulkEdit.Tag, "K8", symbols: Lib).Rejected
            .Select(r => (r.Entity, r.Reason)).Should().BeEquivalentTo(new[] { (by["K1.coil"].Id, BulkEditRejection.AmbiguousTag), (by["K2.coil"].Id, BulkEditRejection.AmbiguousTag) });
    }

    // ---- M10 : plan d'édition périmé ----

    [Fact]
    public void M10_bulk_edit_plan_applied_to_a_newer_state_is_detected_as_stale()
    {
        var (es, by) = Golden();
        var plan = BulkEdit.Plan(es, new[] { by["K1"].Id }, BulkEdit.Article, "MPCB-10");
        var edited = Replace(es, (Component)by["K1"] with { ArticleRef = "A" });
        plan.IsStale(edited).Should().BeTrue();
        FluentActions.Invoking(() => plan.ApplyTo(edited)).Should().Throw<InvalidOperationException>();
        plan.Stale(es.Where(e => e.Id != by["K1"].Id)).Should().ContainSingle();
        plan.IsStale(es).Should().BeFalse();
    }

    // ---- Mineurs 14, 15 et contenu généré dans « Aller à » ----

    [Fact]
    public void Minor14_prefix_results_are_the_first_50_of_the_announced_order()
    {
        var folios = Enumerable.Range(1, 3).Select(F).ToList();
        var es = new List<Entity>(folios);
        for (int i = 1; i <= 70; i++) es.Add(S(folios[(70 - i) % 3], Dev, 10 + i, 10, "Q" + i));
        var g = new GoToResolver(es, Lib, version: 42);
        g.Version.Should().Be(42);
        var res = g.Resolve("q");
        res.Should().HaveCount(GoToResolver.MaxResults);
        var number = folios.ToDictionary(f => f.Id, f => f.Number);
        res.Select(t => number[t.FolioId]).Should().BeInAscendingOrder();
        res.Count(t => number[t.FolioId] == 1).Should().Be(es.OfType<SymbolInstance>().Count(s => s.FolioId == folios[0].Id));
    }

    [Fact]
    public void Minor14_device_whose_anchor_folio_is_missing_is_reached_through_another_member()
    {
        var f = F(1);
        var k = new Component { Id = EntityId.New(), Tag = "K8" };
        var coil = S(F(99), Coil, 10, 10, component: k.Id); // folio 99 absent de l'instantané
        var contact = S(f, No, 50, 50, component: k.Id);
        new GoToResolver(new Entity[] { f, k, coil, contact }, Lib).Resolve("K8").Should().ContainSingle().Which.Entity.Should().Be(contact.Id);
    }

    [Fact]
    public void Generated_symbols_are_not_navigation_targets_and_explorer_carries_a_version()
    {
        var f = F(1);
        var gen = S(f, Dev, 10, 10, "Q9") with { Layer = "gen.sld.board" };
        new GoToResolver(new Entity[] { f, gen }, Lib).Resolve("Q9").Should().BeEmpty();
        DataExplorerModel.Build(new Entity[] { f, gen }, Lib, version: 7).Version.Should().Be(7);
    }
}
