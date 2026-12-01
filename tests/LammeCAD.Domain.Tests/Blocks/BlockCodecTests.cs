using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tests.Clipboard;
using Xunit;

namespace LammeCAD.Domain.Tests.Blocks;

/// <summary>Spec P14 § 5 (L4-c) : enveloppe <c>lammecad.block</c>, C1 aller-retour, C5 entrées hostiles (I14).</summary>
public class BlockCodecTests
{
    internal static BlockHeader Header(string name = "Demarreur") =>
        new(name, "Depart moteur", "Moteurs", new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero));

    internal static Block Sample(int seed = 1, int n = 6) => new(Header(), ClipboardCodecTests.Sample(seed, n));

    private static string Json(Block b) => Encoding.UTF8.GetString(BlockCodec.Encode(b));
    private static Result<Block, string> Decode(string json) => BlockCodec.TryDecode(Encoding.UTF8.GetBytes(json));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 6)]
    [InlineData(3, 30)]
    public void C1_encode_decode_round_trip_is_lossless(int seed, int n)
    {
        var b = Sample(seed, n == 0 ? 1 : n);
        var r = BlockCodec.TryDecode(BlockCodec.Encode(b));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value!.Should().Be(b);
        r.Value!.Fragment.Items.Should().Equal(b.Fragment.Items);
    }

    [Fact]
    public void Envelope_carries_format_version_header_and_a_complete_fragment_envelope()
    {
        var json = Json(Sample());
        json.Should().StartWith("{\"format\":\"lammecad.block\",\"version\":1,\"header\":{");
        json.Should().Contain("\"fragment\":{\"format\":\"lammecad.fragment\"");
        BlockCodec.EnvelopeFormat.Should().Be("lammecad.block");
        BlockCodec.MaxBytes.Should().Be(ClipboardCodec.MaxBytes + 64 * 1024);
    }

    [Fact]
    public void Encode_is_deterministic()
    {
        var b = Sample(4, 8);
        BlockCodec.Encode(b).Should().Equal(BlockCodec.Encode(b));
    }

    [Fact]
    public void Offset_dates_are_normalised_to_utc_and_still_equal()
    {
        var b = Sample() with { Header = Header() with { CreatedUtc = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)) } };
        var r = BlockCodec.TryDecode(BlockCodec.Encode(b));
        r.Value!.Header.CreatedUtc.Offset.Should().Be(TimeSpan.Zero);
        r.Value!.Header.CreatedUtc.Should().Be(b.Header.CreatedUtc);
    }

    // ---------- C5 : entrées hostiles ----------

    [Fact]
    public void C5_oversized_input_is_refused_before_parsing() =>
        BlockCodec.TryDecode(new byte[BlockCodec.MaxBytes + 1]).Error.Should().Contain("volumineux");

    [Fact]
    public void C5_five_mebibytes_are_refused()
    {
        var pad = new string('a', 5 * 1024 * 1024);
        Decode("{\"format\":\"lammecad.block\",\"version\":1,\"pad\":\"" + pad + "\"}").IsOk.Should().BeFalse();
    }

    [Fact]
    public void C5_invalid_utf8_and_garbage_are_refused()
    {
        BlockCodec.TryDecode(new byte[] { 0x7B, 0xFF, 0x7D }).Error.Should().Contain("UTF-8");
        Decode("pas du json").Error.Should().Contain("illisible");
        Decode("[]").Error.Should().Contain("enveloppe");
        Decode("{}").Error.Should().Contain("format");
        Decode("{\"format\":\"autre\",\"version\":1}").Error.Should().Contain("format");
    }

    [Fact]
    public void C5_version_two_has_a_dedicated_message_and_other_versions_are_unsupported()
    {
        var json = Json(Sample());
        Decode(json.Replace("\"version\":1", "\"version\":2")).Error.Should().Contain("plus récente");
        Decode(json.Replace("\"version\":1", "\"version\":0")).Error.Should().Contain("non prise en charge");
        Decode("{\"format\":\"lammecad.block\"}").Error.Should().Contain("version");
        Decode(json.Replace("\"version\":1", "\"version\":\"1\"")).Error.Should().Contain("version");
    }

    [Fact]
    public void C5_depth_limit_is_refused()
    {
        var deep = "{\"format\":\"lammecad.block\",\"version\":1,\"x\":" + new string('[', 40) + new string(']', 40) + "}";
        Decode(deep).IsOk.Should().BeFalse();
    }

    [Fact]
    public void C5_header_of_65_characters_is_refused_and_64_accepted()
    {
        BlockCodec.TryDecode(BlockCodec.Encode(Sample() with { Header = Header(new string('n', 64)) })).IsOk.Should().BeTrue();
        var json = Json(Sample()).Replace("\"Name\":\"Demarreur\"", "\"Name\":\"" + new string('n', 65) + "\"")
            .Replace("\"name\":\"Demarreur\"", "\"name\":\"" + new string('n', 65) + "\"");
        var r = Decode(json);
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("nom");
    }

    [Theory]
    [InlineData("name", "", "nom")]
    [InlineData("name", "   ", "nom")]
    [InlineData("name", "a\\u0007b", "contrôle")]
    [InlineData("category", "c\\u0000", "contrôle")]
    [InlineData("description", "d\\u001b", "contrôle")]
    public void C5_header_text_rules_are_enforced(string field, string value, string expected)
    {
        var json = Json(Sample());
        var at = json.IndexOf("\"" + field + "\":\"", StringComparison.Ordinal) + field.Length + 4;
        var end = json.IndexOf('"', at);
        var r = Decode(json[..at] + value + json[end..]);
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain(expected);
    }

    [Fact]
    public void C5_long_category_and_description_are_refused()
    {
        var json = Json(Sample());
        Decode(json.Replace("Moteurs", new string('c', 65))).Error.Should().Contain("catégorie");
        Decode(json.Replace("Depart moteur", new string('d', 1025))).Error.Should().Contain("description");
    }

    [Fact]
    public void C5_missing_or_wrongly_typed_header_and_date_are_refused()
    {
        var json = Json(Sample());
        Decode(json.Replace("\"header\":", "\"entete\":")).Error.Should().Contain("en-tête");
        Decode(System.Text.RegularExpressions.Regex.Replace(json, "\"createdUtc\":\"[^\"]*\"", "\"createdUtc\":\"hier\"")).Error.Should().Contain("date");
        Decode(json.Replace("\"name\":\"Demarreur\"", "\"name\":12")).Error.Should().Contain("nom");
    }

    [Fact]
    public void C5_fragment_over_5000_entities_is_refused_by_the_clipboard_codec_rules()
    {
        var f = ClipboardCodecTests.Sample(3, 1);
        var many = Enumerable.Range(0, ClipboardCodec.MaxItems + 1)
            .Select(i => (FolioEntity)new TextItem { Id = EntityId.New(), FolioId = EntityId.New(), Text = "x" }).ToValueList();
        var r = BlockCodec.TryDecode(BlockCodec.Encode(new Block(Header(), f with { Items = many })));
        r.IsOk.Should().BeFalse();
        r.Error.Should().Contain("5000");
    }

    [Fact]
    public void C5_non_finite_numbers_in_the_fragment_are_refused()
    {
        var json = Json(Sample());
        Decode(json.Replace("\"SourceGridSpacing\":5", "\"SourceGridSpacing\":1e400")).IsOk.Should().BeFalse();
        Decode(json.Replace("\"SourceGridSpacing\":5", "\"SourceGridSpacing\":\"NaN\"")).IsOk.Should().BeFalse();
    }

    [Fact]
    public void C5_fragment_missing_or_not_an_object_is_refused()
    {
        var json = Json(Sample());
        Decode(json.Replace("\"fragment\":{", "\"autre\":{")).Error.Should().Contain("fragment");
        Decode("{\"format\":\"lammecad.block\",\"version\":1,\"header\":{\"name\":\"a\",\"description\":\"\",\"category\":\"\",\"createdUtc\":\"2026-01-01T00:00:00Z\"},\"fragment\":3}")
            .Error.Should().Contain("fragment");
    }

    [Fact]
    public void C5_encode_refuses_an_invalid_header()
    {
        var act = () => BlockCodec.Encode(Sample() with { Header = Header("") });
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void C5_ten_thousand_byte_mutations_never_throw()
    {
        var good = BlockCodec.Encode(Sample(7, 10));
        var rnd = new System.Random(20261121);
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
            Result<Block, string> r = default;
            var act = () => { r = BlockCodec.TryDecode(data); };
            act.Should().NotThrow();
            if (r.IsOk) accepted++; else r.Error.Should().NotBeNullOrWhiteSpace();
        }
        accepted.Should().BeLessThan(10_000);
    }
}
