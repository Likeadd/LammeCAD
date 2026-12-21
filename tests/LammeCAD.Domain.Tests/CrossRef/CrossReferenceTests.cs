using FluentAssertions;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.CrossRef;

public class CrossReferenceTests
{
    [Fact]
    public void Golden_K1_coil_folio_3_column_5_with_contacts_on_several_folios()
    {
        var f3 = F(3); var f7 = F(7);
        var k1 = C("K1", attrs: ValueMap.Empty.With(CrossReferenceEngine.CapacityAttribute, "3P + 1NO, 2NF"));
        var coil = S(f3, Coil, 5, component: k1.Id);
        var pow = S(f3, Pow, 2, component: k1.Id);
        var no = S(f7, No, 2, tag: "K1");                         // rattaché par repère
        var nc = S(f3, Nc, 8, component: k1.Id);
        var co = S(f7, Co, 9, component: k1.Id);
        var x = CrossReferenceEngine.Build(new List<Entity> { f3, f7, k1, coil, pow, no, nc, co }, Catalog);

        var e = x.ForTag("K1")!;
        e.Coil.Should().Be(coil.Id);
        CrossRefText.Location(e.Location).Should().Be("/3.5");
        e.Contacts.Select(CrossRefText.Contact).Should().Equal("1-2-3-4-5-6 /3.2", "13-14 /7.2", "21-22 /3.8", "11-12-14 /7.9");
        e.Contacts.Select(c => c.Kind).Should().Equal(ContactKind.Power, ContactKind.NormallyOpen, ContactKind.NormallyClosed, ContactKind.Changeover);
        x.ForSymbol(no.Id).Should().BeSameAs(e);                   // contact → emplacement de sa bobine
        CrossRefText.Location(x.ForSymbol(co.Id)!.Location).Should().Be("/3.5");
        (e.Used(ContactKind.NormallyClosed), e.Free(ContactKind.NormallyClosed), e.Free(ContactKind.NormallyOpen), e.Used(ContactKind.Power), e.Free(ContactKind.Power))
            .Should().Be((1, 1, 0, 3, 0));                         // contact tripolaire (6 broches) = 3 pôles sur « 3P »
        x.Issues.Should().ContainSingle().Which.Should().Be(new TagIssue(TagIssueKind.ContactOverCapacity, coil.Id, "CO 1/0"));
    }

    [Fact]
    public void Navigation_goes_from_contact_to_coil_and_cycles_coil_contacts_and_off_page_ends()
    {
        var f3 = F(3); var f7 = F(7);
        var k1 = C("K1");
        var coil = S(f3, Coil, 5, component: k1.Id);
        var no = S(f7, No, 2, component: k1.Id);
        var nc = S(f3, Nc, 8, component: k1.Id);
        var lone = S(f3, Coil, 1, tag: "K9");
        var x = CrossReferenceEngine.Build(new List<Entity> { f3, f7, k1, coil, no, nc, lone }, Catalog);

        CrossRefNavigation.Next(x, no.Id).Should().Be(coil.Id);
        CrossRefNavigation.Next(x, nc.Id).Should().Be(coil.Id);
        var first = CrossRefNavigation.Next(x, coil.Id);
        first.Should().Be(x.ForSymbol(coil.Id)!.Contacts[0].Symbol);
        var second = CrossRefNavigation.Next(x, coil.Id, first);
        second.Should().Be(x.ForSymbol(coil.Id)!.Contacts[1].Symbol);
        CrossRefNavigation.Next(x, coil.Id, second).Should().Be(first, "le cycle revient au premier contact");
        CrossRefNavigation.Next(x, lone.Id).Should().BeNull("bobine sans contact");
        CrossRefNavigation.Next(x, f3.Id).Should().BeNull();

        var f4 = F(4); var f5 = F(5);
        var o = OffPage(f3, OpOut, 5, "A");
        var i1 = OffPage(f5, OpIn, 1, "A"); var i2 = OffPage(f4, OpIn, 2, "A");
        var y = CrossReferenceEngine.Build(new List<Entity> { f3, f4, f5, o, i1, i2 }, Catalog);
        CrossRefNavigation.Next(y, i1.Id).Should().Be(o.Id);
        var d1 = CrossRefNavigation.Next(y, o.Id);
        d1.Should().Be(i2.Id, "extrémités d'en face dans l'ordre des emplacements");
        CrossRefNavigation.Next(y, o.Id, d1).Should().Be(i1.Id);
    }

    [Theory]
    [InlineData(CrossRefFormat.SlashDot, "/6.9")]
    [InlineData(CrossRefFormat.Dash, "6-9")]
    [InlineData(CrossRefFormat.Dot, "6.9")]
    public void Location_follows_the_project_cross_reference_format(CrossRefFormat format, string expected)
    {
        var l = new GridLocation(default, 6, 9, 1);
        CrossRefText.Location(l, format).Should().Be(expected);
        CrossRefFormats.From(ValueMap.Empty.With(CrossRefFormats.SettingKey, format.ToString())).Should().Be(format);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("1")]
    [InlineData("99")]
    [InlineData("Inconnu")]
    public void Missing_or_unknown_format_keeps_the_original_slash_dot(string? raw)
    {
        var settings = raw == null ? ValueMap.Empty : ValueMap.Empty.With(CrossRefFormats.SettingKey, raw);
        CrossRefFormats.From(settings).Should().Be(CrossRefFormat.SlashDot);
        CrossRefFormats.From(null).Should().Be(CrossRefFormat.SlashDot);
    }

    [Fact]
    public void Capacity_from_coil_instance_then_definition_and_invalid_capacity_reported()
    {
        var f = F(1);
        var a = S(f, Coil, 1, tag: "K1", attrs: ValueMap.Empty.With("contacts", "abc"));
        var b = S(f, Coil, 2, tag: "K2");
        var x = CrossReferenceEngine.Build(new List<Entity> { f, a, b }, Catalog);
        x.ForTag("K1")!.Capacity.Should().BeNull();
        x.ForTag("K2")!.Free(ContactKind.NormallyOpen).Should().BeNull();
        x.Issues.Should().ContainSingle().Which.Should().Be(new TagIssue(TagIssueKind.InvalidContactCapacity, a.Id, "abc"));
    }

    [Theory]
    [InlineData("3P+1NO+1NC", 3, 1, 1, 0)]
    [InlineData("2no;2nf;1of", 0, 2, 2, 1)]
    [InlineData("1NO 1NO", 0, 2, 0, 0)]
    [InlineData("0P", 0, 0, 0, 0)]
    public void Capacity_parse(string text, int p, int no, int nc, int co)
    {
        ContactCapacity.TryParse(text, out var c).Should().BeTrue();
        c.Should().Be(new ContactCapacity(p, no, nc, co));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("NO")]
    [InlineData("1000NO")]
    [InlineData("2XX")]
    [InlineData("-1NO")]
    [InlineData("+")]
    [InlineData(",;")]
    public void Capacity_parse_rejects(string? text) => ContactCapacity.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void Orphan_contact_has_no_coil_entry_and_coils_are_sorted_by_tag()
    {
        var f = F(1);
        var k2 = S(f, Coil, 1, tag: "K2"); var k1 = S(f, Coil, 9, tag: "K1"); var orphan = S(f, No, 3, tag: "K5");
        var x = CrossReferenceEngine.Build(new List<Entity> { f, k2, k1, orphan }, Catalog);
        x.Coils.Select(c => c.Tag).Should().Equal("K1", "K2");
        x.ForSymbol(orphan.Id).Should().BeNull();
        x.Issues.Should().ContainSingle(i => i.Kind == TagIssueKind.OrphanContact);
    }

    [Fact]
    public void Off_page_links_sources_destinations_potential_and_text()
    {
        var f3 = F(3); var f4 = F(4); var f5 = F(5);
        var o = OffPage(f3, OpOut, 5, " A ");
        var i1 = OffPage(f5, OpIn, 1, "A"); var i2 = OffPage(f4, OpIn, 2, "A"); var i3 = OffPage(f4, OpIn, 2, "A", y: 100);
        var lone = OffPage(f4, OpIn, 9, "B"); var nolabel = OffPage(f4, OpIn, 10, " ");
        var es = new List<Entity> { f3, f4, f5, o, i1, i2, i3, lone, nolabel };
        var pots = ComputePotentials(es);
        var x = CrossReferenceEngine.Build(es, Catalog, pots);

        x.OffPages.Select(l => l.Label).Should().Equal("A", "B");
        var a = x.ForLabel("A")!;
        a.Sources.Select(e => e.Symbol).Should().Equal(o.Id);
        a.Destinations.Select(e => e.Symbol).Should().Equal(i2.Id, i3.Id, i1.Id);
        a.Potential.Should().Be(pots.OfPin(o.Id, "1")!.Id);
        CrossRefText.Ends(x.OppositeEnds(o.Id)).Should().Be("/4.2 /5.1");
        CrossRefText.Ends(x.OppositeEnds(i1.Id)).Should().Be("/3.5");
        x.OppositeEnds(lone.Id).Should().BeEmpty();
        x.OppositeEnds(nolabel.Id).Should().BeEmpty();
        CrossReferenceEngine.Build(es, Catalog).ForLabel("A")!.Potential.Should().BeNull();
    }

    [Fact]
    public void M1_power_contacts_count_poles_and_over_capacity_is_reported()
    {
        var f = F(1);
        var k = C("KM1", attrs: ValueMap.Empty.With(CrossReferenceEngine.CapacityAttribute, "3P+1NO"));
        var coil = S(f, Coil, 1, component: k.Id);
        var p1 = S(f, Pow, 2, component: k.Id); var p2 = S(f, Pow, 3, component: k.Id);
        var x = CrossReferenceEngine.Build(new List<Entity> { f, k, coil, p1, p2 }, Catalog);
        x.ForTag("KM1")!.Used(ContactKind.Power).Should().Be(6);
        x.Issues.Should().ContainSingle().Which.Should().Be(new TagIssue(TagIssueKind.ContactOverCapacity, coil.Id, "P 6/3"));
    }

    [Fact]
    public void M1_poles_attribute_overrides_pin_count()
    {
        static SymbolDefinition P(string key, int pins, string? poles) => new()
        {
            Key = key, Role = SymbolRole.PowerContact, FunctionLetter = "K",
            Attributes = poles == null ? ValueMap.Empty : ValueMap.Empty.With(CrossReferenceEngine.PolesAttribute, poles),
            ConnectionPoints = Enumerable.Range(1, pins).Select(i => new ConnectionPoint { Id = i.ToString(), Position = new Point2(i * 5, 0) }).ToValueList(),
        };
        var cat = new InMemorySymbolCatalog(Catalog.All.Concat(new[] { P("p.one", 2, null), P("p.four", 2, " 4 "), P("p.bad", 6, "x"), P("p.odd", 1, null) }));
        var f = F(1);
        var es = new List<Entity> { f, S(f, Coil, 1, tag: "K1") };
        es.AddRange(new[] { "p.one", "p.four", "p.bad", "p.odd" }.Select(key => S(f, key, 2, tag: "K1")));
        var e = CrossReferenceEngine.Build(es, cat).ForTag("K1")!;
        e.Contacts.Select(c => c.Poles).Order().Should().Equal(1, 1, 3, 4);
        e.Used(ContactKind.Power).Should().Be(9);
    }

    [Fact]
    public void M4_null_lookups_return_null()
    {
        var x = CrossReferenceEngine.Build(new List<Entity>(), Catalog);
        x.ForTag(null).Should().BeNull();
        x.ForLabel(null).Should().BeNull();
    }

    [Fact]
    public void M5_second_coil_of_a_multi_coil_device_maps_to_its_entry()
    {
        var f3 = F(3); var f7 = F(7);
        var c1 = S(f3, Coil, 1, tag: "K1"); var c2 = S(f7, Coil, 1, tag: "K1"); var no = S(f7, No, 2, tag: "K1");
        var x = CrossReferenceEngine.Build(new List<Entity> { f3, f7, c1, c2, no }, Catalog);
        x.ForSymbol(c2.Id).Should().BeSameAs(x.ForSymbol(c1.Id)).And.NotBeNull();
        x.Coils.Should().ContainSingle();
    }

    [Fact]
    public void M7_ends_are_sorted_by_folio_number_then_column_even_with_duplicate_folio_numbers()
    {
        var ids = new[] { EntityId.New(), EntityId.New() }.OrderBy(i => i.Value).ToArray();
        var ends = new[] { new OffPageEnd(EntityId.New(), new GridLocation(ids[0], 3, 5, 1)), new OffPageEnd(EntityId.New(), new GridLocation(ids[1], 3, 2, 1)),
            new OffPageEnd(EntityId.New(), new GridLocation(ids[1], 3, 5, 4)), new OffPageEnd(EntityId.New(), new GridLocation(ids[0], 1, 9, 1)) };
        CrossRefText.Ends(ends).Should().Be("/1.9 /3.2 /3.5");
    }

    [Fact]
    public void Contact_text_without_pins_is_location_only()
    {
        var loc = new GridLocation(EntityId.New(), 12, 20, 1);
        CrossRefText.Contact(new ContactEntry(EntityId.New(), ContactKind.NormallyOpen, ValueList<string>.Empty, loc)).Should().Be("/12.20");
    }

    [Fact]
    public void Result_is_identical_for_any_insertion_order()
    {
        var f1 = F(1); var f2 = F(2); var k = C("K1");
        var es = new List<Entity>
        {
            f1, f2, k, S(f1, Coil, 3, component: k.Id), S(f2, No, 3, component: k.Id), S(f2, No, 3, component: k.Id), S(f1, Nc, 4, tag: "K1"),
            S(f1, Coil, 4, tag: "K2"), S(f2, Co, 1, tag: "K2"), OffPage(f1, OpOut, 1, "Z"), OffPage(f2, OpIn, 1, "Z"),
        };
        string Canon(CrossReferences x) => string.Join("|", x.Coils.Select(c => $"{c.Tag}:{c.Coil}:{string.Join(",", c.Contacts)}"))
            + string.Join("|", x.OffPages.Select(o => $"{o.Label}:{string.Join(",", o.Sources)}>{string.Join(",", o.Destinations)}"))
            + string.Join("|", x.Issues);
        var reference = Canon(CrossReferenceEngine.Build(es, Catalog));
        var r = new Random(7);
        for (int i = 0; i < 20; i++) Canon(CrossReferenceEngine.Build(es.OrderBy(_ => r.Next()).ToList(), Catalog)).Should().Be(reference);
    }
}
