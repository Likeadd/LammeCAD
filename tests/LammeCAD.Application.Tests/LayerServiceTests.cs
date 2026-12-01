using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Layers;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Potentials;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P14 L4-e [CRITIQUE] : service de calques, pointage, sélection, outils, I15, undo exact.</summary>
public class LayerServiceTests
{
    private static TextItem Txt(TestEnv t, string layer, double x = 10, double y = 10) =>
        t.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Layer = layer, Position = new Point2(x, y), Text = "ABC", Height = 5 });

    private static Dictionary<EntityId, Entity> State(TestEnv t) => t.Doc.Entities.ToDictionary(e => e.Id);

    [Fact]
    public void E1_hiding_a_layer_makes_entities_unpickable_in_one_undo_step_and_undo_restores()
    {
        var t = new TestEnv();
        var txt = Txt(t, "Annotations");
        var svc = new LayerService(t.Doc);
        t.Index.HitTest(t.Folio, new Point2(11, 10), 3).Should().Be(txt.Id);
        var before = State(t);
        int undo = t.Doc.UndoHistory.Count;
        svc.Apply(svc.PlanUpdate("annotations", false, null, null, false), "Calque").Should().BeTrue();
        t.Doc.UndoHistory.Count.Should().Be(undo + 1);
        t.Index.HitTest(t.Folio, new Point2(11, 10), 3).Should().BeNull();
        t.Index.InRect(t.Folio, new Rect2(0, 0, 100, 100), true).Should().BeEmpty();
        t.Doc.Undo();
        State(t).Should().BeEquivalentTo(before);
        t.Index.HitTest(t.Folio, new Point2(11, 10), 3).Should().Be(txt.Id);
    }

    [Fact]
    public void E2_locked_layer_is_unpickable_and_leaves_the_selection()
    {
        var t = new TestEnv();
        var a = Txt(t, "L");
        var b = Txt(t, "0", 50, 50);
        t.Selection.Set(new[] { a.Id, b.Id });
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanUpdate("L", null, true, null, false), "Calque");
        t.Selection.Ids.Should().BeEquivalentTo(new[] { b.Id });
        t.Index.InRect(t.Folio, new Rect2(0, 0, 100, 100), false).Should().BeEquivalentTo(new[] { b.Id });
        new LammeCAD.Application.Editing.EditService(t.Doc, t.Index).SelectAll(t.Folio).Should().BeEquivalentTo(new[] { b.Id });
        new LammeCAD.Application.Editing.EditService(t.Doc, t.Index).InvertSelection(t.Folio, Array.Empty<EntityId>()).Should().BeEquivalentTo(new[] { b.Id });
        t.Index.Query(t.Folio, new Rect2(0, 0, 100, 100)).Should().Contain(a.Id, "Query reste complet : le rendu dessine les calques verrouillés");
    }

    [Fact]
    public void Selected_entity_leaves_selection_when_assigned_to_a_hidden_layer()
    {
        var t = new TestEnv();
        var a = Txt(t, "0");
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("Cache", false, false, null, ""), "Calque");
        t.Selection.Set(new[] { a.Id });
        svc.Apply(svc.PlanAssign(new[] { a.Id }, "Cache"), "Calque");
        t.Selection.Count.Should().Be(0);
    }

    [Fact]
    public void E3_rename_is_one_transaction_and_refused_to_existing_name_without_changeset()
    {
        var t = new TestEnv();
        Txt(t, "annot"); Txt(t, "Annot"); Txt(t, "Autre");
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("Annot", true, false, null, ""), "Calque");
        svc.Apply(svc.PlanDefine("Autre", true, false, null, ""), "Calque");
        int undo = t.Doc.UndoHistory.Count;
        svc.Apply(svc.PlanRename("Annot", "Notes"), "Renommer le calque");
        t.Doc.UndoHistory.Count.Should().Be(undo + 1);
        t.Of<TextItem>().Count(x => x.Layer == "Notes").Should().Be(2);
        var refused = svc.PlanRename("Notes", "autre");
        refused.IsRefused.Should().BeTrue();
        var act = () => svc.Apply(refused, "x");
        act.Should().Throw<InvalidOperationException>();
        t.Doc.UndoHistory.Count.Should().Be(undo + 1);
    }

    [Fact]
    public void E4_delete_with_reassignment_then_undo_restores_exactly()
    {
        var t = new TestEnv();
        Txt(t, "X"); Txt(t, "x", 30, 30);
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("X", true, false, 0xFFFF0000, ""), "Calque");
        svc.Apply(svc.PlanSetCurrent("X"), "Calque");
        var before = State(t);
        svc.Apply(svc.PlanDelete("X"), "Supprimer le calque");
        t.Of<TextItem>().Should().OnlyContain(x => x.Layer == "0");
        t.Doc.All<LayerDefinition>().Should().BeEmpty();
        t.Doc.Info!.Settings.ContainsKey("layers.current").Should().BeFalse();
        t.Doc.Undo();
        State(t).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void Stale_plan_is_rejected_and_writes_nothing()
    {
        var t = new TestEnv();
        Txt(t, "A");
        var svc = new LayerService(t.Doc);
        var plan = svc.PlanRename("A", "B");
        Txt(t, "C");
        int undo = t.Doc.UndoHistory.Count;
        var act = () => svc.Apply(plan, "x");
        act.Should().Throw<StalePlanException>();
        t.Doc.UndoHistory.Count.Should().Be(undo);
    }

    [Fact]
    public void Identical_plan_writes_no_changeset()
    {
        var t = new TestEnv();
        var svc = new LayerService(t.Doc);
        int undo = t.Doc.UndoHistory.Count;
        svc.Apply(svc.PlanSetCurrent("0"), "x").Should().BeFalse();
        svc.Apply(svc.PlanUpdate("0", true, false, null, false), "x").Should().BeFalse();
        t.Doc.UndoHistory.Count.Should().Be(undo);
    }

    [Fact]
    public void Document_validation_rejects_duplicates_and_reserved_names_but_load_tolerates_odd_names()
    {
        var t = new TestEnv();
        void Add(LayerDefinition d) { using var tx = t.Doc.Begin("d"); tx.Add(d); tx.Commit(); }
        Add(new LayerDefinition { Id = EntityId.New(), Name = "A" });
        var dup = () => Add(new LayerDefinition { Id = EntityId.New(), Name = "a" });
        dup.Should().Throw<InvalidOperationException>();
        var reserved = () => Add(new LayerDefinition { Id = EntityId.New(), Name = "VC_X" });
        reserved.Should().Throw<ArgumentException>();
        var content = t.Doc.Entities.Append(new LayerDefinition { Id = EntityId.New(), Name = "VC_legacy" }).ToList();
        var d2 = LammeCAD.Application.Documents.ProjectDocument.CreateNew("Z");
        d2.Load(content.Where(e => e is not Folio && e is not ProjectInfo).Concat(new Entity[] { t.Doc.Info! }));
        d2.All<LayerDefinition>().Should().HaveCount(2);
    }

    [Fact]
    public void E6_layers_have_no_electrical_effect()
    {
        var t = new TestEnv();
        t.Wire(1, (0, 0), (50, 0)); t.Wire(2, (50, 0), (50, 40));
        t.Sym(0, 10);
        var svc = new LayerService(t.Doc);
        PotentialResult Calc() => new PotentialEngine(t.Catalog).Compute(t.Doc.All<FolioEntity>());
        var before = Calc();
        svc.Apply(svc.PlanDefine("Cache", false, true, 0xFFFF0000, ""), "Calque");
        svc.Apply(svc.PlanAssign(t.Of<FolioEntity>().Select(e => e.Id).ToList(), "Cache"), "Calque");
        svc.Apply(svc.PlanUpdate("0", false, true, null, false), "Calque");
        var after = Calc();
        after.Potentials.Select(p => p.Id).Should().Equal(before.Potentials.Select(p => p.Id));
        after.Potentials.Count.Should().Be(before.Potentials.Count);
        after.Issues.Count.Should().Be(before.Issues.Count);
    }

    [Fact]
    public void E8b_define_rename_define_accepts_the_original_name_again()
    {
        var t = new TestEnv();
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("A", true, false, null, ""), "x");
        svc.Apply(svc.PlanRename("A", "B"), "x");
        svc.Apply(svc.PlanDefine("A", true, false, null, ""), "x").Should().BeTrue();
        Txt(t, "A");
        svc.Apply(svc.PlanUpdate("A", false, null, null, false), "x").Should().BeTrue();
        svc.Table.Get("A").Visible.Should().BeFalse();
    }

    [Fact]
    public void E10_drawing_tools_create_on_the_current_layer()
    {
        var t = new TestEnv();
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("Puissance", true, false, null, ""), "Calque");
        svc.Apply(svc.PlanSetCurrent("Puissance"), "Calque");
        t.Ctx.CurrentLayer.Should().Be("Puissance");
        var wire = new WireTool(t.Ctx);
        Click(wire, 10, 10); Click(wire, 40, 10); wire.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single().Layer.Should().Be("Puissance");
        var line = new LineTool(t.Ctx);
        Click(line, 10, 60); Click(line, 40, 60);
        t.Of<GraphicShape>().Single().Layer.Should().Be("Puissance");
        var ins = new InsertSymbolTool(t.Ctx, TestEnv.SymKey);
        Click(ins, 100, 100);
        t.Of<SymbolInstance>().Single().Layer.Should().Be("Puissance");
        t.Ctx.PromptText = _ => "hello";
        Click(new TextTool(t.Ctx), 150, 100);
        t.Of<TextItem>().Single().Layer.Should().Be("Puissance");
    }

    [Property(MaxTest = 40)]
    public bool E8_random_operations_then_undo_restore_initial_state_and_names_stay_unique(int seed)
    {
        var rnd = new System.Random(seed);
        var t = new TestEnv();
        string[] names = { "A", "a", "B", "Notes", "Puissance", "0", "VC_X", "C", "" };
        for (int i = 0; i < 6; i++) Txt(t, names[rnd.Next(5)], i * 10, 10);
        var svc = new LayerService(t.Doc);
        var initial = State(t);
        int steps = 0;
        for (int k = 0; k < 25; k++)
        {
            string n = names[rnd.Next(names.Length)], m = names[rnd.Next(names.Length)];
            var texts = t.Of<TextItem>().Select(x => x.Id).ToList();
            int kind = rnd.Next(4);
            var plan = kind switch
            {
                0 => svc.PlanDefine(n, rnd.Next(2) == 0, false, null, ""),
                1 => svc.PlanRename(n, m),
                2 => svc.PlanDelete(n, m),
                _ => svc.PlanAssign(texts.Where(_ => rnd.Next(2) == 0).ToList(), n),
            };
            if (plan.IsRefused)
            {
                if (plan.Changes.Count != 0) return false;
                // oracle indépendant : un Define refusé = nom invalide ou calque déjà présent dans la table (jamais un refus à tort)
                if (kind == 0 && LayerTable.CheckName(n) == null && !LayerTable.Build(t.Doc.Entities).Contains(n)) return false;
                continue;
            }
            if (svc.Apply(plan, "op")) steps++;
            var defs = t.Doc.All<LayerDefinition>().Select(d => d.Name.ToUpperInvariant()).ToList();
            if (defs.Distinct().Count() != defs.Count) return false;
        }
        for (int i = 0; i < steps; i++) t.Doc.Undo();
        var now = State(t);
        return now.Count == initial.Count && initial.All(kv => now.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value));
    }
}
