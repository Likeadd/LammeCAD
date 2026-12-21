using FluentAssertions;
using LammeCAD.Application.Verification;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Verification;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Pastilles d'anomalies de la vérification en continu : constats → éléments dessinés des folios.</summary>
public class IssueMarkersTests
{
    private static Finding F(Severity s, EntityId? subject, params EntityId[] related) =>
        new("test.rule", s, "test", subject, new ValueList<EntityId>(related), null, "m", "d");

    [Fact]
    public void Findings_are_carried_by_the_drawn_elements_with_the_worst_severity_per_element()
    {
        var t = new TestEnv();
        var wire = t.Wire(0, (0, 0), (10, 0));
        var comp = t.Add(new Component { Id = EntityId.New(), Tag = "-K1" });
        var a = t.Add(new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = TestEnv.SymKey, Position = new LammeCAD.Domain.Geometry.Point2(100, 100), ComponentId = comp.Id });
        var b = t.Add(new SymbolInstance { Id = EntityId.New(), FolioId = t.Folio, SymbolKey = TestEnv.SymKey, Position = new LammeCAD.Domain.Geometry.Point2(150, 100), ComponentId = comp.Id });
        var lone = t.Sym(200, 100);

        var m = IssueMarkers.From(t.Doc, new[]
        {
            F(Severity.Warning, wire.Id),
            F(Severity.Error, wire.Id),                       // même élément : une pastille, la plus grave
            F(Severity.Error, comp.Id),                       // composant : ses symboles
            F(Severity.Info, lone.Id),                        // information : aucune pastille
            F(Severity.Warning, null, lone.Id),               // sans sujet : éléments liés
            F(Severity.Error, EntityId.New()),                // élément inconnu : ignoré
        });

        var on = m.On(t.Folio);
        m.Count.Should().Be(4);
        on.Single(x => x.Subject == wire.Id).Severity.Should().Be(Severity.Error);
        on.Where(x => x.Subject == a.Id || x.Subject == b.Id).Should().HaveCount(2).And.OnlyContain(x => x.Severity == Severity.Error);
        on.Single(x => x.Subject == lone.Id).Severity.Should().Be(Severity.Warning);
        m.On(EntityId.New()).Should().BeEmpty();
        IssueMarkers.Empty.Count.Should().Be(0);
    }

    [Fact]
    public void A_terminal_finding_is_shown_on_the_symbols_linked_to_its_levels()
    {
        var t = new TestEnv();
        var sym = t.Sym(100, 100);
        var strip = t.Add(new TerminalStrip { Id = EntityId.New(), Tag = "X1" });
        var term = t.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Symbol = new SymbolLink(sym.Id) }) });

        IssueMarkers.From(t.Doc, new[] { F(Severity.Error, term.Id) }).On(t.Folio).Should().ContainSingle(x => x.Subject == sym.Id);
        IssueMarkers.From(t.Doc, new[] { F(Severity.Warning, strip.Id) }).On(t.Folio).Should().ContainSingle(x => x.Subject == sym.Id);
    }
}
