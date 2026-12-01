using FluentAssertions;
using LammeCAD.Domain.Exchange.Dxf;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Spec P15 L5-c § 5.3 : lecteur DXF ASCII borné (modèle neutre en unités DXF).</summary>
public class DxfReaderTests
{
    private static DxfModel Ok(string text) => Ok(Bytes(text));

    private static DxfModel Ok(byte[] data)
    {
        var r = DxfReader.Read(data);
        r.IsOk.Should().BeTrue(r.Error);
        return r.Value!;
    }

    [Fact]
    public void Header_gives_version_units_and_layers_with_flags_and_color()
    {
        var m = Ok(File(Header("AC1015", 4), LayerTable(("Murs", -1, 1), ("Cotes", 3, 0)), ""));
        m.Version.Should().Be("AC1015");
        m.InsUnits.Should().Be(4);
        m.Layers.Select(l => (l.Name, l.Color, l.Flags)).Should().Equal(("Murs", -1, 1), ("Cotes", 3, 0));
    }

    [Fact]
    public void Missing_units_is_null_and_file_without_header_is_accepted()
    {
        Ok(File(Header(insUnits: null), "", "", Line("0", 0, 0, 1, 1))).InsUnits.Should().BeNull();
        var m = Ok(Pair(0, "SECTION") + Pair(2, "ENTITIES") + Line("0", 0, 0, 1, 1) + Pair(0, "ENDSEC") + Pair(0, "EOF"));
        m.Version.Should().Be("");
        m.Entities.Should().HaveCount(1);
    }

    [Fact]
    public void Line_circle_arc_are_read_with_layer_and_style_groups()
    {
        var m = Ok(Simple(
            Line("Murs", 1, 2, 3, 4, Pair(62, 1), Pair(6, "DASHED"), Pair(370, 50)),
            Circle("0", 5, 6, 7),
            Arc("0", 1, 1, 2, 10, 80)));
        var l = (DxfLine)m.Entities[0];
        (l.A.X, l.A.Y, l.B.X, l.B.Y).Should().Be((1, 2, 3, 4));
        (l.Layer, l.Color, l.LineType, l.Weight).Should().Be(("Murs", 1, "DASHED", 50));
        var c = (DxfCircle)m.Entities[1];
        (c.C.X, c.C.Y, c.R).Should().Be((5, 6, 7));
        var a = (DxfArc)m.Entities[2];
        (a.R, a.StartDeg, a.EndDeg).Should().Be((2, 10, 80));
        m.Entities[1].Color.Should().Be(256, "BYLAYER par défaut");
        m.Entities[1].Weight.Should().Be(-1);
    }

    [Fact]
    public void True_color_group_is_kept()
    {
        var m = Ok(Simple(Line("0", 0, 0, 1, 1, Pair(420, 0x123456))));
        m.Entities[0].TrueColor.Should().Be(0xFF123456u);
    }

    [Fact]
    public void Lwpolyline_keeps_vertices_bulges_and_closed_flag()
    {
        var m = Ok(Simple(Ent("LWPOLYLINE", Pair(8, "0"), Pair(90, 3), Pair(70, 1),
            Pair(10, 0), Pair(20, 0), Pair(42, 1), Pair(10, 10), Pair(20, 0), Pair(10, 10), Pair(20, 10))));
        var p = (DxfPolyline)m.Entities[0];
        p.Closed.Should().BeTrue();
        p.Vertices.Select(v => (v.P.X, v.P.Y, v.Bulge)).Should().Equal((0, 0, 1), (10, 0, 0), (10, 10, 0));
    }

    [Fact]
    public void Old_style_polyline_with_vertices_and_seqend_is_read_and_following_entities_survive()
    {
        var m = Ok(Simple(
            Ent("POLYLINE", Pair(8, "0"), Pair(66, 1), Pt(10, 0, 0), Pair(70, 1)),
            Ent("VERTEX", Pair(8, "0"), Pt(10, 0, 0)), Ent("VERTEX", Pair(8, "0"), Pt(10, 5, 0), Pair(42, 0.5)), Ent("VERTEX", Pair(8, "0"), Pt(10, 5, 5)),
            Ent("SEQEND", Pair(8, "0")),
            Line("0", 0, 0, 1, 1)));
        var p = (DxfPolyline)m.Entities[0];
        p.Closed.Should().BeTrue();
        p.Vertices.Select(v => (v.P.X, v.P.Y, v.Bulge)).Should().Equal((0, 0, 0), (5, 0, 0.5), (5, 5, 0));
        m.Entities.Should().HaveCount(2);
        m.Entities[1].Should().BeOfType<DxfLine>();
    }

    [Fact]
    public void Three_d_polyline_is_ignored_and_counted()
    {
        var m = Ok(Simple(Ent("POLYLINE", Pair(8, "0"), Pair(66, 1), Pair(70, 8)), Ent("VERTEX", Pt(10, 0, 0)), Ent("VERTEX", Pt(10, 1, 1)), Ent("SEQEND")));
        m.Entities.Should().BeEmpty();
        m.Ignored.Should().Contain("POLYLINE3D", 1);
    }

    [Fact]
    public void Ellipse_is_read_with_major_axis_ratio_and_parameters()
    {
        var m = Ok(Simple(Ent("ELLIPSE", Pair(8, "0"), Pt(10, 1, 2), Pt(11, 4, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 6.283185307179586))));
        var e = (DxfEllipse)m.Entities[0];
        (e.C.X, e.C.Y, e.Major.X, e.Major.Y, e.Ratio, e.StartRad).Should().Be((1, 2, 4, 0, 0.5, 0));
        e.EndRad.Should().BeApproximately(2 * Math.PI, 1e-12);
    }

    [Fact]
    public void Text_reads_height_rotation_alignment_and_uses_the_alignment_point()
    {
        var m = Ok(Simple(TextEnt("0", 1, 2, 2.5, "K1", Pair(50, 30), Pair(72, 1), Pair(73, 2), Pt(11, 7, 8))));
        var t = (DxfText)m.Entities[0];
        (t.Text, t.Height, t.RotationDeg, t.HAlign, t.VAlign).Should().Be(("K1", 2.5, 30, 1, 2));
        (t.P.X, t.P.Y).Should().Be((7, 8));
        var plain = (DxfText)Ok(Simple(TextEnt("0", 1, 2, 2.5, "K1"))).Entities[0];
        (plain.P.X, plain.P.Y, plain.HAlign, plain.VAlign).Should().Be((1, 2, 0, 0));
    }

    [Fact]
    public void Visible_attrib_is_text_and_invisible_attrib_is_ignored()
    {
        var m = Ok(Simple(
            Ent("ATTRIB", Pair(8, "0"), Pt(10, 1, 1), Pair(40, 2), Pair(1, "A"), Pair(2, "TAG")),
            Ent("ATTRIB", Pair(8, "0"), Pt(10, 1, 1), Pair(40, 2), Pair(1, "B"), Pair(2, "TAG"), Pair(70, 1))));
        m.Entities.OfType<DxfText>().Select(t => t.Text).Should().Equal("A");
        m.Ignored.Should().Contain("ATTRIB", 1);
    }

    [Fact]
    public void Mtext_is_split_in_paragraphs_with_formatting_codes_removed()
    {
        var m = Ok(Simple(Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 0), Pair(40, 2.5), Pair(71, 1), Pair(1, @"{\fArial|b0;Premier\Pdeuxième \C1;rouge}"))));
        var t = (DxfMText)m.Entities[0];
        t.Paragraphs.Should().Equal("Premier", "deuxième rouge");
        t.Attachment.Should().Be(1);
    }

    [Fact]
    public void Mtext_continuation_chunks_precede_the_final_text()
    {
        var m = Ok(Simple(Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 0), Pair(40, 2), Pair(3, "abc"), Pair(3, "def"), Pair(1, "ghi"))));
        ((DxfMText)m.Entities[0]).Paragraphs.Should().Equal("abcdefghi");
    }

    [Fact]
    public void Blocks_inserts_and_attributes_are_read()
    {
        var m = Ok(File(Header(), "", BlockSection(Block("B1", 1, 1, Line("0", 0, 0, 1, 0), Circle("0", 0, 0, 1))),
            Ent("INSERT", Pair(8, "A"), Pair(2, "b1"), Pt(10, 5, 6), Pair(41, 2), Pair(42, 3), Pair(50, 90), Pair(66, 1), Pair(70, 2), Pair(71, 3), Pair(44, 10), Pair(45, 20)),
            Ent("ATTRIB", Pair(8, "A"), Pt(10, 0, 0), Pair(40, 2), Pair(1, "V")),
            Ent("SEQEND")));
        m.Blocks.Should().ContainKey("B1");
        m.Blocks["b1"].Entities.Should().HaveCount(2);
        (m.Blocks["B1"].Base.X, m.Blocks["B1"].Base.Y).Should().Be((1, 1));
        var i = (DxfInsert)m.Entities[0];
        (i.Block, i.ScaleX, i.ScaleY, i.RotationDeg, i.Columns, i.Rows, i.ColumnSpacing, i.RowSpacing).Should().Be(("b1", 2, 3, 90, 2, 3, 10, 20));
        i.Attributes.Select(t => t.Text).Should().Equal("V");
        m.Entities.Should().HaveCount(1);
    }

    [Fact]
    public void Unsupported_entities_paper_space_and_extrusions_are_counted_not_stored()
    {
        var m = Ok(Simple(
            Ent("SPLINE", Pair(8, "0"), Pair(70, 8), Pt(10, 0, 0)),
            Ent("HATCH", Pair(8, "0")),
            Ent("MYSTERY", Pair(8, "0")),
            Line("0", 0, 0, 1, 1, Pair(67, 1)),
            Ent("CIRCLE", Pair(8, "0"), Pt(10, 0, 0), Pair(40, 1), Pair(210, 1), Pair(220, 0), Pair(230, 0)),
            Circle("0", 0, 0, 3)));
        m.Entities.Should().HaveCount(1);
        m.Ignored.Should().Contain("SPLINE", 1).And.Contain("HATCH", 1).And.Contain("MYSTERY", 1).And.Contain("LINE", 1).And.Contain("CIRCLE", 1);
    }

    [Fact]
    public void Extrusion_minus_z_flips_x_and_is_kept()
    {
        var m = Ok(Simple(Ent("ARC", Pair(8, "0"), Pt(10, 1, 1), Pair(40, 1), Pair(50, 0), Pair(51, 90), Pair(210, 0), Pair(220, 0), Pair(230, -1))));
        ((DxfArc)m.Entities[0]).FlipX.Should().BeTrue();
    }

    [Fact]
    public void Entity_after_the_end_of_the_file_marker_is_not_read()
    {
        var data = Bytes(Simple(Line("0", 0, 0, 1, 1)) + Pair(0, "SECTION") + Pair(2, "ENTITIES") + Line("0", 0, 0, 9, 9));
        Ok(data).Entities.Should().HaveCount(1);
    }

    [Fact]
    public void Unknown_sections_are_skipped()
    {
        var m = Ok(Header() + Pair(0, "SECTION") + Pair(2, "OBJECTS") + Ent("DICTIONARY", Pair(5, "C")) + Pair(0, "ENDSEC")
            + Pair(0, "SECTION") + Pair(2, "ENTITIES") + Line("0", 0, 0, 1, 1) + Pair(0, "ENDSEC") + Pair(0, "EOF"));
        m.Entities.Should().HaveCount(1);
    }

    [Theory]
    [InlineData("AC1009")]
    [InlineData("AC1015")]
    [InlineData("AC1018")]
    public void Ascii_versions_before_AC1021_decode_windows_1252(string version)
    {
        var text = File(Header(version), "", "", TextEnt("0", 0, 0, 2, "café"));
        var data = System.Text.Encoding.Latin1.GetBytes(text);   // 0xE9 = é en Windows-1252
        ((DxfText)Ok(data).Entities[0]).Text.Should().Be("café");
    }

    [Fact]
    public void Version_AC1021_and_bom_decode_utf8()
    {
        var text = File(Header("AC1027"), "", "", TextEnt("0", 0, 0, 2, "café €"));
        ((DxfText)Ok(Utf8(text)).Entities[0]).Text.Should().Be("café €");
        var bom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Utf8(File(Header("AC1015"), "", "", TextEnt("0", 0, 0, 2, "€")))).ToArray();
        ((DxfText)Ok(bom).Entities[0]).Text.Should().Be("€");
    }

    [Fact]
    public void Text_escapes_percent_codes_controls_and_bidi_are_decoded_and_cleaned()
    {
        var m = Ok(Utf8(File(Header("AC1027"), "", "",
            TextEnt("0", 0, 0, 2, @"\U+00E9 %%c25%%d %%p1 100%%%"),
            TextEnt("0", 0, 0, 2, "a\u0007b‮c​d"),
            TextEnt("0", 0, 0, 2, @"\\U+0041 \U+D800x"))));
        m.Entities.OfType<DxfText>().Select(t => t.Text).Should().Equal("é Ø25° ±1 100%", "abcd", @"\U+0041 " + "�x");
    }

    [Fact]
    public void Other_code_page_is_decoded_as_1252_and_reported()
    {
        var m = Ok(File(Header("AC1015", null, "ANSI_1251"), "", "", Line("0", 0, 0, 1, 1)));
        m.Warnings.Should().ContainSingle(w => w.Contains("ANSI_1251"));
        Ok(File(Header("AC1015", null, "ANSI_1252"), "", "", Line("0", 0, 0, 1, 1))).Warnings.Should().BeEmpty();
    }

    [Fact]
    public void Invalid_utf8_gives_replacement_characters_without_exception()
    {
        var bytes = Utf8(File(Header("AC1027"), "", "", TextEnt("0", 0, 0, 2, "a#b"))).ToArray();
        int i = Array.IndexOf(bytes, (byte)'#');
        bytes[i] = 0xFF;
        ((DxfText)Ok(bytes).Entities[0]).Text.Should().Be("a�b");
    }

    [Fact]
    public void Syntax_errors_are_refused_with_the_line_number()
    {
        var r = DxfReader.Read(Bytes(Pair(0, "SECTION") + Pair(2, "ENTITIES") + "ABC\r\nLINE\r\n"));
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("ligne 5").And.Contain("code");
        DxfReader.Read(Bytes(Pair(0, "SECTION") + Pair(2, "ENTITIES") + Line("0", 0, 0, 1, 1))).IsOk.Should().BeFalse("section non terminée");
        DxfReader.Read(Bytes("0\r\n")).IsOk.Should().BeFalse("valeur manquante");
    }

    [Fact]
    public void Empty_and_garbage_inputs_are_refused_with_a_message()
    {
        foreach (var data in new[] { Array.Empty<byte>(), Bytes("hello"), new byte[] { 0, 1, 2, 3 }, Bytes("\r\n\r\n") })
        {
            var r = DxfReader.Read(data);
            r.IsOk.Should().BeFalse();
            r.Error.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Layer_count_is_bounded_before_materializing()
    {
        var many = Enumerable.Range(0, DxfLimits.MaxLayers + 1).Select(i => ($"L{i}", 1, 0)).ToArray();
        var r = DxfReader.Read(Bytes(File(Header(), LayerTable(many), "")));
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("calques");
    }

    [Fact]
    public void Ellipse_and_mtext_with_a_tilted_extrusion_are_ignored_and_minus_z_is_flagged()
    {
        var ext = new[] { Pair(210, 1), Pair(220, 0), Pair(230, 0) };
        var m = Ok(Simple(
            Ent("ELLIPSE", new[] { Pair(8, "0"), Pt(10, 0, 0), Pt(11, 5, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 6.28) }.Concat(ext).ToArray()),
            Ent("MTEXT", new[] { Pair(8, "0"), Pt(10, 0, 0), Pair(40, 2), Pair(1, "A") }.Concat(ext).ToArray()),
            Ent("ELLIPSE", Pair(8, "0"), Pt(10, 0, 0), Pt(11, 5, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 6.28), Pair(210, 0), Pair(220, 0), Pair(230, -1)),
            Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 0), Pair(40, 2), Pair(1, "A"), Pair(210, 0), Pair(220, 0), Pair(230, -1))));
        m.Entities.Should().HaveCount(2).And.OnlyContain(e => e.FlipX);
        m.Ignored.Should().Contain("ELLIPSE", 1).And.Contain("MTEXT", 1);
    }
}
