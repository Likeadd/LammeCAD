using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Cables;

/// <summary>Spec P12 § 7 : longueur indicative des fils (Manhattan entre centres d'emprise + 2 × réserve), test doré calculé à la main.</summary>
public class WireLengthsTests
{
    private static EntityId I(int n) => LayoutKit.Id(n);
    private static readonly EntityId Folio = I(2);

    private static InMemorySymbolCatalog Symbols() => new(new[]
    {
        new SymbolDefinition
        {
            Key = "d", Role = SymbolRole.Generic, FunctionLetter = "K",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
        new SymbolDefinition
        {
            Key = "x", Role = SymbolRole.Terminal, FunctionLetter = "X",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
            InternalLinks = ValueList.Of(new InternalLink { Pins = ValueList.Of("1", "2") }),
        },
    });

    private static Wire W(int id, params (double X, double Y)[] p) => new() { Id = I(id), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>
    /// K1 (50 ; 50), K2 (100 ; 50), K3 (150 ; 50), K4 (200 ; 50) ; K1:2–K2:2, K2:1–K3:1, K3:2–K4:2. Implantation (plaque, armoire 1) :
    /// K1 en (100 ; 100) 40 × 80 → centre (120 ; 140) ; K2 en (200 ; 100) 50 × 80 → (225 ; 140) ; K3 en (200 ; 300) 40 × 60 → (220 ; 330) ; K4 non placé.
    /// </summary>
    private static List<Entity> Scene(Action<List<Entity>>? tweak = null)
    {
        var enc = LayoutKit.Cabinet();
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc };
        for (int k = 1; k <= 4; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(W(22, (100, 45), (100, 30), (150, 30), (150, 45)));
        es.Add(W(23, (150, 55), (150, 70), (200, 70), (200, 55)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)));
        tweak?.Invoke(es);
        return es;
    }

    private static WireLengthReport Run(List<Entity> es, double reserve = 150)
    {
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        return WireLengths.Estimate(LayoutContext.Create(es, symbols, new InMemoryArticleCatalog()), ConnectionLists.Build(es, symbols, pot), reserve);
    }

    [Fact]
    public void Golden_three_lines_computed_by_hand()
    {
        var r = Run(Scene());
        r.EndReserve.Should().Be(150);
        r.Rows.Select(x => (x.From, x.To, x.Length, x.Reason, x.Detail)).Should().Equal(
            ("K1:2", "K2:2", 405.0, WireLengthReason.None, ""),          // |120 − 225| + |140 − 140| = 105 ; + 2 × 150
            ("K2:1", "K3:1", 495.0, WireLengthReason.None, ""),          // |225 − 220| + |140 − 330| = 195 ; + 2 × 150
            ("K3:2", "K4:2", (double?)null, WireLengthReason.EndNotPlaced, "K4:2"));
        r.Computed.Should().Be(2);
        Run(Scene(), 0).Rows[0].Length.Should().Be(105);
    }

    [Fact]
    public void Ends_on_other_faces_enclosures_placed_twice_or_of_unknown_size_are_not_computable()
    {
        var enc2 = LayoutKit.Cabinet(5, "CAB2");
        Run(Scene(es => es[es.FindIndex(e => e.Id == I(33))] = LayoutKit.Item(33, LayoutKit.Cabinet(), LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50), face: LayoutFace.Front)))
            .Rows[1].Reason.Should().Be(WireLengthReason.DifferentFaces);
        Run(Scene(es => { es.Add(enc2); es[es.FindIndex(e => e.Id == I(33))] = LayoutKit.Item(33, enc2, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)); }))
            .Rows[1].Reason.Should().Be(WireLengthReason.DifferentEnclosures);
        var twice = Run(Scene(es => es.Add(LayoutKit.Item(34, LayoutKit.Cabinet(), LayoutItemKind.Device, I(1003), 300, 300, new Dimensions(40, 60, 50)))));
        (twice.Rows[1].Reason, twice.Rows[1].Detail).Should().Be((WireLengthReason.PlacedTwice, "K3:1"));
        Run(Scene(es => es[es.FindIndex(e => e.Id == I(33))] = LayoutKit.Item(33, LayoutKit.Cabinet(), LayoutItemKind.Device, I(1003), 200, 300)))
            .Rows[1].Reason.Should().Be(WireLengthReason.UnknownSize);
        var act = () => Run(Scene(), double.NaN);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void A_terminal_end_is_located_by_its_placed_strip()
    {
        var r = Run(Scene(es =>
        {
            es.Add(new TerminalStrip { Id = I(40), Tag = "X1" });
            es.Add(new SymbolInstance { Id = I(41), FolioId = Folio, SymbolKey = "x", Position = new Point2(300, 50) });
            es.Add(new Terminal { Id = I(42), StripId = I(40), Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(I(41)) }) });
            es.Add(W(43, (50, 45), (50, 20), (300, 20), (300, 45)));         // K1:1 – X1:1
            es.Add(LayoutKit.Item(44, LayoutKit.Cabinet(), LayoutItemKind.TerminalStrip, I(40), 100, 400, new Dimensions(20, 40, 40)));   // centre (110 ; 420)
        }));
        var row = r.Rows.Single(x => x.From.StartsWith("X1", StringComparison.Ordinal) || x.To.StartsWith("X1", StringComparison.Ordinal));
        row.Length.Should().Be(Math.Abs(110 - 120) + Math.Abs(420 - 140) + 300);   // K1 centre (120 ; 140)
    }

    [Theory]
    [InlineData(null, 150.0)]
    [InlineData("200", 200.0)]
    [InlineData("75,5", 75.5)]
    public void Reserve_setting_defaults_to_150_mm(string? raw, double expected)
    {
        var map = raw == null ? ValueMap.Empty : ValueMap.Empty.With(WireLengthSettings.Key, raw);
        WireLengthSettings.FromSettings(map).Should().Be(expected);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("10001")]
    public void Invalid_reserve_setting_is_refused(string raw)
    {
        var act = () => WireLengthSettings.FromSettings(ValueMap.Empty.With(WireLengthSettings.Key, raw));
        act.Should().Throw<FormatException>();
    }
}
