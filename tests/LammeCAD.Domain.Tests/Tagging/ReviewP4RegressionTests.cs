using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

/// <summary>Non-régression des points de <c>docs/reviews/review-p4-tagging.md</c> (repérage, fils).</summary>
public class ReviewP4RegressionTests
{
    private static Dictionary<EntityId, string?> Numbers(List<Entity> es) =>
        WireNumbering.Plan(es, ComputePotentials(es)).ApplyTo(es).OfType<Wire>().ToDictionary(w => w.Id, w => w.Number);

    [Fact]
    public void M2_free_number_of_a_conflicting_potential_stays_reserved()
    {
        var f = F(1);
        var a1 = W(f, (20, 20), (40, 20)) with { Number = "7", NumberLocked = true };
        var a2 = W(f, (40, 20), (40, 40)) with { Number = "8", NumberLocked = true };
        var a3 = W(f, (40, 40), (60, 40)) with { Number = "1" };
        var b = W(f, (200, 20), (220, 20));
        var t = Numbers(new List<Entity> { f, a1, a2, a3, b });
        t[a3.Id].Should().Be("1", "groupe en conflit laissé intact");
        t[b.Id].Should().Be("2", "« 1 » est affiché par le potentiel en conflit");
    }

    [Fact]
    public void M2_locked_number_of_a_conflicting_potential_is_reported_as_duplicate()
    {
        var f = F(1);
        var a1 = W(f, (20, 20), (40, 20)) with { Number = "7", NumberLocked = true };
        var a2 = W(f, (40, 20), (40, 40)) with { Number = "8", NumberLocked = true };
        var b = W(f, (200, 20), (220, 20)) with { Number = "7", NumberLocked = true };
        var es = new List<Entity> { f, a1, a2, b };
        var plan = WireNumbering.Plan(es, ComputePotentials(es));
        plan.Changes.Should().BeEmpty();
        plan.Issues.Where(i => i.Kind == TagIssueKind.WireNumberDuplicate).Select(i => (i.Subject, i.Detail))
            .Should().BeEquivalentTo(new[] { (new[] { a1.Id, a2.Id }.MinBy(i => i.Value), "7"), (b.Id, "7") });
    }

    [Fact]
    public void M8_symbol_tags_of_a_locked_component_without_tag_are_reserved()
    {
        var f = F(1);
        var k = C("", attrs: ValueMap.Empty.With(TagEngine.LockedAttribute, "true"));
        var shown = S(f, Coil, 1, tag: "K1", component: k.Id);           // le rendu affiche « K1 »
        var other = S(f, Coil, 5);
        var es = new List<Entity> { f, k, shown, other };
        TagsAfter(TagEngine.Plan(es, Catalog), es)[other.Id].Should().Be("K2");
    }

    [Fact]
    public void M6_symbol_on_missing_folio_is_reported()
    {
        var f = F(1); var lost = EntityId.New();
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = lost, SymbolKey = Coil, Tag = "K1" };
        DeviceModel.Build(new List<Entity> { f, s }, Catalog).Issues
            .Should().ContainSingle().Which.Should().Be(new TagIssue(TagIssueKind.MissingFolio, s.Id, lost.ToString()));
    }

    [Fact]
    public void M7_duplicate_folio_numbers_are_reported_once_per_folio()
    {
        var a = F(3); var b = F(3); var c = F(4);
        DeviceModel.Build(new List<Entity> { a, b, c }, Catalog).Issues.Select(i => (i.Kind, i.Subject, i.Detail))
            .Should().BeEquivalentTo(new[] { (TagIssueKind.DuplicateFolioNumber, a.Id, "3"), (TagIssueKind.DuplicateFolioNumber, b.Id, "3") });
    }

    [Fact]
    public void M3_blank_template_means_scheme_template()
    {
        TagSettings.FromSettings(ValueMap.Empty.With("tag.template", "  ").With("tag.scheme", "perFolio")).EffectiveTemplate.Should().Be("{L}{F}{N:2}");
        WireNumberSettings.FromSettings(ValueMap.Empty.With("wire.template", " ")).EffectiveTemplate.Should().Be("{N}");
    }

    [Fact]
    public void M9_folio_aspect_keys_accept_any_guid_format()
    {
        var folio = EntityId.New();
        var s = TagSettings.FromSettings(ValueMap.Empty
            .With($"tag.folio.{folio.Value.ToString("D").ToUpperInvariant()}.function", "A9")
            .With($"tag.folio.{{{folio.Value}}}.location", "L4")
            .With("tag.function", "P"));
        s.FolioAspects(folio).Should().Be(("A9", "L4"));
        s.FolioAspects(EntityId.New()).Should().Be(("P", ""));
        TagSettings.FromSettings(ValueMap.Empty.With($"tag.folio.{folio}.function", "C").With($"tag.folio.{folio.Value:D}.function", "D"))
            .FolioAspects(folio).Function.Should().Be("C", "la clé canonique (« N ») l'emporte");
    }
}
