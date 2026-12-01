using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Dxf;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Spec P15 L5-c critères X7 et X8 : entrée non fiable (bornes avant allocation, refus intégral, jamais d'exception).</summary>
public class DxfReaderHostileTests
{
    private static string Refused(byte[] data)
    {
        var r = DxfReader.Read(data);
        r.IsOk.Should().BeFalse("fichier hostile accepté");
        r.Error.Should().NotBeNullOrWhiteSpace();
        return r.Error!;
    }

    private static string Refused(string text) => Refused(Bytes(text));

    [Fact]
    public void X7_file_over_32_mib_is_refused_before_any_analysis()
    {
        var big = new byte[(33 * 1024 * 1024)];
        Refused(big).Should().Contain("32 Mio");
    }

    [Fact]
    public void X7_line_over_2049_characters_is_refused_with_its_number()
    {
        Refused(Simple(TextEnt("0", 0, 0, 2, new string('a', 3000)))).Should().Contain("ligne").And.Contain("2049");
        Refused(Simple(TextEnt("0", 0, 0, 2, new string('a', 2050)))).Should().Contain("2049");
        var ok = DxfReader.Read(Bytes(Simple(TextEnt("0", 0, 0, 2, new string('a', 2000)))));
        ok.IsOk.Should().BeTrue(ok.Error);
    }

    [Fact]
    public void X7_group_code_out_of_range_or_not_an_integer_is_refused()
    {
        Refused(Pair(0, "SECTION") + Pair(2, "ENTITIES") + "9999\r\nx\r\n0\r\nENDSEC\r\n0\r\nEOF\r\n").Should().Contain("9999");
        Refused(Pair(0, "SECTION") + Pair(2, "ENTITIES") + "1072\r\nx\r\n").Should().Contain("1072");
        Refused(Pair(0, "SECTION") + Pair(2, "ENTITIES") + "-5\r\nx\r\n");
        Refused(Pair(0, "SECTION") + Pair(2, "ENTITIES") + "99999999999\r\nx\r\n");
        DxfReader.Read(Bytes(Pair(0, "SECTION") + Pair(2, "ENTITIES") + Pair(0, "SPLINE") + "1071\r\nx\r\n0\r\nENDSEC\r\n0\r\nEOF\r\n")).IsOk.Should().BeTrue("1071 est admis");
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("nan")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e300")]
    [InlineData("-1e300")]
    [InlineData("1000000001")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1,5")]
    [InlineData("0x10")]
    public void X7_non_finite_oversized_or_malformed_numbers_are_refused(string number)
    {
        var f = Simple(Ent("LINE", Pair(8, "0"), Pair(10, number), Pair(20, "0"), Pair(11, "1"), Pair(21, "1")));
        Refused(f).Should().Contain("ligne");
        DxfReader.Read(Bytes(Simple(Ent("LINE", Pair(8, "0"), Pair(10, "1000000000"), Pair(20, "0"), Pair(11, "1"), Pair(21, "1"))))).IsOk.Should().BeTrue("1e9 admis");
    }

    [Fact]
    public void X7_self_referencing_block_is_refused()
    {
        Refused(File(Header(), "", BlockSection(Block("A", 0, 0, Insert("0", "A", 0, 0))), Insert("0", "A", 0, 0))).Should().Contain("circulaire");
        Refused(File(Header(), "", BlockSection(Block("A", 0, 0, Insert("0", "B", 0, 0)), Block("B", 0, 0, Insert("0", "a", 0, 0))), Insert("0", "A", 0, 0))).Should().Contain("circulaire");
    }

    private static string Chain(int levels, string? entry = null)
    {
        var blocks = new List<string>();
        for (int i = 1; i <= levels; i++)
            blocks.Add(Block("B" + i, 0, 0, i < levels ? Insert("0", "B" + (i + 1), 1, 0) : Line("0", 0, 0, 1, 1)));
        return File(Header(), "", BlockSection(blocks.ToArray()), Insert("0", entry ?? "B1", 0, 0));
    }

    [Fact]
    public void X7_block_nesting_over_8_levels_is_refused_and_8_is_accepted()
    {
        Refused(Chain(10)).Should().Contain("8 niveaux");
        Refused(Chain(9)).Should().Contain("8 niveaux");
        DxfReader.Read(Bytes(Chain(8))).IsOk.Should().BeTrue();
        DxfReader.Read(Bytes(Chain(1))).IsOk.Should().BeTrue();
    }

    [Fact]
    public void X7_deep_chain_of_3000_blocks_does_not_overflow_the_stack()
    {
        var sb = new StringBuilder();
        for (int i = 1; i <= 3000; i++) sb.Append(Block("B" + i, 0, 0, Insert("0", "B" + (i + 1), 1, 0)));
        Refused(File(Header(), "", BlockSection(sb.ToString()), Insert("0", "B1", 0, 0))).Should().Contain("8 niveaux");
    }

    [Fact]
    public void X7_insert_100_by_100_by_100_expansion_is_refused_before_being_expanded()
    {
        var leaf = Block("L", 0, 0, Line("0", 0, 0, 1, 1));
        var mid = Block("M", 0, 0, Ent("INSERT", Pair(8, "0"), Pair(2, "L"), Pt(10, 0, 0), Pair(70, 100), Pair(44, 1)));
        var top = Block("T", 0, 0, Ent("INSERT", Pair(8, "0"), Pair(2, "M"), Pt(10, 0, 0), Pair(70, 100), Pair(44, 1)));
        var f = File(Header(), "", BlockSection(leaf, mid, top), Ent("INSERT", Pair(8, "0"), Pair(2, "T"), Pt(10, 0, 0), Pair(70, 100), Pair(44, 1)));
        Refused(f).Should().Contain("20000");
        // le même fichier sans le dernier niveau (10 000 entités) est admis
        var small = File(Header(), "", BlockSection(leaf, mid), Ent("INSERT", Pair(8, "0"), Pair(2, "M"), Pt(10, 0, 0), Pair(70, 100), Pair(44, 1)));
        DxfReader.Read(Bytes(small)).IsOk.Should().BeTrue();
    }

    [Fact]
    public void X7_array_of_more_than_1000_cells_is_refused()
    {
        var f = File(Header(), "", BlockSection(Block("L", 0, 0, Line("0", 0, 0, 1, 1))),
            Ent("INSERT", Pair(8, "0"), Pair(2, "L"), Pt(10, 0, 0), Pair(70, 100), Pair(71, 11)));
        Refused(f).Should().Contain("1000");
        DxfReader.Read(Bytes(File(Header(), "", BlockSection(Block("L", 0, 0, Line("0", 0, 0, 1, 1))),
            Ent("INSERT", Pair(8, "0"), Pair(2, "L"), Pt(10, 0, 0), Pair(70, 100), Pair(71, 10))))).IsOk.Should().BeTrue("1000 cellules admises");
    }

    [Fact]
    public void X7_integer_overflow_in_array_counts_does_not_wrap()
    {
        var f = File(Header(), "", BlockSection(Block("L", 0, 0, Line("0", 0, 0, 1, 1))),
            Ent("INSERT", Pair(8, "0"), Pair(2, "L"), Pt(10, 0, 0), Pair(70, int.MaxValue), Pair(71, int.MaxValue)));
        Refused(f).Should().Contain("cellules");
    }

    [Fact]
    public void X7_more_than_20000_entities_are_refused_not_truncated()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 20_001; i++) sb.Append(Line("0", i, 0, i, 1));
        Refused(Simple(sb.ToString())).Should().Contain("20000");
        sb.Length = 0;
        for (int i = 0; i < 20_000; i++) sb.Append(Line("0", i, 0, i, 1));
        var ok = DxfReader.Read(Bytes(Simple(sb.ToString())));
        ok.IsOk.Should().BeTrue(ok.Error);
        ok.Value!.Entities.Should().HaveCount(20_000);
    }

    [Fact]
    public void X7_polyline_with_more_than_10000_vertices_is_refused()
    {
        var sb = new StringBuilder();
        sb.Append(Pair(0, "LWPOLYLINE")).Append(Pair(8, "0"));
        for (int i = 0; i < 10_001; i++) sb.Append(Pair(10, i)).Append(Pair(20, 0));
        Refused(Simple(sb.ToString())).Should().Contain("10000");
        sb.Length = 0;
        sb.Append(Pair(0, "POLYLINE")).Append(Pair(8, "0")).Append(Pair(66, 1));
        for (int i = 0; i < 10_001; i++) sb.Append(Pair(0, "VERTEX")).Append(Pair(10, i)).Append(Pair(20, 0));
        sb.Append(Pair(0, "SEQEND"));
        Refused(Simple(sb.ToString())).Should().Contain("10000");
    }

    [Fact]
    public void X7_mtext_over_4096_characters_is_refused()
    {
        var chunks = string.Concat(Enumerable.Range(0, 20).Select(_ => Pair(3, new string('x', 250))));
        Refused(Simple(Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 0), Pair(40, 2), chunks, Pair(1, "fin")))).Should().Contain("4096");
    }

    [Fact]
    public void X7_more_than_4_million_pairs_are_refused()
    {
        var sb = new StringBuilder(1 << 25);
        sb.Append(Pair(0, "SECTION")).Append(Pair(2, "ENTITIES")).Append(Pair(0, "SPLINE"));
        for (int i = 0; i < DxfLimits.MaxPairs; i++) sb.Append("10\n1\n");
        var bytes = Bytes(sb.ToString());
        bytes.Length.Should().BeLessThan((int)DxfLimits.MaxFileBytes);
        Refused(bytes).Should().Contain("4000000");
    }

    [Fact]
    public void X7_binary_dxf_and_proprietary_binary_signatures_give_the_conversion_message()
    {
        var binary = Bytes("AutoCAD Binary DXF\r\n\u001a\0").Concat(new byte[] { 0, 1, 2, 3 }).ToArray();
        Refused(binary).Should().Contain("binaire").And.Contain("DXF ASCII");
        var proprietary = Bytes("AC1015").Concat(new byte[200]).ToArray();
        var msg = Refused(proprietary);
        msg.Should().Be(DxfReader.ProprietaryBinaryMessage);
        msg.Should().Contain("DXF ASCII").And.Contain("licence");
        DxfReader.DetectRefusedFormat(Bytes("  0\r\nSECTION")).Should().BeNull();
    }

    [Fact]
    public void X7_unterminated_structures_are_refused()
    {
        Refused(Pair(0, "SECTION") + Pair(2, "BLOCKS") + Pair(0, "BLOCK") + Pair(2, "A"));
        Refused(Pair(0, "SECTION") + Pair(2, "BLOCKS") + Pair(0, "BLOCK") + Pair(2, "A") + Pair(0, "ENDSEC"));
        Refused(Pair(0, "SECTION") + Pair(2, "TABLES") + Pair(0, "TABLE"));
        Refused(Pair(0, "SECTION") + Pair(2, "HEADER") + Pair(9, "$ACADVER"));
        Refused(Pair(0, "SECTION"));
        Refused(Pair(0, "FOO") + Pair(0, "EOF"));
        Refused(File(Header(), "", BlockSection(Block("A", 0, 0), Block("a", 0, 0))));
    }

    [Fact]
    public void X7_many_distinct_unknown_types_keep_the_counter_bounded()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 5000; i++) sb.Append(Ent("TYPE" + i, Pair(8, "0")));
        sb.Append(Line("0", 0, 0, 1, 1));
        var r = DxfReader.Read(Bytes(Simple(sb.ToString())));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Ignored.Count.Should().BeLessThanOrEqualTo(DxfLimits.MaxIgnoredKinds + 1);
        r.Value.Ignored.Values.Sum().Should().Be(5000);
    }

    private static byte[] Sample()
    {
        var f = File(Header("AC1015", 4), LayerTable(("Murs", 1, 0), ("A", -3, 1)),
            BlockSection(Block("IN", 0, 0, Line("A", 0, 0, 1, 0)), Block("OUT", 1, 1, Insert("0", "IN", 5, 0, 1, 1, 15), Circle("0", 0, 0, 1))),
            Line("Murs", 0, 0, 10, 5, Pair(62, 1), Pair(6, "DASHED")),
            Ent("LWPOLYLINE", Pair(8, "A"), Pair(90, 3), Pair(70, 1), Pair(10, 0), Pair(20, 0), Pair(42, 0.5), Pair(10, 10), Pair(20, 0), Pair(10, 10), Pair(20, 10)),
            Ent("POLYLINE", Pair(8, "A"), Pair(66, 1), Pt(10, 0, 0), Pair(70, 1)), Ent("VERTEX", Pt(10, 0, 0)), Ent("VERTEX", Pt(10, 5, 0), Pair(42, 1)), Ent("VERTEX", Pt(10, 5, 5)), Ent("SEQEND"),
            Circle("0", 5, 5, 3), Arc("0", 0, 0, 10, 10, 80),
            Ent("ELLIPSE", Pair(8, "0"), Pt(10, 20, 20), Pt(11, 10, 0), Pair(40, 0.5), Pair(41, 0), Pair(42, 6.28)),
            TextEnt("0", 1, 2, 2.5, "K1 %%c25 \\U+00E9", Pair(50, 30), Pair(72, 1), Pair(73, 2), Pt(11, 7, 8)),
            Ent("MTEXT", Pair(8, "0"), Pt(10, 0, 50), Pair(40, 2), Pair(71, 7), Pair(1, @"{\fArial|b0;A}\PB\S1^2;")),
            Insert("Murs", "OUT", 100, 0, 2, 2, 90, Pair(66, 1), Pair(70, 2), Pair(44, 3)), Ent("ATTRIB", Pair(8, "0"), Pt(10, 1, 1), Pair(40, 2), Pair(1, "V")), Ent("SEQEND"),
            Ent("SPLINE", Pair(8, "0")), Ent("HATCH", Pair(8, "0"), Pair(67, 1)));
        return Bytes(f);
    }

    [Fact]
    public void X8_ten_thousand_byte_mutations_never_throw_in_the_reader_or_the_planner()
    {
        var baseData = Sample();
        DxfReader.Read(baseData).IsOk.Should().BeTrue("le fichier de départ est valide");
        var rnd = new Random(20261122);
        var folio = new Folio { Id = EntityId.New() };
        var doc = new List<Entity> { new ProjectInfo { Id = EntityId.New() }, folio };
        int ok = 0, refused = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var d = (byte[])baseData.Clone();
            int edits = 1 + rnd.Next(4);
            for (int k = 0; k < edits; k++)
            {
                int pos = rnd.Next(d.Length);
                switch (rnd.Next(5))
                {
                    case 0: d[pos] = (byte)rnd.Next(256); break;
                    case 1: d[pos] = (byte)"0123456789-.eE+ NIaAn\r\n"[rnd.Next(23)]; break;
                    case 2: d[pos] ^= (byte)(1 << rnd.Next(8)); break;
                    case 3: d[pos] = 0; break;
                    default: d[pos] = (byte)'\n'; break;
                }
            }
            if (rnd.Next(10) == 0) Array.Resize(ref d, rnd.Next(1, d.Length));   // troncature
            var r = DxfReader.Read(d);
            if (!r.IsOk) { refused++; r.Error.Should().NotBeNullOrWhiteSpace(); continue; }
            ok++;
            foreach (var o in new[] { new DxfImportOptions(folio.Id), new DxfImportOptions(null, DxfPlacement.Scale, 1, new LammeCAD.Domain.Geometry.Point2(0, 297)) })
            {
                var plan = DxfImportPlanner.Plan(r.Value!, doc, o, new Guid(i, 0, 0, new byte[8]));
                if (plan.IsRefused) plan.Added.Should().BeEmpty();
                else
                    foreach (var e in plan.Added.OfType<GraphicShape>())
                        e.Points.Should().OnlyContain(p => double.IsFinite(p.X) && double.IsFinite(p.Y));
            }
        }
        (ok + refused).Should().Be(10_000);
        refused.Should().BeGreaterThan(0);
        ok.Should().BeGreaterThan(0, "certaines mutations restent valides");
    }


    [Fact]
    public void X8_every_truncation_of_a_valid_file_is_handled()
    {
        var baseData = Sample();
        for (int n = 0; n < baseData.Length; n += 7)
        {
            var r = DxfReader.Read(baseData.AsSpan(0, n));
            if (r.IsOk) r.Value.Should().NotBeNull();
            else r.Error.Should().NotBeNullOrWhiteSpace();
        }
    }
}
