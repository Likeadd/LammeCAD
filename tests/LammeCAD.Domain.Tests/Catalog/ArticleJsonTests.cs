using System.Text.Json;
using FsCheck;
using FsCheck.Xunit;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Articles;

public class ArticleJsonTests
{
    private const string Head = "{ \"format\": \"lammecad-articles/1\", \"currency\": \"EUR\", \"articles\": ";

    [Fact]
    public void Golden_catalog_round_trips_and_is_written_sorted()
    {
        var file = new ArticleFile { Currency = "EUR", Articles = Cat().All.Reverse().ToValueList() };
        var json = ArticleJson.Write(file);
        var back = ArticleJson.Parse(json);
        back.Articles.Should().Equal(Cat().All);
        back.Currency.Should().Be("EUR");
        ArticleJson.Write(back).Should().Be(json);
        json.Should().Contain("\"unit\": \"Meter\"").And.Contain("\"role\": \"Coil\"").And.NotContain("\"key\"");
    }

    [Fact]
    public void Lenient_syntax_is_accepted()
    {
        var f = ArticleJson.Parse("""
            // catalogue
            { "FORMAT": "lammecad-articles/1", "articles": [
                { "reference": "A", "price": 1.5, "unit": "meter", "size": { "width": 1, "height": 2, "depth": 3 }, "unknownField": 1, },
            ], }
            """);
        f.Articles.Single().Should().Match<Article>(a => a.Price == 1.5m && a.Unit == ArticleUnit.Meter && a.Size == new Dimensions(1, 2, 3));
    }

    public static TheoryData<string, string> Hostile => new()
    {
        { "{ \"articles\": [] }", "format absent" },
        { "{ \"format\": \"lammecad-articles/2\", \"articles\": [] }", "format inconnu" },
        { Head + "[ { \"reference\": \"A\", \"reference\": \"B\" } ] }", "propriété en double" },
        { Head + "[ { \"reference\": \"A\", \"characteristics\": { \"U\": \"1\", \"u\": \"2\" } } ] }", "caractéristique en double" },
        { Head + "[ { \"reference\": \"a\" }, { \"reference\": \"A \" } ] }", "référence en double" },
        { Head + "[ { \"reference\": \"A\", \"unit\": 1 } ] }", "énumération entière" },
        { Head + "[ { \"reference\": \"A\", \"price\": NaN } ] }", "NaN" },
        { Head + "[ { \"reference\": \"A\", \"weight\": 1e400 } ] }", "nombre infini" },
        { Head + "[ { \"reference\": \"A\", \"price\": 1e40 } ] }", "décimal hors bornes" },
        { Head + "[ { \"reference\": \"A\", \"price\": \"12\" } ] }", "nombre en texte" },
        { Head + "[ { \"reference\": \"A\", \"price\": -3 } ] }", "prix négatif" },
        { Head + "[ { \"reference\": \"A\", \"datasheetUrl\": \"file:///c:/x.exe\" } ] }", "URL locale" },
        { Head + "[ { \"reference\": \"A\", \"channels\": [ { \"id\": \"c\", \"role\": \"Bogus\" } ] } ] }", "rôle inconnu" },
        { Head + "[ { \"reference\": \"A\", \"channels\": [ { \"id\": \"c\", \"symbolKey\": \"k\", \"count\": 0 } ] } ] }", "canal vide" },
        { Head + "[ { \"designation\": \"sans référence\" } ] }", "référence absente" },
        { Head + "[ null ] }", "article nul" },
        { Head + "[ { \"reference\": \"A\" ", "JSON tronqué" },
        { "{ \"format\": \"lammecad-articles/1\", \"currency\": \"€\", \"articles\": [] }", "devise" },
        { "null", "nul" },
        { Head + "[ { \"reference\": \"A\", \"$type\": \"System.IO.File\" } ] }", "métadonnée de type ignorée sans effet" },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_files_are_rejected_with_JsonException(string json, string why)
    {
        if (why.StartsWith("métadonnée", StringComparison.Ordinal))
        {
            ArticleJson.Parse(json).Articles.Single().Reference.Should().Be("A", why);
            return;
        }
        FluentActions.Invoking(() => ArticleJson.Parse(json)).Should().Throw<JsonException>(why);
    }

    [Fact]
    public void Oversized_and_deeply_nested_inputs_are_rejected_before_deserialization()
    {
        FluentActions.Invoking(() => ArticleJson.Parse(new string(' ', ArticleJson.MaxInputLength + 1))).Should().Throw<JsonException>();
        var deep = Head + "[ { \"reference\": \"A\", \"x\": " + new string('[', 100) + new string(']', 100) + " } ] }";
        FluentActions.Invoking(() => ArticleJson.Parse(deep)).Should().Throw<JsonException>();
    }

    private static readonly string[] Words = { "", "a", "É", "Contacteur", "x y", "10", "-", "ß" };

    internal static Article RandomArticle(Random r, int i) => new()
    {
        Reference = $"R{i}-{Words[r.Next(Words.Length)]}".Trim(),
        Manufacturer = Words[r.Next(Words.Length)],
        Designation = string.Concat(Enumerable.Range(0, r.Next(4)).Select(_ => Words[r.Next(Words.Length)])),
        Unit = r.Next(2) == 0 ? ArticleUnit.Piece : ArticleUnit.Meter,
        Price = r.Next(3) == 0 ? null : Math.Round((decimal)r.NextDouble() * 1000, r.Next(5)),
        Weight = r.Next(2) == 0 ? null : r.NextDouble() * 10,
        Size = r.Next(2) == 0 ? null : new Dimensions(r.Next(100), r.NextDouble(), 0),
        DatasheetUrl = r.Next(2) == 0 ? "" : $"https://example.org/{i}.pdf",
        Characteristics = Enumerable.Range(0, r.Next(3)).Aggregate(ValueMap.Empty, (m, k) => m.With("k" + k, Words[r.Next(Words.Length)])),
        SymbolKeys = Enumerable.Range(0, r.Next(3)).Select(k => "iec.k" + k).ToValueList(),
        Channels = Enumerable.Range(0, r.Next(3)).Select(k => new ArticleChannel("c" + k, r.Next(2) == 0 ? "k.no" : "", r.Next(2) == 0 ? SymbolRole.ContactNo : null, r.Next(1, 4)))
            .Where(c => c.SymbolKey.Length > 0 || c.Role != null).ToValueList(),
        Accessories = r.Next(2) == 0 ? default : ValueList.Of(new ArticleAccessory("ACC" + i, r.Next(1, 5))),
        Obsolete = r.Next(4) == 0,
        Replacement = r.Next(4) == 0 ? "NEW" + i : "",
        Updated = r.Next(2) == 0 ? null : Day.AddMinutes(r.Next(100000)),
    };

    [Property(MaxTest = 100)]
    public Property Random_catalogs_round_trip_without_loss(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var arts = Enumerable.Range(0, r.Next(0, 20)).Select(i => RandomArticle(r, i)).ToList();
        var back = ArticleJson.Parse(ArticleJson.Write(new ArticleFile { Articles = arts.ToValueList() }));
        return back.Articles.SequenceEqual(arts.OrderBy(a => a.Key, StringComparer.Ordinal)).Label($"graine {graine.Item}");
    }
}
