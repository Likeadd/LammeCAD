using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layers;
using Xunit;

namespace LammeCAD.Domain.Tests.Layers;

/// <summary>Spec P14 L4-e : plans purs Define/Update/Rename/Delete/Assign/SetCurrent.</summary>
public class LayerPlanTests
{
    private static readonly ProjectInfo Info = new() { Id = EntityId.New() };

    private static TextItem T(string layer) => LayerTableTests.Text(layer);
    private static LayerDefinition D(string n, bool v = true, bool l = false, uint? c = null) => LayerTableTests.Def(n, v, l, c);

    /// <summary>Applique un plan à une copie de la liste (équivalent d'une transaction).</summary>
    internal static List<Entity> Apply(IEnumerable<Entity> all, LayerPlan p)
    {
        var d = all.ToDictionary(e => e.Id);
        foreach (var c in p.Changes)
        {
            if (c.After == null) d.Remove(c.Id); else d[c.Id] = c.After;
        }
        return d.Values.ToList();
    }

    [Fact]
    public void Define_creates_one_definition_and_is_deterministic()
    {
        var all = new Entity[] { Info };
        var p = LayerPlans.Define(all, "Notes", true, false, 0xFFFF0000, "d");
        p.IsRefused.Should().BeFalse();
        p.Changes.Should().ContainSingle();
        var def = p.Changes[0].After.Should().BeOfType<LayerDefinition>().Subject;
        def.Name.Should().Be("Notes"); def.Color.Should().Be(0xFFFF0000); def.Description.Should().Be("d");
        LayerPlans.Define(all, "Notes", true, false, 0xFFFF0000, "d").Changes[0].Id.Should().Be(p.Changes[0].Id);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("VC_X")]
    [InlineData("")]
    [InlineData("gen.a")]
    public void Define_refuses_bad_names(string n)
    {
        var p = LayerPlans.Define(new Entity[] { Info }, n, true, false, null, "");
        p.IsRefused.Should().BeTrue(); p.Changes.Should().BeEmpty();
    }

    [Fact]
    public void Define_refuses_65_chars_duplicates_and_over_1000()
    {
        LayerPlans.Define(Array.Empty<Entity>(), new string('a', 65), true, false, null, "").IsRefused.Should().BeTrue();
        LayerPlans.Define(new Entity[] { D("A") }, "a", true, false, null, "").IsRefused.Should().BeTrue();
        var many = Enumerable.Range(0, 1000).Select(i => (Entity)D("L" + i)).ToList();
        LayerPlans.Define(many, "Plus", true, false, null, "").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Define_allowed_for_an_implicit_used_layer()
    {
        LayerPlans.Define(new Entity[] { T("Used") }, "used", true, false, null, "").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Update_toggles_existing_and_creates_definition_for_implicit_and_zero()
    {
        var d = D("A");
        var p = LayerPlans.Update(new Entity[] { d }, "a", false, null, null, false);
        p.Changes.Should().ContainSingle(); ((LayerDefinition)p.Changes[0].After!).Visible.Should().BeFalse();
        var z = LayerPlans.Update(Array.Empty<Entity>(), "0", null, true, null, false);
        ((LayerDefinition)z.Changes[0].After!).Name.Should().Be("0");
        z.Changes[0].Before.Should().BeNull();
        var imp = LayerPlans.Update(new Entity[] { T("Imp") }, "imp", false, null, null, false);
        ((LayerDefinition)imp.Changes[0].After!).Name.Should().Be("Imp");
    }

    [Fact]
    public void Update_identical_or_unknown()
    {
        var d = D("A", c: 0xFF00FF00);
        LayerPlans.Update(new Entity[] { d }, "A", true, false, 0xFF00FF00, false).Changes.Should().BeEmpty();
        LayerPlans.Update(new Entity[] { d }, "A", null, null, null, true).Changes.Should().ContainSingle();
        LayerPlans.Update(new Entity[] { d }, "A", null, null, 1u, true).IsRefused.Should().BeTrue();
        LayerPlans.Update(new Entity[] { d }, "Zzz", false, null, null, false).IsRefused.Should().BeTrue();
        // un plan identique pour un calque implicite : pas de définition créée
        LayerPlans.Update(new Entity[] { T("Imp") }, "Imp", true, false, null, false).Changes.Should().BeEmpty();
    }

    [Fact]
    public void Rename_updates_definition_and_all_entities_case_insensitively_in_one_plan()
    {
        var all = new Entity[] { Info, D("Annot"), T("annot"), T("Annot"), T("Autre") };
        var p = LayerPlans.Rename(all, "Annot", "Notes");
        p.IsRefused.Should().BeFalse();
        var after = Apply(all, p);
        after.OfType<TextItem>().Count(t => t.Layer == "Notes").Should().Be(2);
        after.OfType<TextItem>().Count(t => t.Layer == "Autre").Should().Be(1);
        after.OfType<LayerDefinition>().Should().ContainSingle().Which.Name.Should().Be("Notes");
        p.Changes.Should().HaveCount(3);
    }

    [Fact]
    public void Rename_refusals()
    {
        var all = new Entity[] { Info, D("A"), D("B"), T("A") };
        LayerPlans.Rename(all, "A", "b").IsRefused.Should().BeTrue();      // pas de fusion
        LayerPlans.Rename(all, "0", "Z").IsRefused.Should().BeTrue();
        LayerPlans.Rename(all, "A", "0").IsRefused.Should().BeTrue();
        LayerPlans.Rename(all, "A", "VC_Z").IsRefused.Should().BeTrue();
        LayerPlans.Rename(all, "A", "").IsRefused.Should().BeTrue();
        LayerPlans.Rename(all, "Nope", "Z").IsRefused.Should().BeTrue();
        LayerPlans.Rename(all, "A", "A").Changes.Should().BeEmpty();
    }

    [Fact]
    public void Revue_M1_M2_generated_layers_stay_protected_whatever_the_case_typed()
    {
        var all = new Entity[] { Info, T("gen.strip"), T("Notes") };
        LayerPlans.Rename(all, "GEN.STRIP", "X").IsRefused.Should().BeTrue("renommer un calque généré, même saisi en majuscules");
        LayerPlans.Delete(all, "GEN.STRIP", "0").IsRefused.Should().BeTrue("supprimer un calque généré, même saisi en majuscules");
        LayerPlans.Delete(all, "Notes", "GEN.STRIP").IsRefused.Should().BeTrue("du contenu utilisateur ne passe jamais sur un calque généré");
        LayerTable.IsReserved("GEN.x").Should().BeTrue();
        LayerPlans.Delete(all, "Notes", "0").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Rename_case_only_is_allowed_and_current_follows()
    {
        var info = Info with { Settings = Info.Settings.With("layers.current", "A") };
        var all = new Entity[] { info, D("A"), T("A") };
        var p = LayerPlans.Rename(all, "A", "a2");
        var after = Apply(all, p);
        after.OfType<ProjectInfo>().Single().Settings["layers.current"].Should().Be("a2");
        LayerPlans.Rename(all, "A", "a").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Delete_reassigns_entities_removes_definition_and_current_follows()
    {
        var info = Info with { Settings = Info.Settings.With("layers.current", "X") };
        var all = new Entity[] { info, D("X"), D("Y"), T("x"), T("X") };
        var p = LayerPlans.Delete(all, "X");
        var after = Apply(all, p);
        after.OfType<TextItem>().Should().OnlyContain(t => t.Layer == "0");
        after.OfType<LayerDefinition>().Select(d => d.Name).Should().Equal("Y");
        after.OfType<ProjectInfo>().Single().Settings.ContainsKey("layers.current").Should().BeFalse();
        var p2 = LayerPlans.Delete(all, "X", "Y");
        Apply(all, p2).OfType<TextItem>().Should().OnlyContain(t => t.Layer == "Y");
        Apply(all, p2).OfType<ProjectInfo>().Single().Settings["layers.current"].Should().Be("Y");
    }

    [Fact]
    public void Delete_refusals()
    {
        var all = new Entity[] { Info, D("X"), T("X"), T("gen.auto") };
        LayerPlans.Delete(all, "0").IsRefused.Should().BeTrue();
        LayerPlans.Delete(all, "X", "X").IsRefused.Should().BeTrue();
        LayerPlans.Delete(all, "X", "Nope").IsRefused.Should().BeTrue();
        LayerPlans.Delete(all, "Nope").IsRefused.Should().BeTrue();
        LayerPlans.Delete(all, "gen.auto").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Assign_moves_entities_ignores_already_there_and_refuses_generated()
    {
        var a = T("A"); var b = T("B"); var g = T("gen.q");
        var all = new Entity[] { Info, D("A"), a, b, g };
        var p = LayerPlans.Assign(all, new[] { a.Id, b.Id }, "a");
        p.Changes.Should().ContainSingle();
        ((TextItem)p.Changes[0].After!).Layer.Should().Be("A");
        LayerPlans.Assign(all, new[] { a.Id, g.Id }, "A").IsRefused.Should().BeTrue();
        LayerPlans.Assign(all, new[] { a.Id }, "VC_X").IsRefused.Should().BeTrue();
        LayerPlans.Assign(all, new[] { a.Id }, "A").Changes.Should().BeEmpty();
        LayerPlans.Assign(all, new[] { b.Id }, "Nouveau").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Assign_bounds_ids()
    {
        var ids = Enumerable.Range(0, 5001).Select(_ => EntityId.New()).ToList();
        LayerPlans.Assign(new Entity[] { Info }, ids, "A").IsRefused.Should().BeTrue();
    }

    [Fact]
    public void SetCurrent_writes_setting_and_is_idempotent()
    {
        var all = new Entity[] { Info, D("P") };
        var p = LayerPlans.SetCurrent(all, "p");
        Apply(all, p).OfType<ProjectInfo>().Single().Settings["layers.current"].Should().Be("P");
        LayerPlans.SetCurrent(all, "0").Changes.Should().BeEmpty();
        LayerPlans.SetCurrent(all, "Nope").IsRefused.Should().BeTrue();
        LayerPlans.SetCurrent(Array.Empty<Entity>(), "0").IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Plans_are_pure()
    {
        var all = new Entity[] { Info, D("A"), T("A") };
        var snapshot = all.ToList();
        LayerPlans.Rename(all, "A", "B"); LayerPlans.Delete(all, "A");
        all.Should().Equal(snapshot);
    }

    [Theory]
    [InlineData("gen.report.bom")]
    [InlineData("VC_DXF")]
    [InlineData("vc_x")]
    public void Delete_refuses_generated_or_system_target(string target)
    {
        var all = new Entity[] { Info, T("Notes"), T(target) };
        var p = LayerPlans.Delete(all, "Notes", target);
        p.IsRefused.Should().BeTrue(); p.Changes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("gen.terminal.x")]
    [InlineData("VC_X")]
    public void SetCurrent_refuses_reserved_prefixes(string name)
    {
        var p = LayerPlans.SetCurrent(new Entity[] { Info, T(name) }, name);
        p.IsRefused.Should().BeTrue(); p.Changes.Should().BeEmpty();
    }

    [Fact]
    public void Define_Rename_Define_with_the_original_name_works_and_can_be_hidden()
    {
        var all = new List<Entity> { Info };
        all = Apply(all, LayerPlans.Define(all, "A", true, false, null, ""));
        all = Apply(all, LayerPlans.Rename(all, "A", "B"));
        var again = LayerPlans.Define(all, "A", true, false, null, "");
        again.IsRefused.Should().BeFalse();
        all = Apply(all, again);
        all.OfType<LayerDefinition>().Select(d => d.Id).Distinct().Should().HaveCount(2);
        // calque implicite « A » (entité) après renommage : masquable
        var all2 = new List<Entity> { Info, D("A") };
        all2 = Apply(all2, LayerPlans.Rename(all2, "A", "B"));
        all2.Add(T("A"));
        var hide = LayerPlans.Update(all2, "A", false, null, null, false);
        hide.IsRefused.Should().BeFalse(); hide.Changes.Should().ContainSingle();
    }
}
