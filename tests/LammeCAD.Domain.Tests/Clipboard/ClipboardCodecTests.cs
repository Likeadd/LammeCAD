using System.Text;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Clipboard;

/// <summary>Spec P12 § 3.5 : A1 aller-retour, A2 refus, A3 fuzz du format <c>LammeCAD.Fragment.v1</c> (ADR-0016).</summary>
public class ClipboardCodecTests
{
    private static readonly EntityId Folio = EntityId.New();

    internal static ClipboardFragment Sample(int seed = 1, int n = 4)
    {
        var rnd = new System.Random(seed);
        var comp = new Component { Id = EntityId.New(), Tag = "K" + rnd.Next(1, 99), FunctionCode = "K", Attributes = ValueMap.Empty.With("a", "b") };
        var items = new List<FolioEntity>();
        for (int i = 0; i < n; i++)
        {
            double x = rnd.Next(-500, 500), y = rnd.Next(-500, 500);
            items.Add((i % 4) switch
            {
                0 => new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = "k", Position = new Point2(x, y), Rotation = Rotation90.R90, Mirror = i % 2 == 0, Tag = comp.Tag, ComponentId = comp.Id, ZOrder = i },
                1 => new Wire { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(x, y), new Point2(x + 10, y)), Number = "7", NumberLocked = true, WireType = "c", ZOrder = i },
                2 => new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(x, y), Text = "é" + i, Angle = 90, Layer = "texte" },
                _ => new GraphicShape { Id = EntityId.New(), FolioId = Folio, Kind = ShapeKind.Arc, Points = ValueList.Of(new Point2(x, y)), Radius = 3.25, StartAngle = 10, SweepAngle = 120 },
            });
        }
        return new ClipboardFragment(1, items.ToValueList(), ValueList.Of(comp), new Point2(5, 10), 5, "projet") { Token = Guid.NewGuid() };
    }

    private static string Json(ClipboardFragment f) => Encoding.UTF8.GetString(ClipboardCodec.Encode(f));
    private static Result<ClipboardFragment, string> Decode(string json) => ClipboardCodec.TryDecode(Encoding.UTF8.GetBytes(json));

    [Property(MaxTest = 200)]
    public void A1_encode_decode_round_trip_is_lossless(PositiveInt seed, byte count)
    {
        var f = Sample(seed.Get, count % 40);
        var r = ClipboardCodec.TryDecode(ClipboardCodec.Encode(f));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Should().Be(f);
        r.Value!.Items.Should().Equal(f.Items);
        r.Value!.Components.Should().Equal(f.Components);
    }

    [Theory]
    [InlineData("VC_SYS")]
    [InlineData("vc_titleblock")]
    [InlineData("calque\u0000caché")]
    [InlineData(" espace")]
    public void Revue_m1_a_reserved_or_invalid_layer_is_brought_back_to_the_default_layer(string layer)
    {
        var text = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(0, 0), Text = "t", Layer = layer };
        var kept = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(0, 0), Text = "u", Layer = "texte" };
        var f = new ClipboardFragment(1, ValueList.Of<FolioEntity>(text, kept), ValueList<Component>.Empty, new Point2(0, 0), 5, "p");
        var r = ClipboardCodec.TryDecode(ClipboardCodec.Encode(f));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Items[0].Layer.Should().Be(LammeCAD.Domain.Layers.LayerTable.Default);
        r.Value!.Items[1].Layer.Should().Be("texte");
    }

    [Theory]
    [InlineData(1e300, 2.5)]
    [InlineData(-1, 2.5)]
    [InlineData(0.25, -1e300)]
    [InlineData(0.25, 0)]
    [InlineData(0.25, 1001)]
    public void Revue_m2_absurd_stroke_width_or_text_height_is_refused(double width, double height)
    {
        var shape = new GraphicShape { Id = EntityId.New(), FolioId = Folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(0, 0), new Point2(1, 1)), Stroke = new Stroke(width) };
        var text = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(0, 0), Text = "t", Height = height };
        var f = new ClipboardFragment(1, ValueList.Of<FolioEntity>(shape, text), ValueList<Component>.Empty, new Point2(0, 0), 5, "p");
        ClipboardCodec.TryDecode(ClipboardCodec.Encode(f)).Error.Should().Contain("épaisseur");
    }

    [Fact]
    public void A2_size_limit_is_refused() =>
        ClipboardCodec.TryDecode(new byte[ClipboardCodec.MaxBytes + 1]).Error.Should().Contain("volumineux");

    [Fact]
    public void A2_invalid_utf8_is_refused() =>
        ClipboardCodec.TryDecode(new byte[] { 0x7B, 0xFF, 0x7D }).Error.Should().Contain("UTF-8");

    [Fact]
    public void A2_depth_limit_is_refused()
    {
        var deep = "{\"format\":\"lammecad.fragment\",\"version\":1,\"x\":" + new string('[', 40) + new string(']', 40) + "}";
        Decode(deep).IsOk.Should().BeFalse();
    }

    [Theory]
    [InlineData("{}", "format")]
    [InlineData("[]", "enveloppe")]
    [InlineData("{\"format\":\"autre\",\"version\":1}", "format")]
    [InlineData("{\"format\":\"lammecad.fragment\"}", "version")]
    [InlineData("{\"format\":\"lammecad.fragment\",\"version\":2,\"fragment\":{}}", "version plus récente")]
    [InlineData("{\"format\":\"lammecad.fragment\",\"version\":0,\"fragment\":{}}", "non prise en charge")]
    [InlineData("{\"format\":\"lammecad.fragment\",\"version\":1}", "absent")]
    [InlineData("pas du json", "illisible")]
    [InlineData("{\"format\":\"lammecad.fragment\",\"version\":1,\"token\":\"zz\",\"fragment\":{}}", "jeton")]
    public void A2_envelope_errors_are_refused_with_a_message(string json, string expected) =>
        Decode(json).Error.Should().Contain(expected);

    [Fact]
    public void A2_too_many_entities_or_components_are_refused()
    {
        var f = Sample(3, 1);
        var many = Enumerable.Range(0, ClipboardCodec.MaxItems + 1).Select(i => (FolioEntity)new TextItem { Id = EntityId.New(), FolioId = Folio, Text = "x" }).ToValueList();
        Decode(Json(f with { Items = many })).Error.Should().Contain("entités");
        var comps = Enumerable.Range(0, ClipboardCodec.MaxComponents + 1).Select(i => new Component { Id = EntityId.New() }).ToValueList();
        Decode(Json(f with { Components = comps })).Error.Should().Contain("composants");
    }

    [Fact]
    public void A2_long_string_is_refused()
    {
        var f = Sample(4, 1);
        var t = new TextItem { Id = EntityId.New(), FolioId = Folio, Text = new string('a', ClipboardCodec.MaxString + 1) };
        Decode(Json(f with { Items = ValueList.Of<FolioEntity>(t) })).Error.Should().Contain("chaîne");
    }

    [Fact]
    public void A2_coordinates_out_of_range_and_non_finite_numbers_are_refused()
    {
        var f = Sample(5, 1);
        var t = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(2e6, 0), Text = "x" };
        Decode(Json(f with { Items = ValueList.Of<FolioEntity>(t) })).Error.Should().Contain("coordonnée");
        Decode(Json(f).Replace("\"SourceGridSpacing\":5", "\"SourceGridSpacing\":1e400")).IsOk.Should().BeFalse();
        Decode(Json(f).Replace("\"SourceGridSpacing\":5", "\"SourceGridSpacing\":\"NaN\"")).IsOk.Should().BeFalse();
    }

    [Fact]
    public void A2_duplicate_ids_forbidden_types_and_generated_content_are_refused()
    {
        var f = Sample(6, 2);
        var dup = f.Items[1] with { Id = f.Items[0].Id };
        Decode(Json(f with { Items = ValueList.Of(f.Items[0], dup) })).Error.Should().Contain("double");
        var json = Json(f).Replace("\"$kind\":\"text\"", "\"$kind\":\"folio\"").Replace("\"$kind\":\"wire\"", "\"$kind\":\"terminalStrip\"");
        Decode(json).IsOk.Should().BeFalse();
        var gen = new TextItem { Id = EntityId.New(), FolioId = Folio, Text = "g", Layer = "gen.sld" };
        Decode(Json(f with { Items = ValueList.Of<FolioEntity>(gen) })).Error.Should().Contain("généré");
        Decode(Json(f).Replace("\"Items\":[", "\"Items\":[null,")).Error.Should().Contain("non autorisé");
    }

    [Theory]
    [InlineData("component", "Tag")]
    [InlineData("component", "FunctionCode")]
    [InlineData("symbol", "Tag")]
    [InlineData("symbol", "SymbolKey")]
    [InlineData("symbol", "Layer")]
    [InlineData("text", "Text")]
    [InlineData("wire", "Color")]
    [InlineData("shape", "Stroke")]
    public void A2_null_mandatory_fields_are_refused_with_a_message(string kind, string field)
    {
        var json = Json(Sample(11, 4));
        var start = json.IndexOf("\"$kind\":\"" + kind + "\"", StringComparison.Ordinal);
        var at = json.IndexOf("\"" + field + "\":", start, StringComparison.Ordinal) + field.Length + 3;
        int end = json[at] == '"' ? json.IndexOf('"', at + 1) + 1 : json.IndexOf('}', at) + 1;
        var r = Decode(json[..at] + "null" + json[end..]);
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("nul");
    }

    [Fact]
    public void A2_tag_containing_the_word_joiner_is_refused()
    {
        var f = Sample(12, 1);
        var c = f.Components[0] with { Tag = "⁠paste⁠0" };
        Decode(Json(f with { Components = ValueList.Of(c) })).Error.Should().Contain("repère");
        var s = (SymbolInstance)f.Items[0] with { Tag = "A⁠" };
        Decode(Json(f with { Items = ValueList.Of<FolioEntity>(s) })).Error.Should().Contain("repère");
    }

    [Fact]
    public void A2_dangling_component_reference_is_reset_to_null()
    {
        var f = Sample(7, 1);
        var r = Decode(Json(f with { Components = ValueList<Component>.Empty }));
        r.IsOk.Should().BeTrue(r.Error);
        ((SymbolInstance)r.Value!.Items[0]).ComponentId.Should().BeNull();
    }

    [Fact]
    public void A3_ten_thousand_byte_mutations_never_crash()
    {
        var bytes = ClipboardCodec.Encode(Sample(8, 6));
        var rnd = new System.Random(1234);
        int ok = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var m = (byte[])bytes.Clone();
            int k = 1 + rnd.Next(4);
            for (int j = 0; j < k; j++) m[rnd.Next(m.Length)] = (byte)rnd.Next(256);
            var r = ClipboardCodec.TryDecode(m);
            if (r.IsOk) { ok++; r.Value!.Items.Count.Should().BeLessThanOrEqualTo(ClipboardCodec.MaxItems); }
            else r.Error.Should().NotBeNullOrEmpty();
        }
        ok.Should().BeLessThan(10_000);
    }

    [Fact]
    public void Create_keeps_copyable_entities_and_referenced_components_and_snaps_the_anchor()
    {
        var folio = EntityId.New();
        var comp = new Component { Id = EntityId.New(), Tag = "K1" };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "k", Position = new Point2(12, 33), ComponentId = comp.Id };
        var gen = new TextItem { Id = EntityId.New(), FolioId = folio, Text = "g", Layer = "gen.x" };
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var f = ClipboardFragment.Create(new Entity[] { sym, gen, strip }, id => id == comp.Id ? comp : null, new InMemorySymbolCatalog(), 5, "p", Guid.NewGuid());
        f.Items.Should().Equal(sym);
        f.Components.Should().Equal(comp);
        f.Anchor.Should().Be(new Point2(5, 40));   // symbole inconnu : boîte ±5 mm, coin bas-gauche (7 ; 38) accroché au pas de 5
        f.PlainText().Should().Be("K1");
    }

    [Fact]
    public void Instantiate_remaps_ids_folio_component_z_and_clears_wire_numbers()
    {
        var f = Sample(9, 4);
        var target = EntityId.New();
        var existing = new TextItem { Id = EntityId.New(), FolioId = target, ZOrder = 50, Text = "x" };
        var p = f.Instantiate(new Entity[] { existing }, target, new Vector2(10, 0), 0, false, EntityId.New);
        p.Items.Select(i => i.Id).Intersect(f.Items.Select(i => i.Id)).Should().BeEmpty();
        p.Items.Should().OnlyContain(i => i.FolioId == target && i.ZOrder > 50);
        p.Components.Single().Id.Should().NotBe(f.Components[0].Id);
        p.Items.OfType<SymbolInstance>().Should().OnlyContain(s => s.ComponentId == p.Components[0].Id);
        p.Items.OfType<Wire>().Should().OnlyContain(w => w.Number == null && !w.NumberLocked && w.WireType == "c");
        ((TextItem)p.Items[2]).Position.Should().Be(((TextItem)f.Items[2]).Position + new Vector2(10, 0));
        p.IdMap.Should().HaveCount(5);
    }

    [Fact]
    public void Counts_logical_links_that_are_not_copied()
    {
        var f = Sample(10, 2);
        var sym = f.Items[0].Id; var wire = f.Items[1].Id;
        var strip = new TerminalStrip { Id = EntityId.New() };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(sym, "13") }) };
        var cable = new Cable { Id = EntityId.New() };
        var core = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 1, Wire = wire, From = new SymbolLink(sym, "14") };
        f.CountLostLinks(new Entity[] { strip, term, cable, core }).Should().Be(3);
    }
}
