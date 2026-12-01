using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Tagging;
using Xunit;
using static LammeCAD.Domain.Tests.Tagging.TagKit;

namespace LammeCAD.Domain.Tests.Tagging;

public class WireNumberingTests
{
    private static Dictionary<EntityId, string?> Run(List<Entity> es, WireNumberSettings? s = null, bool all = true) =>
        WireNumbering.Plan(es, ComputePotentials(es), s, all).ApplyTo(es).OfType<Wire>().ToDictionary(w => w.Id, w => w.Number);

    [Fact]
    public void Sequential_one_number_per_potential_in_location_order()
    {
        var f1 = F(1); var f2 = F(2);
        var a1 = W(f1, (100, 50), (150, 50)); var a2 = W(f1, (150, 50), (150, 90));   // même potentiel (extrémités)
        var b = W(f1, (10, 200), (40, 200));                                          // colonne 1
        var c = W(f2, (0, 0), (20, 0));
        var t = Run(new List<Entity> { f1, f2, a1, a2, b, c });
        (t[b.Id], t[a1.Id], t[a2.Id], t[c.Id]).Should().Be(("1", "2", "2", "3"));
    }

    [Fact]
    public void Locked_number_propagates_to_its_potential_and_is_skipped_elsewhere()
    {
        var f = F(1);
        var a1 = W(f, (10, 10), (30, 10)) with { Number = " 1 ", NumberLocked = true }; var a2 = W(f, (30, 10), (30, 40));
        var b = W(f, (100, 10), (120, 10));
        var es = new List<Entity> { f, a1, a2, b };
        var plan = WireNumbering.Plan(es, ComputePotentials(es));
        plan.Changes.Should().NotContain(c => c.Wire == a1.Id);
        var t = Run(es);
        (t[a1.Id], t[a2.Id], t[b.Id]).Should().Be((" 1 ", "1", "2"));
    }

    [Fact]
    public void Conflicting_locked_numbers_are_reported_and_potential_left_unchanged()
    {
        var f = F(1);
        var a1 = W(f, (10, 10), (30, 10)) with { Number = "7", NumberLocked = true };
        var a2 = W(f, (30, 10), (30, 40)) with { Number = "8", NumberLocked = true };
        var a3 = W(f, (30, 40), (60, 40)) with { Number = "x" };
        var b = W(f, (100, 10), (120, 10));
        var es = new List<Entity> { f, a1, a2, a3, b };
        var plan = WireNumbering.Plan(es, ComputePotentials(es));
        plan.Changes.Should().ContainSingle().Which.Should().Be(new WireNumberChange(b.Id, null, "1"));
        var min = new[] { a1.Id, a2.Id, a3.Id }.MinBy(i => i.Value);
        plan.Issues.Should().ContainSingle().Which.Should().Be(new TagIssue(TagIssueKind.WireNumberConflict, min, "7 / 8"));
    }

    [Fact]
    public void Same_locked_number_on_two_potentials_is_a_duplicate_kept_as_is()
    {
        var f = F(1);
        var a = W(f, (10, 10), (30, 10)) with { Number = "5", NumberLocked = true };
        var b = W(f, (100, 10), (120, 10)) with { Number = "5", NumberLocked = true };
        var es = new List<Entity> { f, a, b };
        var plan = WireNumbering.Plan(es, ComputePotentials(es));
        plan.IsEmpty.Should().BeTrue();
        plan.Issues.Select(i => (i.Kind, i.Subject)).Should().BeEquivalentTo(new[] { (TagIssueKind.WireNumberDuplicate, a.Id), (TagIssueKind.WireNumberDuplicate, b.Id) });
    }

    [Fact]
    public void Folio_column_scheme()
    {
        var f3 = F(3);
        var a = W(f3, (100, 20), (110, 20)); var b = W(f3, (100, 100), (110, 100)); var c = W(f3, (240, 20), (250, 20)); // colonnes 5, 5, 12
        var t = Run(new List<Entity> { f3, a, b, c, Project(("wire.scheme", "folioColumn")) });
        (t[a.Id], t[b.Id], t[c.Id]).Should().Be(("305", "305.2", "312"));
    }

    [Fact]
    public void Origin_scheme_uses_potential_name_then_counter()
    {
        var f = F(1);
        var src = S(f, Src, 1, y: 0) with { Position = new(0, 0) };
        var l = W(f, (0, 0), (0, 50)); var n = W(f, (10, 0), (10, 50)); var other = W(f, (200, 10), (220, 10));
        var t = Run(new List<Entity> { f, src, l, n, other, Project(("wire.scheme", "origin")) });
        (t[l.Id], t[n.Id], t[other.Id]).Should().Be(("L1", "N", "1"));
    }

    [Fact]
    public void Voltage_type_scheme_counts_per_type_with_prefix_map()
    {
        var f = F(1);
        var a = W(f, (10, 10), (30, 10)) with { WireType = "24VDC" }; var b = W(f, (50, 10), (70, 10)) with { WireType = "24VDC" };
        var c = W(f, (90, 10), (110, 10)) with { WireType = "230VAC" }; var d = W(f, (130, 10), (150, 10));
        var t = Run(new List<Entity> { f, a, b, c, d, Project(("wire.scheme", "voltageType"), ("wire.typePrefix.24VDC", "D")) });
        (t[a.Id], t[b.Id], t[c.Id], t[d.Id]).Should().Be(("D1", "D2", "230VAC1", "1"));
    }

    [Fact]
    public void New_only_mode_keeps_consistent_free_numbers()
    {
        var f = F(1);
        var a1 = W(f, (10, 10), (30, 10)) with { Number = "9" }; var a2 = W(f, (30, 10), (30, 40)) with { Number = "9" };
        var b1 = W(f, (100, 10), (120, 10)) with { Number = "9" };                         // déjà pris : renuméroté
        var c1 = W(f, (200, 10), (220, 10)) with { Number = "4" }; var c2 = W(f, (220, 10), (220, 40)) with { Number = "5" }; // incohérent
        var t = Run(new List<Entity> { f, a1, a2, b1, c1, c2 }, all: false);
        (t[a1.Id], t[a2.Id], t[b1.Id], t[c1.Id], t[c2.Id]).Should().Be(("9", "9", "1", "2", "2"));
    }

    [Fact]
    public void Locked_flag_with_blank_number_is_not_a_lock()
    {
        var f = F(1);
        var a = W(f, (10, 10), (30, 10)) with { Number = " ", NumberLocked = true };
        var es = new List<Entity> { f, a };
        WireNumbering.Plan(es, ComputePotentials(es)).Changes.Should().ContainSingle().Which.Should().Be(new WireNumberChange(a.Id, " ", "1"));
    }

    [Fact]
    public void Wires_absent_from_snapshot_and_pin_only_potentials_are_ignored()
    {
        var f = F(1);
        var a = W(f, (10, 10), (30, 10)); var coil = S(f, Coil, 5);
        var pots = ComputePotentials(new List<Entity> { f, a, coil });
        WireNumbering.Plan(new List<Entity> { f, coil }, pots).IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Invalid_wire_settings_throw()
    {
        ((Action)(() => WireNumberSettings.FromSettings(ValueMap.Empty.With("wire.template", "{L}{N}")))).Should().Throw<FormatException>().WithMessage("wire.template*");
        ((Action)(() => WireNumberSettings.FromSettings(ValueMap.Empty.With("wire.scheme", "nope")))).Should().Throw<FormatException>();
    }
}
