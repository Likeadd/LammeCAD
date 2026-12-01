using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Règles d'intégrité des borniers, câbles et automates (spec phase 5 § Intégrité, ADR-0006 § 2).</summary>
public class ElectricalIntegrityTests
{
    private static readonly TerminalStrip Strip = new() { Id = EntityId.New(), Tag = "X1" };
    private static readonly Cable W1 = new() { Id = EntityId.New(), Tag = "W1", CoreCount = 4 };
    private static readonly PlcDevice Plc = new() { Id = EntityId.New(), Tag = "-A1" };
    private static readonly IoModule Module = new() { Id = EntityId.New(), PlcId = Plc.Id, Blocks = ValueList.Of(new IoBlock(IoType.DI, 16)) };

    private static ProjectDocument WithParents()
    {
        var doc = ProjectDocument.CreateNew("T");
        using var tx = doc.Begin("parents");
        foreach (var e in new Entity[] { Strip, W1, Plc, Module }) tx.Add(e);
        tx.Commit();
        return doc;
    }

    private static void Add(ProjectDocument doc, Entity e)
    {
        using var tx = doc.Begin("ajout");
        tx.Add(e);
        tx.Commit();
    }

    public static IEnumerable<object[]> Invalid() => new[]
    {
        new object[] { new Terminal { Id = EntityId.New(), StripId = EntityId.New() } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = W1.Id } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = Strip.Id, Levels = ValueList<TerminalLevel>.Empty } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = Strip.Id, Levels = Enumerable.Repeat(new TerminalLevel(), 17).ToValueList() } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = Strip.Id, Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(EntityId.New(), null!) }) } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = Strip.Id, Number = null! } },
        new object[] { new Terminal { Id = EntityId.New(), StripId = Strip.Id, Kind = (TerminalKind)99 } },
        new object[] { new TerminalStrip { Id = EntityId.New(), FirstNumber = null! } },
        new object[] { new Cable { Id = EntityId.New(), CoreCount = 0 } },
        new object[] { new Cable { Id = EntityId.New(), CrossSection = double.NaN } },
        new object[] { new Cable { Id = EntityId.New(), Length = -1 } },
        new object[] { new CableCore { Id = EntityId.New(), CableId = Strip.Id } },
        new object[] { new CableCore { Id = EntityId.New(), CableId = W1.Id, Index = 0 } },
        new object[] { new CableCore { Id = EntityId.New(), CableId = W1.Id, CrossSection = double.PositiveInfinity } },
        new object[] { new PlcDevice { Id = EntityId.New(), Addressing = PlcAddressFormat.Iec61131 with { AnalogInput = "%IW" } } },
        new object[] { new PlcDevice { Id = EntityId.New(), Addressing = null! } },
        new object[] { new PlcDevice { Id = EntityId.New(), InputStart = -1 } },
        new object[] { new IoModule { Id = EntityId.New(), PlcId = Strip.Id } },
        new object[] { new IoModule { Id = EntityId.New(), PlcId = Plc.Id, Blocks = ValueList.Of(new IoBlock(IoType.DI, 0)) } },
        new object[] { new IoModule { Id = EntityId.New(), PlcId = Plc.Id, Slot = -1 } },
        new object[] { new IoModule { Id = EntityId.New(), PlcId = Plc.Id, OutputStart = 2_000_000 } },
        new object[] { new IoPoint { Id = EntityId.New(), ModuleId = Plc.Id } },
        new object[] { new IoPoint { Id = EntityId.New(), ModuleId = Module.Id, Channel = -1 } },
        new object[] { new IoPoint { Id = EntityId.New(), ModuleId = Module.Id, Type = (IoType)9 } },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Invalid_entities_are_refused_and_leave_the_document_unchanged(Entity e)
    {
        var doc = WithParents();
        int count = doc.Count;
        var ex = FluentActions.Invoking(() => Add(doc, e)).Should().Throw<Exception>().Which;
        (ex is InvalidOperationException or ArgumentException).Should().BeTrue(ex.ToString());
        doc.Count.Should().Be(count);
        FluentActions.Invoking(() => doc.Load(doc.Entities.Append(e).ToList())).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Valid_entities_are_accepted_in_any_load_order_and_undo_exactly()
    {
        var doc = WithParents();
        var t = new Terminal { Id = EntityId.New(), StripId = Strip.Id, Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(EntityId.New()) }) };
        var k = new CableCore { Id = EntityId.New(), CableId = W1.Id, Wire = EntityId.New(), From = new SymbolLink(EntityId.New(), "1") };
        var p = new IoPoint { Id = EntityId.New(), ModuleId = Module.Id, Symbol = new SymbolLink(EntityId.New()) };
        Add(doc, t); Add(doc, k); Add(doc, p);                     // liens faibles pendants admis (contrôlés par les moteurs)
        var all = doc.Entities.ToList();
        var other = new ProjectDocument();
        other.Load(all.AsEnumerable().Reverse().ToList());          // enfants avant parents
        other.Count.Should().Be(all.Count);
        doc.Undo();
        doc.Contains(p.Id).Should().BeFalse();
        doc.Redo();
        doc.Get(p.Id).Should().Be(p);
    }

    [Fact]
    public void Removing_a_parent_with_children_is_refused_and_cascade_removes_them_recursively()
    {
        var doc = WithParents();
        var t = new Terminal { Id = EntityId.New(), StripId = Strip.Id };
        var k = new CableCore { Id = EntityId.New(), CableId = W1.Id };
        var p = new IoPoint { Id = EntityId.New(), ModuleId = Module.Id };
        Add(doc, t); Add(doc, k); Add(doc, p);
        int count = doc.Count;
        foreach (var parent in new EntityId[] { Strip.Id, W1.Id, Plc.Id, Module.Id })
        {
            using var tx = doc.Begin("suppression");
            FluentActions.Invoking(() => tx.Remove(parent)).Should().Throw<InvalidOperationException>();
        }
        doc.Count.Should().Be(count);

        using (var tx = doc.Begin("cascade"))
        {
            tx.RemoveCascade(Strip.Id);
            tx.RemoveCascade(W1.Id);
            tx.RemoveCascade(Plc.Id);
            tx.Commit();
        }
        doc.Count.Should().Be(count - 7);
        doc.Undo();
        doc.Count.Should().Be(count);
        doc.Get(p.Id).Should().Be(p);
    }

    [Fact]
    public void Childless_parents_and_existing_rules_are_unaffected()
    {
        var doc = WithParents();
        using (var tx = doc.Begin("suppression"))
        {
            tx.Remove(Strip.Id);
            tx.Commit();
        }
        doc.Contains(Strip.Id).Should().BeFalse();
        var c = new Component { Id = EntityId.New(), Tag = "K1" };
        Add(doc, c);
        doc.Get(c.Id).Should().Be(c);
    }
}
