using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using Xunit;

namespace LammeCAD.Domain.Tests.Macros;

/// <summary>Spec 20 § 1-2 : modèle, enveloppe <c>lammecad.macro</c>, aller-retour, entrées hostiles, variables, repères libres.</summary>
public class MacroCodecTests
{
    private static readonly EntityId Folio = EntityId.New();

    /// <summary>Macro type : bobine + contact d'un même composant, borne liée (bornier -X?), fil, câble -W? à 2 âmes, texte à variable.</summary>
    internal static Macro Sample()
    {
        var km = new Component { Id = EntityId.New(), Tag = "-KM?", ArticleRef = "{{ART}}", Attributes = ValueMap.Empty.With("note", "{{NOTE}}") };
        var coil = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = "iec.coil.contactor", Position = new Point2(10, 20), ComponentId = km.Id, ZOrder = 1 };
        var term = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = "iec.term.single", Position = new Point2(10, 50), Tag = "-X?", ZOrder = 2 };
        var wire = new Wire { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(10, 30), new Point2(10, 40)), ZOrder = 3 };
        var text = new TextItem { Id = EntityId.New(), FolioId = Folio, Position = new Point2(0, 0), Text = "Départ {{NOM}} ({{NOM}})", ZOrder = 4 };
        var fragment = new ClipboardFragment(1, ValueList.Of<FolioEntity>(coil, term, wire, text), ValueList.Of(km), new Point2(0, 60), 5, "");
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "-X?", Description = "{{NOM}}" };
        var t1 = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(term.Id) }) };
        var cable = new Cable { Id = EntityId.New(), Tag = "-W?", CoreCount = 2, CrossSection = 1.5, From = strip.Id, To = km.Id, Reference = "{{CABLE}}" };
        var c1 = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 1, Color = "BN", Wire = wire.Id, From = new SymbolLink(term.Id, "2") };
        var c2 = new CableCore { Id = EntityId.New(), CableId = cable.Id, Index = 2, Color = "BU" };
        var header = new MacroHeader("Départ test", "description", "Essais", new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero), new Point2(0, 0), true,
            ValueList.Of(new MacroVariable("NOM", "Nom", "M1"), new MacroVariable("ART", "Article", "DEMO-CT"), new MacroVariable("NOTE", "Note", ""), new MacroVariable("CABLE", "Câble", "DEMO-W")));
        return new Macro(header, fragment, new MacroLogic(ValueList.Of(strip), ValueList.Of(t1), ValueList.Of(cable), ValueList.Of(c1, c2)));
    }

    private static string Json(Macro m) => Encoding.UTF8.GetString(MacroCodec.Encode(m));
    private static Result<Macro, string> Decode(string json) => MacroCodec.TryDecode(Encoding.UTF8.GetBytes(json));

    private static string Mutate(Macro m, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(Json(m))!.AsObject();
        change(node);
        return node.ToJsonString();
    }

    [Fact]
    public void Encode_decode_round_trip_is_lossless_and_deterministic()
    {
        var m = Sample();
        var r = MacroCodec.TryDecode(MacroCodec.Encode(m));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Header.Should().Be(m.Header);
        r.Value!.Fragment.Should().Be(m.Fragment);
        r.Value!.Logic.Should().Be(m.Logic);
        MacroCodec.Encode(r.Value!).Should().Equal(MacroCodec.Encode(m));
        Json(m).Should().StartWith("{\"format\":\"lammecad.macro\",\"version\":1,\"header\":{").And.Contain("\"fragment\":{\"format\":\"lammecad.fragment\"");
    }

    [Fact]
    public void Newer_version_and_unknown_format_are_refused_with_a_message()
    {
        Decode(Mutate(Sample(), o => o["version"] = 2)).Error.Should().Contain("plus récente");
        Decode(Mutate(Sample(), o => o["format"] = "lammecad.block")).Error.Should().Contain("format");
        Decode("[]").Error.Should().Contain("enveloppe");
        MacroCodec.TryDecode(new byte[] { 0xC3, 0x28 }).Error.Should().Contain("UTF-8");
    }

    [Fact]
    public void Oversized_input_is_refused_before_parsing()
    {
        var big = new byte[MacroCodec.MaxBytes + 1];
        MacroCodec.TryDecode(big).Error.Should().Contain("volumineuse");
    }

    [Theory]
    [InlineData("name", "", "nom")]
    [InlineData("name", "0123456789012345678901234567890123456789012345678901234567890123X", "nom")]
    [InlineData("category", "a\u0007", "contrôle")]
    public void Invalid_header_is_refused(string field, string value, string expected)
    {
        Decode(Mutate(Sample(), o => o["header"]![field] = value)).Error.Should().Contain(expected);
    }

    [Fact]
    public void Invalid_variables_and_insertion_point_are_refused()
    {
        Decode(Mutate(Sample(), o => o["header"]!["variables"]![0]!["name"] = "1abc")).Error.Should().Contain("nom de variable");
        Decode(Mutate(Sample(), o => o["header"]!["variables"]![1]!["name"] = "nom")).Error.Should().Contain("double");
        Decode(Mutate(Sample(), o => o["header"]!["variables"]![0]!["default"] = new string('x', 129))).Error.Should().Contain("128");
        Decode(Mutate(Sample(), o => o["header"]!["insertionPoint"]!["x"] = 2e6)).Error.Should().Contain("insertion");
        Decode(Mutate(Sample(), o => o["header"]!.AsObject().Remove("renumberTags"))).Error.Should().Contain("repérage");
        var many = new JsonArray(Enumerable.Range(0, 17).Select(i => (JsonNode)new JsonObject { ["name"] = "V" + i, ["label"] = "", ["default"] = "" }).ToArray());
        Decode(Mutate(Sample(), o => o["header"]!["variables"] = many)).Error.Should().Contain("16");
    }

    [Fact]
    public void Logic_referring_outside_the_macro_is_refused()
    {
        var m = Sample();
        var outside = EntityId.New();
        string Refused(Macro x) => MacroCodec.TryDecode(MacroCodec.Encode(x)).Error!;
        Refused(m with { Logic = m.Logic with { Terminals = ValueList.Of(m.Logic.Terminals[0] with { StripId = outside }) } }).Should().Contain("bornier hors macro");
        Refused(m with { Logic = m.Logic with { Terminals = ValueList.Of(m.Logic.Terminals[0] with { Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(outside) }) }) } }).Should().Contain("lié hors macro");
        Refused(m with { Logic = m.Logic with { Cores = ValueList.Of(m.Logic.Cores[0] with { Wire = outside }) } }).Should().Contain("fil hors macro");
        Refused(m with { Logic = m.Logic with { Cables = ValueList.Of(m.Logic.Cables[0] with { To = outside }) } }).Should().Contain("extrémité");
        Refused(m with { Logic = m.Logic with { Terminals = ValueList.Of(m.Logic.Terminals[0] with { Levels = ValueList<TerminalLevel>.Empty }) } }).Should().Contain("borne invalide");
        Refused(m with { Logic = m.Logic with { Strips = ValueList.Of(m.Logic.Strips[0] with { Id = m.Fragment.Items[0].Id }) } }).Should().Contain("double");
    }

    [Fact]
    public void Wrong_entity_type_in_a_logic_list_and_non_finite_numbers_are_refused()
    {
        var m = Sample();
        Decode(Mutate(m, o => o["logic"]!["strips"] = o["logic"]!["cables"]!.DeepClone())).Error.Should().Contain("type non autorisé");
        var json = Json(m).Replace("\"CrossSection\":1.5", "\"CrossSection\":1e400", StringComparison.Ordinal);
        Decode(json).IsOk.Should().BeFalse();
        Decode(Mutate(m, o => o["logic"]!.AsObject().Remove("cores"))).Error.Should().Contain("cores");
        var tooMany = new JsonArray(Enumerable.Range(0, MacroCodec.MaxStrips + 1).Select(_ => (JsonNode)new JsonObject()).ToArray());
        Decode(Mutate(m, o => o["logic"]!["strips"] = tooMany)).Error.Should().Contain("64");
    }

    [Fact]
    public void Fragment_is_validated_by_the_clipboard_codec_only()
    {
        Decode(Mutate(Sample(), o => o["fragment"]!["version"] = 9)).Error.Should().StartWith("fragment :");
    }

    [Fact]
    public void Ten_thousand_byte_mutations_never_throw()
    {
        var good = MacroCodec.Encode(Sample());
        var rnd = new Random(20261128);
        int accepted = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var data = (byte[])good.Clone();
            int edits = rnd.Next(1, 4);
            for (int k = 0; k < edits; k++)
            {
                int at = rnd.Next(data.Length);
                switch (rnd.Next(3))
                {
                    case 0: data[at] = (byte)rnd.Next(256); break;
                    case 1: data[at] ^= (byte)(1 << rnd.Next(8)); break;
                    default: data[at] = (byte)"{}[]\":,0-eE.\\"[rnd.Next(13)]; break;
                }
            }
            Result<Macro, string> r = default;
            var act = () => { r = MacroCodec.TryDecode(data); };
            act.Should().NotThrow();
            if (r.IsOk) accepted++; else r.Error.Should().NotBeNullOrWhiteSpace();
        }
        accepted.Should().BeLessThan(10_000);
    }

    [Fact]
    public void Variables_replace_tokens_in_texts_tags_attributes_articles_and_logic_with_defaults_or_values()
    {
        var m = Sample();
        var r = MacroRules.ApplyVariables(m, new Dictionary<string, string> { ["nom"] = "Pompe", ["inconnue"] = "x" });
        r.IsOk.Should().BeTrue(r.Error);
        var v = r.Value!;
        v.Fragment.Items.OfType<TextItem>().Single().Text.Should().Be("Départ Pompe (Pompe)");
        v.Fragment.Components[0].ArticleRef.Should().Be("DEMO-CT", "défaut de la variable");
        v.Fragment.Components[0].Attributes["note"].Should().BeEmpty();
        v.Logic.Strips[0].Description.Should().Be("Pompe");
        v.Logic.Cables[0].Reference.Should().Be("DEMO-W");
        MacroRules.ApplyVariables(m, new Dictionary<string, string> { ["NOM"] = "a\nb" }).IsOk.Should().BeFalse("caractère de contrôle");
        MacroRules.ApplyVariables(m, new Dictionary<string, string> { ["NOM"] = new string('x', 129) }).IsOk.Should().BeFalse();
        MacroRules.FindTokens(m.Fragment, m.Logic).Should().Equal("ART", "NOTE", "NOM", "CABLE");
    }

    [Fact]
    public void Next_free_tag_takes_the_prefix_and_the_smallest_free_number()
    {
        var used = new HashSet<string>(StringComparer.Ordinal) { "-X1", "-X2", "-X4" };
        MacroRules.NextFreeTag("-X?", used).Should().Be("-X3");
        MacroRules.NextFreeTag("-X1", used).Should().Be("-X3");
        MacroRules.NextFreeTag("-W?", used).Should().Be("-W1");
        MacroRules.IsPlaceholderTag("-KM?").Should().BeTrue();
        MacroRules.IsPlaceholderTag("-KM1").Should().BeFalse();
    }

    [Theory]
    [InlineData("-X\u202E1")]
    [InlineData("-X1\u0007")]
    [InlineData("\u2060macro\u20600")]
    public void Logic_text_with_control_or_format_characters_is_refused(string tag)
    {
        var m = Sample();
        string Refused(Macro x) => MacroCodec.TryDecode(MacroCodec.Encode(x)).Error!;
        Refused(m with { Logic = m.Logic with { Strips = ValueList.Of(m.Logic.Strips[0] with { Tag = tag }) } }).Should().Contain("caractère interdit");
        Refused(m with { Logic = m.Logic with { Cables = ValueList.Of(m.Logic.Cables[0] with { Tag = tag }) } }).Should().Contain("caractère interdit");
        Refused(m with { Logic = m.Logic with { Cables = ValueList.Of(m.Logic.Cables[0] with { Attributes = ValueMap.Empty.With("k", tag) }) } }).Should().Contain("caractère interdit");
        Refused(m with { Logic = m.Logic with { Terminals = ValueList.Of(m.Logic.Terminals[0] with { Number = tag }) } }).Should().Contain("caractère interdit");
        Refused(m with { Logic = m.Logic with { Cores = ValueList.Of(m.Logic.Cores[0] with { Marking = tag }, m.Logic.Cores[1]) } }).Should().Contain("caractère interdit");
    }

    [Fact]
    public void Long_tags_out_of_range_enums_and_inconsistent_core_indices_are_refused()
    {
        var m = Sample();
        string Refused(Macro x) => MacroCodec.TryDecode(MacroCodec.Encode(x)).Error!;
        Refused(m with { Logic = m.Logic with { Strips = ValueList.Of(m.Logic.Strips[0] with { Tag = new string('X', 65) }) } }).Should().Contain("trop long");
        Refused(m with { Logic = m.Logic with { Strips = ValueList.Of(m.Logic.Strips[0] with { Kind = (TerminalStripKind)9 }) } }).Should().Contain("genre inconnu");
        Refused(m with { Logic = m.Logic with { Terminals = ValueList.Of(m.Logic.Terminals[0] with { Kind = (TerminalKind)42 }) } }).Should().Contain("type inconnu");
        Refused(m with { Logic = m.Logic with { Cores = ValueList.Of(m.Logic.Cores[0], m.Logic.Cores[1] with { Index = 3 }) } }).Should().Contain("indice");
        Refused(m with { Logic = m.Logic with { Cores = ValueList.Of(m.Logic.Cores[0], m.Logic.Cores[1] with { Index = 1 }) } }).Should().Contain("indice");
    }

    [Fact]
    public void Logical_tags_follow_the_project_rules()
    {
        MacroRules.ParseTag("-X1").Should().Be(("X", (int?)1));
        MacroRules.ParseTag("-KM?").Should().Be(("KM", (int?)null));
        MacroRules.ParseTag("=A1+B-W12").Should().Be(("W", (int?)12));
        MacroRules.ParseTag("?").Should().BeNull();
        MacroRules.ParseTag("-X1a").Should().BeNull();
        var plain = new LammeCAD.Domain.Tagging.TagSettings();
        var dash = new LammeCAD.Domain.Tagging.TagSettings { Template = LammeCAD.Domain.Tagging.TagSettings.NewProjectTemplate };
        var ansi = new LammeCAD.Domain.Tagging.TagSettings { Scheme = LammeCAD.Domain.Tagging.TagScheme.Ansi };
        MacroRules.LogicalTag(plain, "X", 1).Should().Be("X1");
        MacroRules.LogicalTag(dash, "X", 2).Should().Be("-X2");
        MacroRules.LogicalTag(ansi, "X", 3).Should().Be("3TB");
        MacroRules.NextLogicalTag(dash, "W", new HashSet<string> { "-W1", "-W2" }).Should().Be("-W3");
    }

    [Fact]
    public void Cable_labels_and_cross_sections_come_from_the_cable_entity()
    {
        var c = new Cable { Id = EntityId.New(), Tag = "-W3", Type = "H07RN-F", CoreCount = 4, HasProtectiveCore = true, CrossSection = 16 };
        MacroRules.CableLabel(c).Should().Be("-W3 H07RN-F 4G16 mm²");
        MacroRules.ApplyCableLabels("Câble {{@CABLE}} / {{@CABLE2}}", new[] { c }).Should().Be("Câble -W3 H07RN-F 4G16 mm² / {{@CABLE2}}");
        MacroRules.ParseCrossSection("2,5").Should().Be(2.5);
        MacroRules.ParseCrossSection("16").Should().Be(16);
        MacroRules.ParseCrossSection("0").Should().BeNull();
        MacroRules.ParseCrossSection("1e9").Should().BeNull();
        MacroRules.ParseCrossSection("abc").Should().BeNull();
    }
}
