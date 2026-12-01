using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using Xunit;
using static LammeCAD.Domain.Tests.Terminals.ElecKit;

namespace LammeCAD.Domain.Tests.Plc;

/// <summary>Spec P13 L3-d : déplacement de carte, adresse manuelle, affectation de voie (D3, D4, D5).</summary>
public class PlcEditPlanTests
{
    private static (List<Entity> Es, PlcDevice Plc, IoModule A, IoModule B) Rack()
    {
        var file = PlcTemplateJson.Parse(PlcAddressingTests.TemplateJson);
        var plc = file.CreateDevice(EntityId.New(), "-A1");
        var (a, ap) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 1);
        var (b, bp) = file.Find("gen.di16")!.Instantiate(plc.Id, 0, 2);
        var es = new List<Entity> { plc, a, b };
        es.AddRange(ap);
        es.AddRange(bp);
        es = PlcAddressing.Plan(es).ApplyTo(es).ToList();
        return (es, plc, es.OfType<IoModule>().Single(m => m.Id == a.Id), es.OfType<IoModule>().Single(m => m.Id == b.Id));
    }

    private static IoPoint Pt(List<Entity> es, IoModule m, int ch) => es.OfType<IoPoint>().Single(p => p.ModuleId == m.Id && p.Channel == ch);

    [Fact]
    public void D4_move_onto_an_occupied_slot_is_refused_without_edit()
    {
        var (es, _, a, _) = Rack();
        var plan = PlcEditPlans.MoveModule(es, a.Id, 0, 2);
        plan.IsRefused.Should().BeTrue();
        plan.Edits.Should().BeEmpty();
    }

    [Fact]
    public void D4_move_to_a_free_slot_edits_only_the_module_and_lists_stale_addresses_without_rewriting_them()
    {
        var (es, _, a, b) = Rack();
        var plan = PlcEditPlans.MoveModule(es, a.Id, 0, 5);
        plan.IsRefused.Should().BeFalse();
        plan.Edits.Should().ContainSingle().Which.After.Should().BeOfType<IoModule>().Which.Slot.Should().Be(5);
        // A passe derrière B : les adresses enregistrées de B (%IX2.x) ne sont plus celles que calculerait l'adressage (%IX0.x)
        plan.Issues.Should().Contain(i => i.Kind == PlcIssueKind.Unaddressed && i.Detail.Contains("adresse périmée", StringComparison.Ordinal));
        plan.ApplyTo(es).OfType<IoPoint>().Where(p => p.ModuleId == b.Id).Select(p => p.Address).Should().Equal(es.OfType<IoPoint>().Where(p => p.ModuleId == b.Id).Select(p => p.Address));
    }

    [Fact]
    public void Move_to_the_same_place_is_empty_and_out_of_range_or_unknown_is_refused()
    {
        var (es, _, a, _) = Rack();
        PlcEditPlans.MoveModule(es, a.Id, a.Rack, a.Slot).Should().Match<PlcEditPlan>(p => p.IsEmpty && !p.IsRefused);
        PlcEditPlans.MoveModule(es, a.Id, 1000, 0).IsRefused.Should().BeTrue();
        PlcEditPlans.MoveModule(es, a.Id, 0, -1).IsRefused.Should().BeTrue();
        PlcEditPlans.MoveModule(es, EntityId.New(), 0, 0).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void D3_manual_address_locks_it_and_is_refused_when_locked_elsewhere_and_empty_releases_the_lock()
    {
        var (es, _, a, b) = Rack();
        var p0 = Pt(es, a, 0);
        var set = PlcEditPlans.EditPoint(es, p0.Id, "S1", "bouton", "%IX9.0");
        set.IsRefused.Should().BeFalse();
        var locked = (IoPoint)set.Edits.Single().After;
        (locked.Address, locked.AddressLocked, locked.Signal, locked.Comment).Should().Be(("%IX9.0", true, "S1", "bouton"));
        var after = set.ApplyTo(es).ToList();
        var other = PlcEditPlans.EditPoint(after, Pt(after, b, 3).Id, "", "", "%IX9.0");
        other.IsRefused.Should().BeTrue();
        other.Edits.Should().BeEmpty();
        var release = PlcEditPlans.EditPoint(after, p0.Id, "S1", "bouton", "  ");
        ((IoPoint)release.Edits.Single().After).AddressLocked.Should().BeFalse();
        PlcEditPlans.EditPoint(after, p0.Id, "S1", "bouton", null).Edits.Should().ContainSingle();
    }

    [Fact]
    public void Manual_address_outside_the_format_is_a_warning_not_a_refusal_and_text_bounds_are_enforced()
    {
        var (es, _, a, _) = Rack();
        var p = Pt(es, a, 1);
        var plan = PlcEditPlans.EditPoint(es, p.Id, "", "", "E 1.0");
        plan.IsRefused.Should().BeFalse();
        plan.Issues.Should().Contain(i => i.Kind == PlcIssueKind.InvalidAddressFormat && i.Subject == p.Id);
        PlcEditPlans.EditPoint(es, p.Id, "", "", "%IX1.1").Issues.Should().NotContain(i => i.Kind == PlcIssueKind.InvalidAddressFormat);
        PlcEditPlans.EditPoint(es, p.Id, "", "", new string('A', 65)).IsRefused.Should().BeTrue();
        PlcEditPlans.EditPoint(es, p.Id, new string('s', 257), "", null).IsRefused.Should().BeTrue();
        PlcEditPlans.EditPoint(es, p.Id, "a\u0001b", "", null).IsRefused.Should().BeTrue();
        PlcEditPlans.EditPoint(es, p.Id, "", "", null).Should().Match<PlcEditPlan>(x => x.IsEmpty && !x.IsRefused);
    }

    [Fact]
    public void Locked_addresses_of_other_channels_are_never_touched_by_an_edit()
    {
        var (es, _, a, _) = Rack();
        var p = Pt(es, a, 0);
        es[es.IndexOf(p)] = p with { Address = "%IX7.7", AddressLocked = true };
        var plan = PlcEditPlans.EditPoint(es, Pt(es, a, 1).Id, "x", "", null);
        plan.Edits.Should().ContainSingle(e => e.Id == Pt(es, a, 1).Id);
        plan.ApplyTo(es).OfType<IoPoint>().Single(x => x.Id == p.Id).Address.Should().Be("%IX7.7");
    }

    private static List<Entity> WithSymbols(List<Entity> es, out SymbolInstance input, out SymbolInstance output, out SymbolInstance sensor)
    {
        var f = F();
        input = S(f, PlcIn, 10, 10);
        output = S(f, PlcOut, 40, 10);
        sensor = S(f, Sensor, 70, 10);
        es.AddRange(new Entity[] { f, input, output, sensor });
        return es;
    }

    [Fact]
    public void D5_input_channel_on_an_output_symbol_is_refused_and_force_applies_it_with_TypeMismatch()
    {
        var (es, _, a, _) = Rack();
        WithSymbols(es, out var input, out var output, out _);
        var p = Pt(es, a, 0);
        var refused = PlcEditPlans.AssignPoint(es, Catalog, p.Id, new SymbolLink(output.Id), false);
        refused.IsRefused.Should().BeTrue();
        refused.Edits.Should().BeEmpty();
        var forced = PlcEditPlans.AssignPoint(es, Catalog, p.Id, new SymbolLink(output.Id), true);
        forced.IsRefused.Should().BeFalse();
        ((IoPoint)forced.Edits.Single().After).Symbol.Should().Be(new SymbolLink(output.Id));
        forced.Issues.Should().Contain(i => i.Kind == PlcIssueKind.TypeMismatch && i.Subject == p.Id);
        var ok = PlcEditPlans.AssignPoint(es, Catalog, p.Id, new SymbolLink(input.Id), false);
        ok.IsRefused.Should().BeFalse();
        ok.Issues.Should().NotContain(i => i.Kind == PlcIssueKind.TypeMismatch);
    }

    [Fact]
    public void Wrong_role_needs_force_and_a_symbol_already_designated_is_refused_even_with_force()
    {
        var (es, _, a, _) = Rack();
        WithSymbols(es, out var input, out _, out var sensor);
        var p0 = Pt(es, a, 0);
        PlcEditPlans.AssignPoint(es, Catalog, p0.Id, new SymbolLink(sensor.Id), false).IsRefused.Should().BeTrue();
        PlcEditPlans.AssignPoint(es, Catalog, p0.Id, new SymbolLink(sensor.Id), true).Issues.Should().Contain(i => i.Kind == PlcIssueKind.WrongSymbolRole);
        es[es.IndexOf(p0)] = p0 with { Symbol = new SymbolLink(input.Id) };
        PlcEditPlans.AssignPoint(es, Catalog, Pt(es, a, 1).Id, new SymbolLink(input.Id), true).IsRefused.Should().BeTrue();
        PlcEditPlans.AssignPoint(es, Catalog, p0.Id, new SymbolLink(input.Id), false).Should().Match<PlcEditPlan>(x => x.IsEmpty && !x.IsRefused, "même lien : rien à faire");
        PlcEditPlans.AssignPoint(es, Catalog, p0.Id, null, false).Edits.Should().ContainSingle().Which.After.Should().Match<Entity>(e => ((IoPoint)e).Symbol == null);
        PlcEditPlans.AssignPoint(es, Catalog, p0.Id, new SymbolLink(EntityId.New()), false).IsRefused.Should().BeTrue("symbole absent");
    }
}
