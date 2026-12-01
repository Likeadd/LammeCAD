using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Verification;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using Xunit;
using static LammeCAD.TestSupport.DxfKit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec P15 L5-c critères X5 et X6 : une transaction, undo exact, plan refusé/périmé, import inerte (I20).</summary>
public class DxfImportServiceTests
{
    private sealed class MemorySource : IDxfFileSource
    {
        public readonly Dictionary<string, byte[]> Files = new();
        public int Reads;

        public byte[] Read(string path)
        {
            Reads++;
            return Files.TryGetValue(path, out var d) ? d : throw new FileNotFoundException(path);
        }
    }

    private const string Path1 = @"C:\plans\atelier.dxf";

    private static (TestEnv T, MemorySource Src, DxfImportService Svc) Setup(string? dxf = null)
    {
        var t = new TestEnv();
        var src = new MemorySource();
        src.Files[Path1] = Bytes(dxf ?? File(Header("AC1015", 4), LayerTable(("Murs", 1, 0), ("Vide", 2, 0)), "",
            Line("Murs", 0, 0, 10, 0), Circle("Murs", 5, 5, 2), TextEnt("0", 1, 1, 2.5, "K1"), Ent("SPLINE", Pair(8, "0"))));
        return (t, src, new DxfImportService(t.Doc, src));
    }

    private static Dictionary<EntityId, Entity> State(TestEnv t) => t.Doc.Entities.ToDictionary(e => e.Id);

    [Fact]
    public void X5_apply_is_one_transaction_undo_restores_the_initial_state_and_redo_replays()
    {
        var (t, src, svc) = Setup();
        var initial = State(t);
        var preview = svc.Preview(Path1, new DxfImportOptions(null));
        preview.Plan.IsRefused.Should().BeFalse(string.Join(";", preview.Plan.Refusals));
        State(t).Should().BeEquivalentTo(initial, "l'aperçu n'écrit rien");
        int steps = t.Doc.UndoHistory.Count;

        svc.Apply(preview).Should().Be(3);
        t.Doc.UndoHistory.Count.Should().Be(steps + 1);
        t.Doc.UndoName.Should().Contain("atelier.dxf");
        var after = State(t);
        after.Count.Should().Be(initial.Count + preview.Plan.Added.Count);
        t.Doc.Folios.Should().HaveCount(2);
        t.Doc.All<LayerDefinition>().Select(l => l.Name).Should().Equal("Murs");
        t.Doc.Folios.Last().Kind.Should().Be(FolioKind.Other);
        t.Doc.Folios.Last().Name.Should().Be("atelier");

        t.Doc.Undo();
        State(t).Should().BeEquivalentTo(initial);
        t.Doc.Redo();
        State(t).Should().BeEquivalentTo(after);
        src.Reads.Should().Be(1, "le fichier n'est lu qu'une fois");
    }

    [Fact]
    public void Apply_into_an_existing_folio_adds_only_graphics_and_layers()
    {
        var (t, _, svc) = Setup();
        var preview = svc.Preview(Path1, new DxfImportOptions(t.Folio, DxfPlacement.Scale, 1, new Point2(0, 100)));
        svc.Apply(preview);
        t.Doc.Folios.Should().HaveCount(1);
        t.Doc.EntitiesOf(t.Folio).Select(e => e.GetType()).Should().BeEquivalentTo(new[] { typeof(GraphicShape), typeof(GraphicShape), typeof(TextItem) });
    }

    [Fact]
    public void Replan_reuses_the_model_without_reading_the_file_and_keeps_the_seed()
    {
        var (t, src, svc) = Setup();
        var p1 = svc.Preview(Path1, new DxfImportOptions(t.Folio, DxfPlacement.Scale, 1, new Point2(0, 100)));
        var p2 = svc.Replan(p1, p1.Options with { Placement = DxfPlacement.Fit });
        src.Reads.Should().Be(1);
        p2.Seed.Should().Be(p1.Seed);
        p2.Model.Should().BeSameAs(p1.Model);
        p2.Plan.Added.Select(e => e.Id).Should().Equal(p1.Plan.Added.Select(e => e.Id));
        p2.Plan.Added.Should().NotEqual(p1.Plan.Added);
        var p3 = svc.Replan(p1, new DxfImportOptions(null));
        p3.Options.FolioName.Should().Be("atelier");
    }

    [Fact]
    public void X5_refused_plan_writes_no_change_set()
    {
        var (t, _, svc) = Setup(Simple(Ent("SPLINE", Pair(8, "0"))));
        int steps = t.Doc.UndoHistory.Count;
        var preview = svc.Preview(Path1, new DxfImportOptions(null));
        preview.Plan.IsRefused.Should().BeTrue();
        var act = () => svc.Apply(preview);
        act.Should().Throw<InvalidOperationException>().Which.Should().NotBeOfType<StalePlanException>();
        t.Doc.UndoHistory.Count.Should().Be(steps);
        var (t2, _, svc2) = Setup();
        var bad = svc2.Preview(Path1, new DxfImportOptions(EntityId.New()));
        bad.Plan.IsRefused.Should().BeTrue();
        svc2.Invoking(s => s.Apply(bad)).Should().Throw<InvalidOperationException>();
        t2.Doc.UndoHistory.Count.Should().Be(0);
    }

    [Fact]
    public void X5_document_modified_after_the_preview_throws_stale_plan_and_writes_nothing()
    {
        var (t, _, svc) = Setup();
        var preview = svc.Preview(Path1, new DxfImportOptions(null));
        t.Add(new TextItem { Id = EntityId.New(), FolioId = t.Folio, Text = "x" });
        var before = State(t);
        int steps = t.Doc.UndoHistory.Count;
        svc.Invoking(s => s.Apply(preview)).Should().Throw<StalePlanException>();
        State(t).Should().BeEquivalentTo(before);
        t.Doc.UndoHistory.Count.Should().Be(steps);
        svc.Apply(svc.Replan(preview, preview.Options)).Should().Be(3);
    }

    [Fact]
    public void Applying_the_same_preview_twice_is_stale()
    {
        var (t, _, svc) = Setup();
        var preview = svc.Preview(Path1, new DxfImportOptions(null));
        svc.Apply(preview);
        svc.Invoking(s => s.Apply(preview)).Should().Throw<StalePlanException>();
        t.Doc.Folios.Should().HaveCount(2);
    }

    [Fact]
    public void Undo_then_apply_is_stale_too_and_replan_gives_the_same_identifiers()
    {
        var (t, _, svc) = Setup();
        var preview = svc.Preview(Path1, new DxfImportOptions(null));
        svc.Apply(preview);
        t.Doc.Undo();
        svc.Invoking(s => s.Apply(preview)).Should().Throw<StalePlanException>();
        var again = svc.Replan(preview, preview.Options);
        svc.Apply(again);
        t.Doc.Entities.Select(e => e.Id).Should().Contain(preview.Plan.Added.Select(e => e.Id));
    }

    [Fact]
    public void Refused_files_throw_an_import_exception_and_leave_the_document_alone()
    {
        var (t, src, svc) = Setup();
        src.Files["bin"] = Bytes("AutoCAD Binary DXF\r\n\u001a\0").Concat(new byte[10]).ToArray();
        src.Files["ac"] = Bytes("AC1015").Concat(new byte[100]).ToArray();
        src.Files["bad"] = Bytes(Simple(Ent("LINE", Pair(8, "0"), Pair(10, "NaN"))));
        var before = State(t);
        svc.Invoking(s => s.Preview("bin", new DxfImportOptions(null))).Should().Throw<ImportException>().WithMessage("*DXF ASCII*");
        svc.Invoking(s => s.Preview("ac", new DxfImportOptions(null))).Should().Throw<ImportException>().WithMessage("*licence*");
        svc.Invoking(s => s.Preview("bad", new DxfImportOptions(null))).Should().Throw<ImportException>().WithMessage("*ligne*");
        State(t).Should().BeEquivalentTo(before);
        t.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void Import_during_a_transaction_is_refused()
    {
        var (t, _, svc) = Setup();
        using var tx = t.Doc.Begin("ouverte");
        svc.Invoking(s => s.Preview(Path1, new DxfImportOptions(null))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void An_entity_rejected_by_the_document_rolls_the_whole_import_back()
    {
        var (t, _, svc) = Setup();
        var preview = svc.Preview(Path1, new DxfImportOptions(t.Folio));
        var poisoned = preview with { Plan = preview.Plan with { Added = preview.Plan.Added.Concat(new Entity[] { new TextItem { Id = EntityId.New(), FolioId = EntityId.New(), Text = "x" } }).ToValueList() } };
        var before = State(t);
        svc.Invoking(s => s.Apply(poisoned)).Should().Throw<InvalidOperationException>();
        State(t).Should().BeEquivalentTo(before);
        t.Doc.UndoHistory.Should().BeEmpty();
    }

    [Fact]
    public void X6_import_overlapping_pins_changes_neither_potentials_tags_wire_report_nor_verification()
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
            Bom = reports.BuildBom(),
            Verification = verif.Run(),
            CrossRefs = CrossReferenceEngine.Build(t.Doc.Entities.ToList(), t.Catalog, pots.Result),
        };
        var before = Snap();
        var original = State(t);
        // lignes qui recouvrent les fils et les broches (axe Y retourné : y_mm = -y)
        var src = new MemorySource();
        src.Files["p.dxf"] = Bytes(Simple(Line("0", 0, 0, 50, 0), Line("0", 50, 0, 50, -40), Line("0", 0, 0, 0, -10), Circle("0", 5, -20, 1), TextEnt("0", 0, 0, 2, "K1")));
        var svc = new DxfImportService(t.Doc, src);
        var preview = svc.Preview("p.dxf", new DxfImportOptions(t.Folio, DxfPlacement.Scale, 1, new Point2(0, 0)));
        svc.Apply(preview).Should().Be(5);

        Snap().Should().BeEquivalentTo(before, o => o.WithStrictOrdering());
        pots.Result.Issues.Should().NotContain(i => i.Kind == IssueKind.UnconnectedPin && i.FolioId != t.Folio);
        foreach (var (id, e) in original) t.Doc.Get(id).Should().Be(e, "aucune entité existante n'est modifiée");
        t.Doc.Entities.Where(e => !original.ContainsKey(e.Id)).Should().OnlyContain(e => e is GraphicShape || e is TextItem);
        t.Doc.All<Wire>().Count().Should().Be(2);
        t.Doc.All<SymbolInstance>().Count().Should().Be(2);
    }
}
