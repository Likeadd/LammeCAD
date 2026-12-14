using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests.Plc;

/// <summary>Configurateur d'automate (domaine) : voies saisies en texte ou déduites d'un article, folios de configuration et de cartes.</summary>
public class PlcCardFoliosTests
{
    [Fact]
    public void Channel_text_is_parsed_and_formatted_and_bad_text_is_refused()
    {
        PlcChannelSpec.Parse("DI8 do8", out var e1).Should().Equal(new IoBlock(IoType.DI, 8), new IoBlock(IoType.DO, 8));
        e1.Should().BeNull();
        PlcChannelSpec.Format(PlcChannelSpec.Parse("ai4, ao2", out _)).Should().Be("AI4 AO2");
        PlcChannelSpec.Parse("", out var e2).Should().BeEmpty();
        e2.Should().BeNull("une carte sans voie (alimentation) est permise");
        PlcChannelSpec.Parse("DX16", out var e3).Should().BeEmpty();
        e3.Should().Contain("DX16");
        PlcChannelSpec.Parse("DI0", out var e4).Should().BeEmpty();
        e4.Should().NotBeNull();
    }

    [Fact]
    public void Channels_come_from_article_characteristics_or_designation_and_are_never_guessed()
    {
        Article A(string des, params (string, string)[] ch) => new()
        {
            Reference = "X", Designation = des, Characteristics = ch.Aggregate(ValueMap.Empty, (m, x) => m.With(x.Item1, x.Item2)),
        };
        PlcChannelSpec.FromArticle(A("module", ("Entrées TOR", "16"))).Should().Equal(new IoBlock(IoType.DI, 16));
        PlcChannelSpec.FromArticle(A("module", ("Sorties TOR", "16"), ("Tension", "24Vcc"))).Should().Equal(new IoBlock(IoType.DO, 16));
        PlcChannelSpec.FromArticle(A("Modicon X80 - module M340 - 4 entrées analogiques rapides")).Should().Equal(new IoBlock(IoType.AI, 4));
        PlcChannelSpec.FromArticle(A("carte 8 entrées TOR et 8 sorties TOR")).Should().Equal(new IoBlock(IoType.DI, 8), new IoBlock(IoType.DO, 8));
        PlcChannelSpec.FromArticle(A("contrôleur 16E/S PNP", ("E/S", "16"))).Should().BeEmpty("répartition inconnue : rien n'est deviné");
    }

    private static (List<Entity> All, PlcDevice Plc, IoModule Di, List<IoPoint> Points) Scene()
    {
        var plc = new PlcDevice { Id = EntityId.New(), Tag = "A1" };
        var di = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 1, ArticleRef = "DEMO-DI16", Designation = "16 entrées", Blocks = ValueList.Of(new IoBlock(IoType.DI, 16)) };
        var dout = new IoModule { Id = EntityId.New(), PlcId = plc.Id, Slot = 2, ArticleRef = "DEMO-DO20", Designation = "20 sorties", Blocks = ValueList.Of(new IoBlock(IoType.DO, 20)) };
        var pts = Enumerable.Range(0, 16).Select(i => new IoPoint { Id = EntityId.New(), ModuleId = di.Id, Type = IoType.DI, Channel = i, Address = $"%IX{i / 8}.{i % 8}", Signal = i < 3 ? $"CAPT_{i}" : "" })
            .Concat(Enumerable.Range(0, 20).Select(i => new IoPoint { Id = EntityId.New(), ModuleId = dout.Id, Type = IoType.DO, Channel = i, Address = $"%QX{i / 8}.{i % 8}", Signal = i == 17 ? "KM_POMPE" : "" }))
            .ToList();
        var all = new List<Entity> { plc, di, dout };
        all.AddRange(pts);
        return (all, plc, di, pts);
    }

    private static List<Entity> Apply(List<Entity> all, GeneratedFolioPlan plan) => plan.ApplyTo(all).ToList();

    [Fact]
    public void One_configuration_sheet_then_one_sheet_per_16_channels_with_a_linked_symbol_only_on_named_channels()
    {
        var (all, plc, di, pts) = Scene();
        var plan = PlcCardFolios.Plan(all, plc.Id);
        var after = Apply(all, plan);
        var folios = after.OfType<Folio>().ToList();
        folios.Select(f => f.Name).Should().Equal("A1 configuration", "A1.1", "A1.2 (1/2)", "A1.2 (2/2)");
        folios.Should().OnlyContain(f => f.Kind == FolioKind.Plc);
        folios.Select(f => f.Number).Should().Equal(1, 2, 3, 4);

        var symbols = after.OfType<SymbolInstance>().ToList();
        symbols.Should().HaveCount(4, "3 capteurs + 1 sortie nommés, les réserves n'ont pas de symbole");
        symbols.Count(s => s.SymbolKey == PlcCardFolios.InputSymbol).Should().Be(3);
        symbols.Should().OnlyContain(s => s.Tag == "A1");
        var linked = after.OfType<IoPoint>().Where(p => p.Symbol != null).ToList();
        linked.Select(p => p.Signal).Should().BeEquivalentTo("CAPT_0", "CAPT_1", "CAPT_2", "KM_POMPE");
        linked.Should().OnlyContain(p => p.Symbol!.Pin == "1" && symbols.Any(s => s.Id == p.Symbol.Symbol));
        var km = symbols.Single(s => s.SymbolKey == PlcCardFolios.OutputSymbol);
        km.FolioId.Should().Be(folios[3].Id, "voie 17 de la carte de 20 sorties : seconde page");
        km.Position.Should().Be(new Point2(PlcCardFolios.FirstX + PlcCardFolios.Pitch, PlcCardFolios.SymbolY));

        var texts = after.OfType<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("CAPT_0").And.Contain("réserve").And.Contain("%IX0.0").And.Contain("DEMO-DI16");
        PlcCardFolios.Plan(after, plc.Id).IsEmpty.Should().BeTrue("régénération idempotente");
    }

    [Fact]
    public void User_wiring_is_kept_and_removing_a_name_unlinks_and_removes_its_symbol()
    {
        var (all, plc, di, pts) = Scene();
        var after = Apply(all, PlcCardFolios.Plan(all, plc.Id));
        var sym = after.OfType<SymbolInstance>().First(s => s.SymbolKey == PlcCardFolios.InputSymbol);
        var wire = new Wire { Id = EntityId.New(), FolioId = sym.FolioId, Points = ValueList.Of(new Point2(sym.Position.X, PlcCardFolios.PinY), new Point2(sym.Position.X, 100)) };
        after.Add(wire);

        var point = after.OfType<IoPoint>().Single(p => p.Symbol?.Symbol == sym.Id);
        after[after.FindIndex(e => e.Id == point.Id)] = point with { Signal = "" };
        var plan = PlcCardFolios.Plan(after, plc.Id);
        plan.Removed.Should().Contain(sym.Id);
        plan.Updated.OfType<IoPoint>().Should().ContainSingle(p => p.Id == point.Id && p.Symbol == null);
        var again = Apply(after, plan);
        again.Should().Contain(wire, "le câblage de l'utilisateur n'est jamais retiré");
        again.OfType<Folio>().Should().Contain(f => f.Id == sym.FolioId);
    }

    [Fact]
    public void Card_sheets_draw_common_terminals_after_the_channels()
    {
        var (all, plc, _, _) = Scene();
        var after = Apply(all, PlcCardFolios.Plan(all, plc.Id));
        var folios = after.OfType<Folio>().ToList();
        string[] On(Folio f) => after.OfType<TextItem>().Where(t => t.FolioId == f.Id).Select(t => t.Text).ToArray();
        On(folios[1]).Should().Contain("M").And.Contain("commun entrées").And.NotContain("L+");
        On(folios[2]).Should().Contain("L+").And.Contain("0 V sorties").And.NotContain("commun entrées");
        PlcCardFolios.Commons(new[] { new IoPoint { Id = default, ModuleId = default, Type = IoType.AI } }).Select(c => c.Name).Should().Equal("M ana");
        PlcCardFolios.Commons(Array.Empty<IoPoint>()).Should().BeEmpty();
        var frame = after.OfType<GraphicShape>().Single(g => g.FolioId == folios[1].Id && g.Kind == ShapeKind.Rect && g.Points.Count == 2 && g.Points[0].Y == PlcCardFolios.FrameTop);
        frame.Points[1].X.Should().BeGreaterThan(PlcCardFolios.FirstX + 16 * PlcCardFolios.Pitch, "le cadre englobe la borne commune");
    }
}
