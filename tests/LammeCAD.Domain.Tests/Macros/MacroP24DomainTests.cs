using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Macros;

/// <summary>P24 : pages de macro, empreinte, entité <see cref="MacroOccurrence"/> et libellés de broches propres à l'instance.</summary>
public class MacroP24DomainTests
{
    private static Macro TwoPages()
    {
        var f1 = EntityId.New();
        var f2 = EntityId.New();
        var a = new SymbolInstance { Id = EntityId.New(), FolioId = f1, SymbolKey = "iec.coil.contactor", ZOrder = 1 };
        var b = new SymbolInstance { Id = EntityId.New(), FolioId = f2, SymbolKey = "iec.contact.no", ZOrder = 2 };
        var fragment = new LammeCAD.Domain.Clipboard.ClipboardFragment(1, ValueList.Of<FolioEntity>(a, b), ValueList<Component>.Empty, Point2.Origin, 5, "");
        var header = new MacroHeader("deux", "", "", DateTimeOffset.UnixEpoch, Point2.Origin, true, ValueList<MacroVariable>.Empty);
        return new Macro(header, fragment, MacroLogic.Empty) { Pages = ValueList.Of(new MacroPage(f1, "Un", "Titre 1"), new MacroPage(f2, "Deux", "Titre 2")) };
    }

    [Fact]
    public void Pages_round_trip_and_are_written_only_for_multi_folio_macros()
    {
        var m = TwoPages();
        var json = Encoding.UTF8.GetString(MacroCodec.Encode(m));
        json.Should().Contain("\"pages\"");
        var back = MacroCodec.TryDecode(Encoding.UTF8.GetBytes(json));
        back.IsOk.Should().BeTrue(back.Error);
        back.Value!.Pages.Should().Equal(m.Pages);
        Encoding.UTF8.GetString(MacroCodec.Encode(m with { Pages = ValueList<MacroPage>.Empty })).Should().NotContain("\"pages\"");
        MacroCodec.Encode(m).Should().Equal(MacroCodec.Encode(back.Value), "encodage déterministe");
    }

    [Fact]
    public void Hostile_pages_are_refused()
    {
        var m = TwoPages();
        MacroRules.ValidatePages(m.Fragment, m.Pages).Should().BeNull();
        MacroRules.ValidatePages(m.Fragment, ValueList.Of(m.Pages[0])).Should().NotBeNull("un item vise un folio absent");
        MacroRules.ValidatePages(m.Fragment, m.Pages.Add(m.Pages[0])).Should().NotBeNull("doublon");
        MacroRules.ValidatePages(m.Fragment, ValueList.Of(m.Pages[0], m.Pages[1] with { Name = "a\u0007" })).Should().NotBeNull("caractère de contrôle");
        MacroRules.ValidatePages(m.Fragment, ValueList.Of(m.Pages[0], m.Pages[1] with { Title = new string('x', 300) })).Should().NotBeNull();
        var tooMany = Enumerable.Range(0, 40).Select(_ => new MacroPage(EntityId.New(), "p", "")).ToValueList();
        MacroRules.ValidatePages(m.Fragment, tooMany).Should().NotBeNull();
        var json = Encoding.UTF8.GetString(MacroCodec.Encode(m)).Replace("\"pages\":[", "\"pages\":[{\"folio\":\"zz\",\"name\":\"x\",\"title\":\"\"},");
        MacroCodec.TryDecode(Encoding.UTF8.GetBytes(json)).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Fingerprint_ignores_name_description_category_and_date_but_follows_content_and_variables()
    {
        var m = TwoPages();
        var fp = MacroRules.Fingerprint(m);
        fp.Should().HaveLength(32);
        MacroRules.Fingerprint(m with { Header = m.Header with { Name = "autre", Description = "d", Category = "c", CreatedUtc = DateTimeOffset.UtcNow } }).Should().Be(fp);
        MacroRules.Fingerprint(m with { Header = m.Header with { RenumberTags = false } }).Should().NotBe(fp);
        MacroRules.Fingerprint(m with { Header = m.Header with { Variables = ValueList.Of(new MacroVariable("A", "A", "1")) } }).Should().NotBe(fp);
        MacroRules.Fingerprint(m with { Pages = ValueList.Of(m.Pages[0], m.Pages[1] with { Title = "autre" }) }).Should().NotBe(fp);
        MacroRules.Fingerprint(m with { Fragment = m.Fragment with { Items = m.Fragment.Items.Skip(1).ToValueList() } }).Should().NotBe(fp);
    }

    private static MacroOccurrence Occ() => new()
    {
        Id = EntityId.New(), Macro = "m", Fingerprint = "ab", Folios = ValueList.Of(EntityId.New()), Content = ValueList.Of(EntityId.New(), EntityId.New()),
        Offset = new Point2(10, 20), QuarterTurns = 1, Mirror = true,
        Values = ValueMap.Empty.With("NOM", "M1"), Keys = ValueMap.Empty.With("D:-K?#1", EntityId.New().ToString()),
    };

    [Fact]
    public void Occurrence_round_trips_through_the_entity_json_and_is_checked()
    {
        var o = Occ();
        var back = DomainJson.Deserialize(DomainJson.Serialize(o));
        back.Should().Be(o);
        MacroOccurrence.Check(o).Should().BeNull();
        MacroOccurrence.Check(o with { Macro = "" }).Should().NotBeNull();
        MacroOccurrence.Check(o with { QuarterTurns = 4 }).Should().NotBeNull();
        MacroOccurrence.Check(o with { Offset = new Point2(double.NaN, 0) }).Should().NotBeNull();
        MacroOccurrence.Check(o with { Folios = ValueList<EntityId>.Empty }).Should().NotBeNull();
        MacroOccurrence.Check(o with { Content = ValueList.Of(o.Content[0], o.Content[0]) }).Should().NotBeNull("doublon");
        MacroOccurrence.Check(o with { Keys = ValueMap.Empty.With("k", "pas un guid") }).Should().NotBeNull();
        MacroOccurrence.Check(o with { Values = ValueMap.Empty.With("A", new string('x', 200)) }).Should().NotBeNull();
        MacroOccurrence.Check(o with { Content = Enumerable.Range(0, MacroOccurrence.MaxContent + 1).Select(_ => EntityId.New()).ToValueList() }).Should().NotBeNull();
    }

    // ---------- libellés de broches par instance ----------

    private static readonly SymbolDefinition Contact = new()
    {
        Key = "t.contact", Role = SymbolRole.ContactNo,
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "13", Position = new Point2(0, -10), Label = "13" }, new ConnectionPoint { Id = "14", Position = new Point2(0, 10), Label = "14" }),
    };

    [Fact]
    public void Pin_label_overrides_replace_labels_for_one_instance_only()
    {
        var plain = new SymbolInstance { Id = EntityId.New(), FolioId = EntityId.New(), SymbolKey = "t.contact" };
        PinLabelOverrides.Apply(Contact, plain).Should().BeSameAs(Contact);
        var second = PinLabelOverrides.With(plain, new Dictionary<string, string> { ["13"] = "23", ["14"] = "24", ["zz"] = "  ", ["99"] = "" });
        var shown = PinLabelOverrides.Apply(Contact, second);
        shown.ConnectionPoints.Select(p => p.Label).Should().Equal("23", "24");
        Contact.ConnectionPoints.Select(p => p.Label).Should().Equal("13", "14");
        PinLabelOverrides.LabelOf(Contact, second, "13").Should().Be("23");
        PinLabelOverrides.LabelOf(Contact, plain, "14").Should().Be("14");
        var hostile = plain with { Attributes = ValueMap.Empty.With(PinLabelOverrides.Prefix + "13", new string('9', 40)).With(PinLabelOverrides.Prefix + "14", "a\u0001") };
        PinLabelOverrides.Apply(Contact, hostile).Should().BeSameAs(Contact, "libellés trop longs ou avec contrôle ignorés");
    }

    [Fact]
    public void Paper_drawing_prints_the_overridden_pin_labels()
    {
        var folio = new Folio { Id = EntityId.New() };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio.Id, SymbolKey = "t.contact", Position = new Point2(100, 100) };
        var second = PinLabelOverrides.With(s, new Dictionary<string, string> { ["13"] = "P-A", ["14"] = "P-B" });
        var lib = new InMemorySymbolCatalog(new[] { Contact });
        var inputs = new DrawingInputs(null, null, null, 1, TitleBlocks.Standard);
        var texts = FolioDrawingBuilder.Build(folio, new List<Entity> { new ProjectInfo { Id = EntityId.New() }, folio, second }, lib, inputs).Items.OfType<DrawText>().Select(t => t.Text).ToList();
        texts.Should().Contain(new[] { "P-A", "P-B" });
    }
}
