using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layers;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Verification;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Reports;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Corrections des revues P14 L4-a/b (B-1, M-1) et L4-e (B1, M2, M3, M4).</summary>
public class ReviewFixesL4Tests
{
    private static TitleBlockTemplate Tpl(string? id) => new(id!, 100, 20, 10, 10,
        ValueList.Of(new Rect2(0, 10, 100, 0)),
        ValueList.Of(new TitleBlockCell(new Rect2(2, 8, 0, 0), "Lieu : ", "var.Lieu", 3, false, TextAnchor.BottomLeft, 20)));

    private static List<Entity> Base() => ProjectDocument.CreateNew("P").Entities.ToList();

    private static TitleBlockDefinition Def(string? id, bool nullTemplate = false) =>
        new() { Id = EntityId.New(), Name = "n", Template = nullTemplate ? null! : Tpl(id) };

    // ---------- B-1 ----------

    [Fact]
    public void B1_load_with_null_template_on_second_definition_throws_InvalidDataException()
    {
        var list = Base(); list.Add(Def("aaa")); list.Add(Def(null, nullTemplate: true));
        var act = () => ProjectDocument.CreateNew("Z").Load(list);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void B1_load_with_null_template_id_on_second_definition_throws_InvalidDataException()
    {
        var list = Base(); list.Add(Def("aaa")); list.Add(Def(null));
        var act = () => ProjectDocument.ValidateWhole(list);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void B1_duplicate_template_ids_are_refused_at_load()
    {
        var list = Base(); list.Add(Def("aaa")); list.Add(Def("AAA"));
        var act = () => ProjectDocument.ValidateWhole(list);
        act.Should().Throw<InvalidDataException>();
    }

    // ---------- M-1 ----------

    [Fact]
    public void M1_more_than_the_cap_of_definitions_is_refused_at_load()
    {
        var list = Base();
        for (int i = 0; i <= ProjectDocument.MaxDefinitions; i++) list.Add(Def("t" + i));
        var act = () => ProjectDocument.ValidateWhole(list);
        act.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void M1_validation_of_the_maximum_number_of_definitions_is_linear()
    {
        var list = Base();
        for (int i = 0; i < ProjectDocument.MaxDefinitions; i++) list.Add(Def("t" + i));
        ProjectDocument.ValidateWhole(list); // échauffement
        var sw = Stopwatch.StartNew();
        ProjectDocument.ValidateWhole(list);
        sw.ElapsedMilliseconds.Should().BeLessThan(500);
    }

    [Fact]
    public void M1_editing_cannot_exceed_the_cap()
    {
        var doc = ProjectDocument.CreateNew("P");
        var list = Base();
        for (int i = 0; i < ProjectDocument.MaxDefinitions; i++) list.Add(Def("t" + i));
        doc.Load(list);
        using var tx = doc.Begin("x");
        var act = () => tx.Add(Def("zzz"));
        act.Should().Throw<InvalidOperationException>();
    }

    // ---------- L4-e B1 ----------

    [Fact]
    public void LayerB1_current_layer_falls_back_to_default_when_the_setting_has_a_reserved_prefix()
    {
        var t = new TestEnv();
        foreach (var bad in new[] { "gen.report.bom", "VC_X" })
        {
            using (var tx = t.Doc.Begin("s")) { tx.Update(t.Doc.Info! with { Settings = t.Doc.Info!.Settings.With(LayerTable.CurrentKey, bad) }); tx.Commit(); }
            t.Ctx.CurrentLayer.Should().Be("0");
        }
    }

    // ---------- L4-e M2 ----------

    [Fact]
    public void LayerM2_selection_refuses_locked_or_hidden_entities_from_any_source()
    {
        var t = new TestEnv();
        var locked = t.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Layer = "L", Position = new Point2(1, 1), Text = "a", Height = 5 });
        var hidden = t.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Layer = "H", Position = new Point2(1, 1), Text = "b", Height = 5 });
        var free = t.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Layer = "0", Position = new Point2(1, 1), Text = "c", Height = 5 });
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanUpdate("L", null, true, null, false), "x");
        svc.Apply(svc.PlanUpdate("H", false, null, null, false), "x");
        t.Selection.Set(new[] { locked.Id, hidden.Id, free.Id });
        t.Selection.Ids.Should().BeEquivalentTo(new[] { free.Id });
        t.Selection.Clear();
        t.Selection.Add(new[] { locked.Id, hidden.Id });
        t.Selection.Count.Should().Be(0);
        t.Selection.Toggle(locked.Id);
        t.Selection.Count.Should().Be(0);
    }

    // ---------- L4-e M4 ----------

    [Fact]
    public void LayerM4_non_conforming_names_read_from_a_file_can_be_hidden_and_locked()
    {
        var t = new TestEnv();
        var list = t.Doc.Entities.ToList();
        foreach (var n in new[] { " Cotes", "gen.report", "VC_legacy" })
            list.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Layer = n, Position = new Point2(1, 1), Text = "x", Height = 5 });
        t.Doc.Load(list);
        var svc = new LayerService(t.Doc);
        foreach (var n in new[] { " Cotes", "gen.report", "VC_legacy" })
        {
            var plan = svc.PlanUpdate(n, false, true, null, false);
            plan.IsRefused.Should().BeFalse();
            var act = () => svc.Apply(plan, "x");
            act.Should().NotThrow();
            LayerTable.Build(t.Doc.Entities).Get(n).Visible.Should().BeFalse();
        }
    }

    [Fact]
    public void LayerM4_new_non_conforming_definitions_are_still_refused_by_the_document()
    {
        var t = new TestEnv();
        using var tx = t.Doc.Begin("d");
        var act = () => tx.Add(new LayerDefinition { Id = EntityId.New(), Name = "VC_new" });
        act.Should().Throw<ArgumentException>();
    }

    // ---------- L4-e M3 ----------

    [Fact]
    public void LayerM3_layers_change_neither_tagging_wire_report_verification_nor_crossrefs()
    {
        var t = new TestEnv();
        t.Wire(1, (0, 0), (50, 0)); t.Wire(2, (50, 0), (50, 40));
        t.Sym(0, 10); t.Sym(60, 10);
        var pots = new PotentialService(t.Doc, t.Catalog);
        var tagging = new TaggingService(t.Doc, t.Catalog, pots);
        var reports = new ReportService(t.Doc, t.Catalog, pots);
        var verif = new VerificationService(t.Doc, () => t.Catalog, () => null, () => pots.Result);
        object Snap() => new
        {
            Potentials = pots.Result,
            Tags = tagging.PlanTags(true),
            Wires = tagging.PlanWires(true),
            WireReport = reports.Run(ReportTemplates.Wires),
            Errors = reports.Run(ReportTemplates.Errors),
            Verification = verif.Run(),
            CrossRefs = CrossReferenceEngine.Build(t.Doc.Entities.ToList(), t.Catalog, pots.Result),
        };
        var before = Snap();
        var svc = new LayerService(t.Doc);
        svc.Apply(svc.PlanDefine("Cache", false, true, 0xFFFF0000, ""), "x");
        svc.Apply(svc.PlanAssign(t.Of<FolioEntity>().Select(e => e.Id).ToList(), "Cache"), "x");
        svc.Apply(svc.PlanUpdate("0", false, true, null, false), "x");
        Snap().Should().BeEquivalentTo(before, o => o.WithStrictOrdering());
    }
}
