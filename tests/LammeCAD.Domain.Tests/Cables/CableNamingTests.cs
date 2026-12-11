using FluentAssertions;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using Xunit;

namespace LammeCAD.Domain.Tests.Cables;

/// <summary>Repère de câble « origine/destination », règles de livraison (câble sans longueur, voie sans commentaire).</summary>
public class CableNamingTests
{
    private static readonly TerminalStrip Arm = new() { Id = EntityId.New(), Tag = "ARM" };
    private static readonly Component Pump = new() { Id = EntityId.New(), Tag = "POMPE" };
    private static readonly PlcDevice Plc = new() { Id = EntityId.New(), Tag = "API" };

    private static Cable C(string tag, EntityId? from, EntityId? to, double length = 0) => new() { Id = EntityId.New(), Tag = tag, From = from, To = to, Length = length };

    [Fact]
    public void Cables_take_the_tags_of_their_ends_and_stay_unique()
    {
        var a = C("W1", Arm.Id, Pump.Id);
        var b = C("W2", Arm.Id, Pump.Id);
        var c = C("W3", Arm.Id, null);
        var d = C("ARM/API", Arm.Id, Plc.Id);
        var plan = CableNaming.FromEnds(new Entity[] { Arm, Pump, Plc, a, b, c, d });
        plan[a.Id].Should().Be("ARM/POMPE");
        plan[b.Id].Should().Be("ARM/POMPE-2");
        plan.Should().NotContainKey(c.Id, "une extrémité manque").And.NotContainKey(d.Id, "déjà nommé ainsi");
    }

    [Fact]
    public void Only_the_chosen_cable_is_renamed_and_kept_tags_are_never_reused()
    {
        var a = C("ARM/POMPE", Arm.Id, null);
        var b = C("W2", Arm.Id, Pump.Id);
        var plan = CableNaming.FromEnds(new Entity[] { Arm, Pump, a, b }, new HashSet<EntityId> { b.Id });
        plan.Should().ContainSingle().Which.Value.Should().Be("ARM/POMPE-2");
    }

    [Fact]
    public void Cable_without_length_and_assigned_channel_without_comment_are_reported()
    {
        var m = new IoModule { Id = EntityId.New(), PlcId = Plc.Id, Blocks = ValueList.Of(new IoBlock(IoType.DI, 2)) };
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = EntityId.New(), SymbolKey = "x" };
        var linked = new IoPoint { Id = EntityId.New(), ModuleId = m.Id, Type = IoType.DI, Channel = 0, Symbol = new SymbolLink(sym.Id) };
        var free = new IoPoint { Id = EntityId.New(), ModuleId = m.Id, Type = IoType.DI, Channel = 1 };
        var commented = linked with { Id = EntityId.New(), Channel = 1, Comment = "Niveau haut" };
        var es = new Entity[] { Arm, Pump, Plc, C("W1", Arm.Id, Pump.Id), C("W2", Arm.Id, Pump.Id, 12), m, linked, free, commented };
        var report = ProjectVerifier.Run(new VerificationContext(es, new InMemorySymbolCatalog(Array.Empty<SymbolDefinition>()), null, PotentialResult.Empty));
        report.Findings.Should().ContainSingle(f => f.RuleId == "cable.missing-length").Which.Detail.Should().Be("W1");
        var noComment = report.Findings.Where(f => f.RuleId == "plc.no-comment").ToList();
        noComment.Should().ContainSingle().Which.Subject.Should().Be(linked.Id, "une voie libre ou commentée n'est pas signalée");
        noComment[0].Severity.Should().Be(Severity.Info);
    }
}
