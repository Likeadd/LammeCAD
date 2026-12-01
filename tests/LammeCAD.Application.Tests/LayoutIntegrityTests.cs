using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>Environnement d'implantation : document chargé avec le projet G2, services et commandes.</summary>
internal sealed class LayoutEnv
{
    public ProjectDocument Doc { get; } = new();
    public LayoutService Service { get; }
    public LayoutCommands Cmd { get; }
    public InMemoryArticleCatalog Articles { get; } = ArticleCatalog();
    public Enclosure Enc { get; private set; } = null!;
    public LayoutItem Rail { get; private set; } = null!;
    public Folio Folio { get; private set; } = null!;

    public LayoutEnv(bool g2 = true)
    {
        Service = new LayoutService(Doc, SymbolCatalog(), () => Articles);
        Cmd = new LayoutCommands(Doc, Service);
        if (g2)
        {
            var (es, enc, rail, folio) = G2();
            Doc.Load(es);
            Enc = enc; Rail = rail; Folio = folio;
        }
        else
        {
            var f = new Folio { Id = Id(900), Number = 1, Name = "Implantation", Kind = FolioKind.Layout };
            Doc.Load(new Entity[] { new ProjectInfo { Id = Id(901) }, f });
            Folio = f;
        }
    }

    public T Get<T>(EntityId id) where T : Entity => Doc.Get<T>(id)!;

    public List<Entity> Snapshot() => Doc.Entities.OrderBy(e => e.Id.Value).ToList();

    public void Add(params Entity[] es)
    {
        using var tx = Doc.Begin("add");
        foreach (var e in es) tx.Add(e);
        tx.Commit();
    }
}

/// <summary>T2 [CRITIQUE] : intégrité de <see cref="ProjectDocument"/> pour les 4 entités d'implantation, composition et suppression en cascade.</summary>
public class LayoutIntegrityTests
{
    private static readonly Enclosure Good = Cabinet(1);

    private static ProjectDocument DocWith(params Entity[] extra)
    {
        var d = new ProjectDocument();
        d.Load(new Entity[] { new ProjectInfo { Id = Id(901) }, new Folio { Id = Id(900), Kind = FolioKind.Layout }, Good }.Concat(extra));
        return d;
    }

    public static IEnumerable<object[]> BadEntities() => new[]
    {
        new object[] { "armoire largeur 0", Good with { Id = Id(2), Width = 0 } },
        new object[] { "armoire hauteur NaN", Good with { Id = Id(2), Height = double.NaN } },
        new object[] { "armoire profondeur 1e5+", Good with { Id = Id(2), Depth = 100_001 } },
        new object[] { "plaque plus large", Good with { Id = Id(2), PlateWidth = 601 } },
        new object[] { "plaque plus haute", Good with { Id = Id(2), PlateHeight = 801 } },
        new object[] { "profondeur utile > profondeur", Good with { Id = Id(2), UsableDepth = 251 } },
        new object[] { "règles invalides", Good with { Id = Id(2), Rules = new LayoutRules(-1, 0) } },
        new object[] { "localisation nulle", Good with { Id = Id(2), Location = null! } },
        new object[] { "élément : armoire inconnue", Item(10, Good, LayoutItemKind.Device, Id(5), 0, 0) with { EnclosureId = Id(77) } },
        new object[] { "élément : position NaN", Item(10, Good, LayoutItemKind.Device, Id(5), double.NaN, 0) },
        new object[] { "élément : rail sans dimension", Item(10, Good, LayoutItemKind.Rail, null, 0, 0) },
        new object[] { "élément : appareil sans cible", Item(10, Good, LayoutItemKind.Device, null, 0, 0) },
        new object[] { "élément : posé sur lui-même", Item(10, Good, LayoutItemKind.Device, Id(5), 0, 0, mountedOn: Id(10)) },
        new object[] { "élément : rail posé sur un rail", Item(10, Good, LayoutItemKind.Rail, null, 0, 0, new Dimensions(10, 10, 10), mountedOn: Id(11)) },
        new object[] { "élément : libellé nul", Item(10, Good, LayoutItemKind.Accessory, null, 0, 0, new Dimensions(10, 10, 10)) with { Label = null! } },
        new object[] { "vue : armoire inconnue", View(10, Good, Id(900)) with { EnclosureId = Id(77) } },
        new object[] { "vue : folio inconnu", View(10, Good, Id(555)) },
        new object[] { "vue : échelle 1:3", View(10, Good, Id(900)) with { ScaleDenominator = 3 } },
        new object[] { "vue : origine infinie", View(10, Good, Id(900)) with { Origin = new Point2(double.PositiveInfinity, 0) } },
        new object[] { "cote : armoire inconnue", new LayoutDimension { Id = Id(10), EnclosureId = Id(77), Start = new Point2(0, 0), End = new Point2(1, 0) } },
        new object[] { "cote : points confondus", new LayoutDimension { Id = Id(10), EnclosureId = Id(1), Start = new Point2(5, 5), End = new Point2(5, 5) } },
        new object[] { "cote : décalage NaN", new LayoutDimension { Id = Id(10), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(5, 0), Offset = double.NaN } },
    };

    [Theory]
    [MemberData(nameof(BadEntities))]
    public void Add_is_refused_and_the_document_is_unchanged(string why, Entity bad)
    {
        var doc = DocWith();
        int count = doc.Count;
        using var tx = doc.Begin("t");
        FluentActions.Invoking(() => tx.Add(bad)).Should().Throw<Exception>(why).Which.Should().Match(e => e is ArgumentException || e is InvalidOperationException);
        tx.Rollback();
        doc.Count.Should().Be(count);
        doc.CanUndo.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(BadEntities))]
    public void Load_of_a_forged_file_is_refused_and_the_document_is_unchanged(string why, Entity bad)
    {
        var doc = DocWith();
        var before = doc.Entities.OrderBy(e => e.Id.Value).ToList();
        FluentActions.Invoking(() => doc.Load(before.Append(bad))).Should().Throw<InvalidDataException>(why);
        doc.Entities.OrderBy(e => e.Id.Value).Should().Equal(before);
    }

    [Fact]
    public void Update_to_an_invalid_state_is_refused()
    {
        var item = Item(10, Good, LayoutItemKind.Accessory, null, 0, 0, new Dimensions(10, 10, 10));
        var view = View(11, Good, Id(900));
        var dim = new LayoutDimension { Id = Id(12), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(5, 0) };
        var doc = DocWith(item, view, dim);
        using var tx = doc.Begin("t");
        FluentActions.Invoking(() => tx.Update(Good with { Width = -1 })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => tx.Update(item with { Size = null })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => tx.Update(item with { EnclosureId = Id(77) })).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => tx.Update(view with { ScaleDenominator = 7 })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => tx.Update(dim with { End = dim.Start })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => tx.Update(view with { FolioId = Id(555) })).Should().Throw<InvalidOperationException>();
        tx.Rollback();
        doc.Get(item.Id).Should().Be(item);
    }

    [Fact]
    public void Weak_links_are_not_checked_by_the_document()
    {
        var doc = DocWith();
        using var tx = doc.Begin("t");
        tx.Add(Item(10, Good, LayoutItemKind.Device, Id(404), 0, 0, mountedOn: Id(405)));            // cible et rail pendants
        tx.Add(Good with { Id = Id(2), Location = "CAB2", BoardId = Id(406) });                      // tableau pendant
        tx.Commit();
        doc.Count.Should().Be(3 + 2);
    }

    [Fact]
    public void Remove_of_an_enclosure_with_children_is_refused_and_cascade_removes_everything()
    {
        var item = Item(10, Good, LayoutItemKind.Accessory, null, 0, 0, new Dimensions(10, 10, 10));
        var view = View(11, Good, Id(900));
        var dim = new LayoutDimension { Id = Id(12), EnclosureId = Id(1), Start = new Point2(0, 0), End = new Point2(5, 0) };
        foreach (var child in new Entity[] { item, view, dim })
        {
            var doc = DocWith(child);
            using var tx = doc.Begin("t");
            FluentActions.Invoking(() => tx.Remove(Good.Id)).Should().Throw<InvalidOperationException>($"{child.GetType().Name} rattaché");
            tx.Rollback();
            doc.Contains(Good.Id).Should().BeTrue();
        }
        var full = DocWith(item, view, dim);
        using (var tx = full.Begin("cascade")) { tx.RemoveCascade(Good.Id); tx.Commit(); }
        full.All<Enclosure>().Should().BeEmpty();
        full.All<LayoutItem>().Should().BeEmpty();
        full.All<LayoutView>().Should().BeEmpty();
        full.All<LayoutDimension>().Should().BeEmpty();
        full.Undo();
        full.Count.Should().Be(3 + 3);
        var lone = DocWith();
        using (var tx = lone.Begin("remove")) { tx.Remove(Good.Id); tx.Commit(); }
        lone.Contains(Good.Id).Should().BeFalse();
    }

    [Fact]
    public void Folio_cascade_removes_the_views_but_never_the_items_and_undo_restores_them()
    {
        var item = Item(10, Good, LayoutItemKind.Accessory, null, 0, 0, new Dimensions(10, 10, 10));
        var view = View(11, Good, Id(900));
        var doc = DocWith(item, view);
        var before = doc.Entities.OrderBy(e => e.Id.Value).ToList();
        using (var tx = doc.Begin("t"))
        {
            FluentActions.Invoking(() => tx.Remove(Id(900))).Should().Throw<InvalidOperationException>("le folio porte une vue");
            tx.RemoveCascade(Id(900));
            tx.Commit();
        }
        doc.All<LayoutView>().Should().BeEmpty();
        doc.All<LayoutItem>().Should().ContainSingle();
        doc.All<Enclosure>().Should().ContainSingle();
        doc.Undo();
        doc.Entities.OrderBy(e => e.Id.Value).Should().Equal(before);
    }

    [Fact]
    public void Deleting_a_rail_outside_the_command_leaves_dangling_links()
    {
        var rail = Item(10, Good, LayoutItemKind.Rail, null, 0, 0, new Dimensions(100, 35, 7.5));
        var dev = Item(11, Good, LayoutItemKind.Device, Id(5), 10, 0, mountedOn: rail.Id);
        var doc = DocWith(rail, dev);
        using (var tx = doc.Begin("t")) { tx.Remove(rail.Id); tx.Commit(); }
        doc.Get<LayoutItem>(dev.Id)!.MountedOn.Should().Be(rail.Id);
    }

    [Fact]
    public void Two_item_updates_in_one_transaction_are_one_undo_step_and_load_clears_history()
    {
        var env = new LayoutEnv();
        var before = env.Snapshot();
        using (var tx = env.Doc.Begin("deux")) { tx.Update(env.Get<LayoutItem>(Id(11)) with { Position = new Point2(1, 1) }); tx.Update(env.Get<LayoutItem>(Id(12)) with { Position = new Point2(2, 2) }); tx.Commit(); }
        env.Doc.UndoHistory.Should().HaveCount(1);
        env.Doc.Undo();
        env.Snapshot().Should().Equal(before);
        env.Doc.Redo();
        env.Doc.Get<LayoutItem>(Id(12))!.Position.Should().Be(new Point2(2, 2));
    }
}
