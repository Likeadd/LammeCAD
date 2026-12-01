using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Exchange;
using Xunit;

namespace LammeCAD.Domain.Tests.Articles;

public class ImportMappingTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static string Json(string cols, string name = "p", string kind = "articles", int version = 1) =>
        "{ \"format\": \"lammecad.import-mapping\", \"version\": " + version + ", \"name\": \"" + name + "\", \"kind\": \"" + kind + "\", \"columns\": { " + cols + " } }";

    private static TabularTable T(params string[] header) =>
        new(header.ToValueList(), ValueList<TabularLine>.Empty, new TabularSource("f.csv", "csv", "utf-8", ';', null, ValueList<ImportMessage>.Empty));

    [Fact]
    public void Roundtrip()
    {
        var m = new ImportMapping("Mon profil", ExchangeKind.Articles, new ValueMap(new Dictionary<string, string> { ["Code article"] = "reference", ["Libellé"] = "designation" }));
        var back = ImportMappingCodec.TryDecode(ImportMappingCodec.Encode(m));
        back.IsOk.Should().BeTrue(back.Error);
        back.Value.Should().Be(m);
    }

    [Theory]
    [InlineData("{ \"format\": \"x\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\", \"columns\": {} }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\", \"columns\": { \"a\": \"reference\", \"a\": \"family\" } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\", \"columns\": { \"a\": \"nimportequoi\" } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"inconnu\", \"columns\": { } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"\", \"kind\": \"articles\", \"columns\": { } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"a/b\", \"kind\": \"articles\", \"columns\": { } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"CON\", \"kind\": \"articles\", \"columns\": { } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\", \"columns\": { \"a\": 3 } }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\", \"columns\": [] }")]
    [InlineData("{ \"format\": \"lammecad.import-mapping\", \"version\": 1, \"name\": \"p\", \"kind\": \"articles\" }")]
    [InlineData("not json")]
    [InlineData("")]
    public void Refuses_invalid(string json) => ImportMappingCodec.TryDecode(B(json)).IsOk.Should().BeFalse();

    [Fact]
    public void Hostile_limits()
    {
        ImportMappingCodec.TryDecode(B(new string(' ', ImportMappingCodec.MaxBytes + 1))).Error.Should().Contain("64");
        ImportMappingCodec.TryDecode(B(Json("\"a\": \"reference\"", version: 2))).Error.Should().Contain("plus récente");
        ImportMappingCodec.TryDecode(B(Json("\"a\\u0007b\": \"reference\""))).IsOk.Should().BeFalse();
        ImportMappingCodec.TryDecode(B(Json("\"" + new string('x', 4097) + "\": \"reference\""))).IsOk.Should().BeFalse();
        var deep = Json("\"a\": \"reference\"").Replace("\"columns\"", "\"z\": " + new string('[', 9) + new string(']', 9) + ", \"columns\"");
        ImportMappingCodec.TryDecode(B(deep)).IsOk.Should().BeFalse();
        var many = string.Join(",", Enumerable.Range(0, ImportMappingCodec.MaxColumns + 1).Select(i => "\"h" + i + "\": \"family\""));
        ImportMappingCodec.TryDecode(B(Json(many))).IsOk.Should().BeFalse();
        ImportMappingCodec.TryDecode(B(Json("\"a\": \"reference\""))).IsOk.Should().BeTrue();
    }

    [Fact]
    public void Exact_depth_bound_and_utf8_bom()
    {
        string Deep(int n) => Json("\"a\": \"reference\"").Replace("\"columns\"", "\"z\": " + new string('[', n) + new string(']', n) + ", \"columns\"");
        ImportMappingCodec.TryDecode(B(Deep(ImportMappingCodec.MaxDepth - 1))).IsOk.Should().BeTrue();
        ImportMappingCodec.TryDecode(B(Deep(ImportMappingCodec.MaxDepth))).IsOk.Should().BeFalse();
        var withBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(B(Json("\"a\": \"reference\""))).ToArray();
        ImportMappingCodec.TryDecode(withBom).IsOk.Should().BeTrue();
    }

    [Fact]
    public void Ten_thousand_byte_mutations_never_throw()
    {
        var seed = ImportMappingCodec.Encode(new ImportMapping("p", ExchangeKind.Articles, new ValueMap(new Dictionary<string, string> { ["Code"] = "reference", ["Prix HT"] = "price" })));
        var rnd = new Random(42);
        for (int i = 0; i < 10_000; i++)
        {
            var b = (byte[])seed.Clone();
            for (int k = rnd.Next(1, 4); k > 0; k--) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
            if (rnd.Next(5) == 0) Array.Resize(ref b, rnd.Next(b.Length));
            ImportMappingCodec.TryDecode(b);
        }
    }

    [Fact]
    public void Apply_maps_folded_headers_and_reports_missing_ones()
    {
        var m = new ImportMapping("p", ExchangeKind.Articles, new ValueMap(new Dictionary<string, string> { ["Code Article"] = "reference", ["Libellé"] = "designation", ["Absent"] = "family" }));
        var r = m.Apply(T("code article", "LIBELLE", "Autre"));
        r.Overrides[ExchangeText.Fold("code article")].Should().Be("reference");
        r.Overrides[ExchangeText.Fold("Libelle")].Should().Be("designation");
        r.Overrides.Count.Should().Be(2);
        r.MissingHeaders.Should().Equal("Absent");
    }

    [Fact]
    public void Apply_never_overrides_manual_mapping()
    {
        var m = new ImportMapping("p", ExchangeKind.Articles, new ValueMap(new Dictionary<string, string> { ["Code"] = "reference" }));
        var manual = new ValueMap(new Dictionary<string, string> { [ExchangeText.Fold("Code")] = "family" });
        m.Apply(T("Code"), manual).Overrides[ExchangeText.Fold("Code")].Should().Be("family");
    }

    [Theory]
    [InlineData("ok", true)] [InlineData("Mon profil 2", true)] [InlineData("", false)] [InlineData("a:b", false)] [InlineData("a|b", false)]
    [InlineData("LPT1", false)] [InlineData("nul", false)] [InlineData("a\tb", false)] [InlineData("point.", false)] [InlineData(" lead", false)]
    public void Name_rules(string name, bool ok)
    {
        if (ok) ImportMappingCodec.CheckName(name).Should().BeNull();
        else ImportMappingCodec.CheckName(name).Should().NotBeNull();
    }

    [Fact]
    public void Name_longer_than_64_is_refused() => ImportMappingCodec.CheckName(new string('a', 65)).Should().NotBeNull();
}
