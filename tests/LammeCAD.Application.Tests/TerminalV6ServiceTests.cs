using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>ADR-0023 côté service : une étape d'annulation par commande, méthodes par racine, configurations de folio, pose depuis le bornier.</summary>
public class TerminalV6ServiceTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public TerminalService Terminals { get; }
        public EntityId Folio => Doc.Folios.First().Id;

        public Rig()
        {
            var catalog = ElectricalScene.Catalog();
            Terminals = new TerminalService(Doc, catalog, new PotentialService(Doc, catalog));
        }

        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

        public void OneStep(Action action, string name)
        {
            var before = Snap();
            int steps = Doc.UndoHistory.Count;
            action();
            Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
            Doc.UndoHistory[^1].Name.Should().Be(name);
            var after = Snap();
            Doc.Undo();
            Snap().Should().BeEquivalentTo(before);
            Doc.Redo();
            Snap().Should().BeEquivalentTo(after);
        }

        public SymbolInstance Draw(double x = 50)
        {
            var s = new SymbolInstance { Id = EntityId.New(), FolioId = Folio, SymbolKey = ElectricalScene.Term, Position = new Point2(x, 100) };
            using var tx = Doc.Begin("test");
            tx.Add(s);
            tx.Commit();
            return s;
        }
    }

    [Fact]
    public void Root_method_applies_at_creation_and_on_added_terminals()
    {
        var r = new Rig();
        r.OneStep(() => r.Terminals.SaveRootDefaults(new StripRootDefaults
        {
            Root = "XP", FirstNumber = "100", FirstLevel = "A", LevelOrder = LevelOrder.AcrossTerminals, BridgeRanksLeft = 2, MaxWiresPerSide = 2, Article = "REF",
        }), "Méthode de bornier");
        r.Terminals.RootDefaults.Should().ContainSingle(d => d.Root == "XP");

        var strip = r.Terminals.CreateStrip("XP3");
        strip.FirstNumber.Should().Be("100");
        strip.FirstLevel.Should().Be("A");
        var added = r.Terminals.AddTerminals(strip.Id, 2, levels: 2);
        added.Select(t => t.Number).Should().Equal("100", "101");
        added.Should().OnlyContain(t => t.BridgeRanksLeft == 2 && t.MaxWiresPerSide == 2 && t.ArticleRef == "REF");
        added[1].Levels.Select(l => l.Name).Should().Equal("C", "D");

        r.Terminals.CreateStrip("X1").FirstNumber.Should().Be("1", "aucune méthode pour X");
        r.Terminals.CreateStrip("XP9", firstNumber: "7").FirstNumber.Should().Be("7", "numéro donné explicitement");

        FluentActions.Invoking(() => r.Terminals.SaveRootDefaults(new StripRootDefaults { Root = "x1" })).Should().Throw<ArgumentException>();
        r.OneStep(() => r.Terminals.RemoveRootDefaults("XP"), "Supprimer la méthode de bornier");
        r.Terminals.RootDefaults.Should().BeEmpty();
    }

    [Fact]
    public void Update_from_method_is_one_step_and_refused_without_a_method()
    {
        var r = new Rig();
        var strip = r.Terminals.CreateStrip("XB");
        r.Terminals.AddTerminals(strip.Id, 3, levels: 2);
        FluentActions.Invoking(() => r.Terminals.UpdateStripFromRoot(strip.Id)).Should().Throw<InvalidOperationException>();
        r.Terminals.SaveRootDefaults(new StripRootDefaults { Root = "XB", FirstLevel = "a", BridgeRanksRight = 3 });
        r.OneStep(() => r.Terminals.UpdateStripFromRoot(strip.Id).Should().Be(4), "Mettre à jour selon la méthode");
        r.Doc.All<Terminal>().Should().OnlyContain(t => t.BridgeRanksRight == 3 && t.Levels[0].Name == "a");
        r.Terminals.UpdateStripFromRoot(strip.Id).Should().Be(0, "déjà à jour");
    }

    [Fact]
    public void Level_naming_renumber_from_and_jumper_conversion_are_single_named_steps()
    {
        var r = new Rig();
        var strip = r.Terminals.CreateStrip("X1");
        var t = r.Terminals.AddTerminals(strip.Id, 4, levels: 2);
        r.OneStep(() => r.Terminals.SetLevelNaming(strip.Id, "1", LevelOrder.ByLevel).Should().Be(4), "Numérotation des étages");
        r.Doc.Get<TerminalStrip>(strip.Id)!.LevelOrder.Should().Be(LevelOrder.ByLevel);
        FluentActions.Invoking(() => r.Terminals.SetLevelNaming(strip.Id, " ", LevelOrder.ByLevel)).Should().Throw<ArgumentException>();

        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanRenumberFrom(t[2].Id, "20"), "Renuméroter à partir d'ici"), "Renuméroter à partir d'ici");
        TerminalNumbering.Ordered(r.Doc.Entities, strip.Id).Select(x => x.Number).Should().Equal("1", "2", "20", "21");

        r.Terminals.Apply(r.Terminals.PlanJumper(new[] { (t[0].Id, 1), (t[1].Id, 1) }), "Ajouter un cavalier");
        r.OneStep(() => r.Terminals.Apply(r.Terminals.PlanJumpersToBridges(strip.Id), "Convertir"), "Convertir");
        r.Doc.Get<Terminal>(t[0].Id)!.Levels[0].Bridge.Should().NotBeEmpty();
    }

    [Fact]
    public void Capacity_is_one_step_and_never_drops_a_placed_bridge()
    {
        var r = new Rig();
        var strip = r.Terminals.CreateStrip("X1");
        var t = r.Terminals.AddTerminals(strip.Id, 2);
        var ids = t.Select(x => x.Id).ToList();
        r.OneStep(() => r.Terminals.SetCapacity(ids, 2, 1, 3).Should().Be(2), "Rangs de pont et fils par côté");
        r.Terminals.Apply(r.Terminals.PlanBridge(ids, 1, slot: "L2"), "Ajouter un pont");
        var before = r.Snap();
        FluentActions.Invoking(() => r.Terminals.SetCapacity(ids, 1, 1, 0)).Should().Throw<InvalidOperationException>().WithMessage("*P1*");
        r.Snap().Should().BeEquivalentTo(before);
        FluentActions.Invoking(() => r.Terminals.SetCapacity(ids, 5, 1, 0)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => r.Terminals.SetCapacity(ids, 1, 1, 51)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Folio_configs_are_stored_in_settings_and_the_default_drives_generation()
    {
        var r = new Rig();
        var a4 = new StripFolioConfig("A4", "portrait", new GeneratedFolioOptions(210, 297, 5));
        r.OneStep(() => r.Terminals.SaveFolioConfig(a4, makeDefault: true), "Configuration de folio de bornier");
        r.Terminals.DefaultFolioConfig.Should().Be(a4);
        FluentActions.Invoking(() => r.Terminals.SaveFolioConfig(a4 with { Options = new GeneratedFolioOptions(5000, 297, 5) })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => r.Terminals.SetDefaultFolioConfig("nope")).Should().Throw<InvalidOperationException>();

        var strip = r.Terminals.CreateStrip("X1");
        r.Terminals.AddTerminals(strip.Id, 2);
        var plan = r.Terminals.PlanFolios(strip.Id);
        plan.Added.OfType<Folio>().Should().OnlyContain(f => f.Width == 210);

        r.OneStep(() => r.Terminals.RemoveFolioConfig("A4"), "Supprimer la configuration");
        r.Terminals.DefaultFolioConfig.Should().BeNull("la configuration par défaut supprimée n'est plus désignée");
    }

    [Fact]
    public void Placing_a_terminal_links_the_symbol_and_lists_only_unplaced_levels()
    {
        var r = new Rig();
        var strip = r.Terminals.CreateStrip("X1");
        var t = r.Terminals.AddTerminals(strip.Id, 2);
        r.Terminals.UnplacedLevels(strip.Id).Should().HaveCount(2);
        var s = r.Draw();
        r.OneStep(() => r.Terminals.LinkPlaced(s.Id, t[0].Id, 1), "Poser la borne");
        r.Doc.Get<Terminal>(t[0].Id)!.Levels[0].Symbol!.Symbol.Should().Be(s.Id);
        r.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("X1");
        r.Terminals.UnplacedLevels(strip.Id).Select(x => x.Terminal.Id).Should().Equal(t[1].Id);

        var other = r.Draw(90);
        FluentActions.Invoking(() => r.Terminals.LinkPlaced(other.Id, t[0].Id, 1)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => r.Terminals.LinkPlaced(other.Id, t[1].Id, 2)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Adding_terminals_keeps_existing_level_names_and_takes_levels_from_the_method()
    {
        var r = new Rig();
        r.Terminals.SaveRootDefaults(new StripRootDefaults { Root = "XL", Levels = 3, FirstLevel = "A" });
        var strip = r.Terminals.CreateStrip("XL1");
        var first = r.Terminals.AddTerminals(strip.Id, 1);
        first[0].Levels.Select(l => l.Name).Should().Equal("A", "B", "C");
        var renamed = first[0] with { Levels = first[0].Levels.SetItem(0, first[0].Levels[0] with { Name = "N" }) };
        using (var tx = r.Doc.Begin("test")) { tx.Update(renamed); tx.Commit(); }
        r.Terminals.AddTerminals(strip.Id, 1);
        r.Doc.Get<Terminal>(first[0].Id)!.Levels[0].Name.Should().Be("N", "un nom saisi n'est jamais écrasé par un ajout");
        r.Terminals.AddTerminals(strip.Id, 1, levels: 1).Single().Levels.Should().ContainSingle();
    }

    [Fact]
    public void The_document_refuses_a_bridge_beyond_the_terminal_ranks()
    {
        var r = new Rig();
        var strip = r.Terminals.CreateStrip("X1");
        var t = r.Terminals.AddTerminals(strip.Id, 1)[0];
        var bad = t with { Levels = ValueList.Of(new TerminalLevel().WithBridge("R3", "P1")) };
        var act = () => { using var tx = r.Doc.Begin("test"); tx.Update(bad); tx.Commit(); };
        act.Should().Throw<ArgumentException>().WithMessage("*rangs*");
        r.Doc.Get<Terminal>(t.Id).Should().Be(t);
    }
}
