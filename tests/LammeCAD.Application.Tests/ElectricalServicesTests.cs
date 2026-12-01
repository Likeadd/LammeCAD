using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Plc;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

public class ElectricalServicesTests
{
    private sealed class Rig
    {
        public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("T");
        public InMemorySymbolCatalog Catalog { get; } = ElectricalScene.Catalog();
        public EntityId Folio => Doc.Folios.First().Id;
        public TerminalService Terminals { get; }
        public CableService Cables { get; }
        public PlcService Plcs { get; }
        public PlcTemplateLibrary Library { get; } = PlcTemplateLibrary.Generic();

        public Rig()
        {
            var pots = new PotentialService(Doc, Catalog);
            Terminals = new TerminalService(Doc, Catalog, pots);
            Cables = new CableService(Doc, Catalog, pots);
            Plcs = new PlcService(Doc, Catalog, pots, Library);
        }

        public Dictionary<EntityId, string> Snap() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

        /// <summary>Vérifie qu'une action = une étape d'annulation, que l'annulation restaure l'état exact et que le rétablissement le rejoue.</summary>
        public void OneStep(Action action)
        {
            var before = Snap();
            int steps = Doc.UndoHistory.Count;
            action();
            Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
            var after = Snap();
            after.Should().NotEqual(before);
            Doc.Undo();
            Snap().Should().BeEquivalentTo(before);
            Doc.Redo();
            Snap().Should().BeEquivalentTo(after);
        }
    }

    [Fact]
    public void Terminals_are_added_and_numbered_in_one_transaction_and_existing_numbers_are_kept()
    {
        var r = new Rig();
        TerminalStrip strip = null!;
        r.OneStep(() => strip = r.Terminals.CreateStrip("X1"));
        r.OneStep(() => r.Terminals.AddTerminals(strip.Id, 6));
        TerminalNumbering(r, strip).Should().Equal("1", "2", "3", "4", "5", "6");

        // une borne verrouillée « 9 » : l'ajout suivant ne renumérote rien
        var t3 = r.Doc.All<Terminal>().Single(t => t.Number == "3");
        using (var tx = r.Doc.Begin("verrou")) { tx.Update(t3 with { Number = "9", NumberLocked = true }); tx.Commit(); }
        r.OneStep(() => r.Terminals.AddTerminals(strip.Id, 2));
        TerminalNumbering(r, strip).Should().Equal("1", "2", "9", "4", "5", "6", "3", "7");   // premiers numéros libres
    }

    private static string[] TerminalNumbering(Rig r, TerminalStrip s) =>
        LammeCAD.Domain.Terminals.TerminalNumbering.Ordered(r.Doc.Entities.ToList(), s.Id).Select(t => t.Number).ToArray();

    [Fact]
    public void Duplicate_strip_tag_and_invalid_counts_are_refused_without_writing()
    {
        var r = new Rig();
        var s = r.Terminals.CreateStrip("X1");
        int steps = r.Doc.UndoHistory.Count;
        r.Terminals.Invoking(t => t.CreateStrip(" X1 ")).Should().Throw<InvalidOperationException>();
        r.Terminals.Invoking(t => t.CreateStrip("")).Should().Throw<ArgumentException>();
        r.Terminals.Invoking(t => t.AddTerminals(s.Id, 0)).Should().Throw<ArgumentException>();
        r.Terminals.Invoking(t => t.AddTerminals(s.Id, 1, levels: 17)).Should().Throw<ArgumentException>();
        r.Terminals.Invoking(t => t.AddTerminals(EntityId.New(), 1)).Should().Throw<InvalidOperationException>();
        r.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Bridge_is_one_step_and_a_single_terminal_bridge_is_refused()
    {
        var r = new Rig();
        var s = r.Terminals.CreateStrip("X1");
        var ts = r.Terminals.AddTerminals(s.Id, 3);
        r.OneStep(() => r.Terminals.SetBridge(ts.Take(2).Select(t => t.Id).ToList(), "B1"));
        r.Doc.All<Terminal>().Count(t => t.Levels[0].Bridge == "B1").Should().Be(2);
        r.Terminals.Invoking(t => t.SetBridge(new[] { ts[2].Id }, "B2")).Should().Throw<ArgumentException>();
        r.Terminals.Invoking(t => t.SetBridge(new[] { ts[0].Id, ts[1].Id }, "B2", level: 2)).Should().Throw<ArgumentException>();
        r.OneStep(() => r.Terminals.SetBridge(ts.Take(2).Select(t => t.Id).ToList(), ""));
        r.Doc.All<Terminal>().Should().OnlyContain(t => t.Levels[0].Bridge == "");
    }

    [Fact]
    public void Cable_is_created_with_default_cores_and_check_reports_a_missing_core_assignment()
    {
        var r = new Rig();
        var d = ElectricalScene.DrawCabling(r.Doc, r.Folio);
        var x1 = r.Terminals.CreateStrip("X1");
        var x2 = r.Terminals.CreateStrip("X2");
        var t1 = r.Terminals.AddTerminals(x1.Id, 4);
        var t2 = r.Terminals.AddTerminals(x2.Id, 4);
        r.Terminals.LinkSymbols(t1.Select(t => t.Id).ToList(), d.Top.Select(s => s.Id).ToList()).Should().Be(4);
        r.Terminals.LinkSymbols(t2.Select(t => t.Id).ToList(), d.Bottom.Select(s => s.Id).ToList());

        Cable w1 = null!;
        r.OneStep(() => w1 = r.Cables.Create(new CableSpec("W1", 4, 2.5, true), "H07RN-F", x1.Id, x2.Id));
        r.Cables.CoresOf(w1.Id).Select(k => k.Color).Should().Equal("GNYE", "BN", "BK", "GY");
        r.Cables.Check().Select(i => i.Kind).Should().Contain(CableIssueKind.CoreUnassigned);

        r.OneStep(() => r.Cables.AssignWires(w1.Id, d.Wires.Select(w => w.Id).ToList()).Should().Be(4));
        r.Cables.Check().Should().BeEmpty();

        var core = r.Cables.CoresOf(w1.Id)[3];
        r.OneStep(() => r.Cables.SetWire(core.Id, null));
        r.Cables.Check().Should().ContainSingle(i => i.Kind == CableIssueKind.CoreUnassigned && i.Subject == core.Id);
    }

    [Theory]
    [InlineData("W1 4G2,5", "W1", 4, 2.5, true)]
    [InlineData("W2 3x1.5", "W2", 3, 1.5, false)]
    [InlineData("  W3  12X0,75 ", "W3", 12, 0.75, false)]
    public void Cable_designation_is_parsed(string text, string tag, int cores, double section, bool pe)
    {
        CableSpec.TryParse(text, out var s).Should().BeTrue();
        s.Should().Be(new CableSpec(tag, cores, section, pe));
    }

    [Theory]
    [InlineData("")]
    [InlineData("W1")]
    [InlineData("W1 0G2,5")]
    [InlineData("W1 4G")]
    [InlineData("W1 99999x1")]
    public void Invalid_cable_designation_is_rejected(string text) => CableSpec.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void Core_with_a_deleted_wire_is_reported_as_missing_wire()
    {
        var r = new Rig();
        var d = ElectricalScene.DrawCabling(r.Doc, r.Folio, 1);
        var x1 = r.Terminals.CreateStrip("X1");
        var w = r.Cables.Create(new CableSpec("W1", 1, 2.5, false), "", x1.Id, x1.Id);
        r.Cables.AssignWires(w.Id, new[] { d.Wires[0].Id });
        using (var tx = r.Doc.Begin("suppression du fil")) { tx.Remove(d.Wires[0].Id); tx.Commit(); }
        r.Cables.Check().Should().Contain(i => i.Kind == CableIssueKind.MissingWire);
        r.Cables.Invoking(c => c.SetWire(r.Cables.CoresOf(w.Id)[0].Id, EntityId.New())).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Strip_folio_is_generated_in_one_step_regenerated_idempotently_and_keeps_user_content()
    {
        var r = new Rig();
        var d = ElectricalScene.DrawCabling(r.Doc, r.Folio, 3);
        var x1 = r.Terminals.CreateStrip("X1");
        var ts = r.Terminals.AddTerminals(x1.Id, 3);
        r.Terminals.LinkSymbols(ts.Select(t => t.Id).ToList(), d.Top.Select(s => s.Id).ToList());

        int folios = r.Doc.Folios.Count();
        r.OneStep(() => r.Terminals.GenerateFolios(x1.Id).Should().BeGreaterThan(0));
        var gen = r.Doc.Folios.Where(f => f.Kind == FolioKind.Terminal).ToList();
        gen.Should().HaveCount(1);
        r.Doc.Folios.Count().Should().Be(folios + 1);
        var snap = r.Snap();
        r.Terminals.GenerateFolios(x1.Id).Should().Be(0, "régénération idempotente");
        r.Snap().Should().BeEquivalentTo(snap);

        // contenu de l'utilisateur sur le folio généré, puis ajout d'une borne et régénération
        var note = new TextItem { Id = EntityId.New(), FolioId = gen[0].Id, Position = new Point2(20, 20), Text = "note", Layer = "" };
        using (var tx = r.Doc.Begin("note")) { tx.Add(note); tx.Commit(); }
        r.Terminals.AddTerminals(x1.Id, 2);
        r.OneStep(() => r.Terminals.GenerateFolios(x1.Id).Should().BeGreaterThan(0));
        r.Doc.Get<TextItem>(note.Id).Should().NotBeNull();

        // bornier supprimé : plus de régénération possible
        r.Terminals.RemoveStrip(x1.Id);
        r.Terminals.Invoking(t => t.GenerateFolios(x1.Id)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Regenerating_an_emptied_strip_removes_its_generated_folio_in_one_step()
    {
        var r = new Rig();
        var x1 = r.Terminals.CreateStrip("X1");
        var ts = r.Terminals.AddTerminals(x1.Id, 2);
        r.Terminals.GenerateFolios(x1.Id);
        r.Doc.Folios.Count(f => f.Kind == FolioKind.Terminal).Should().Be(1);
        r.Terminals.RemoveTerminals(ts.Select(t => t.Id));
        r.OneStep(() => r.Terminals.GenerateFolios(x1.Id).Should().BeGreaterThan(0));
        r.Doc.Folios.Count(f => f.Kind == FolioKind.Terminal).Should().Be(0);
    }

    [Fact]
    public void Plc_is_created_from_a_template_addressed_assigned_and_its_io_folio_generated()
    {
        var r = new Rig();
        var file = r.Library.Files[0];
        PlcDevice plc = null!;
        r.OneStep(() => plc = r.Plcs.CreatePlc("A1", file));
        IoModule di = null!;
        r.OneStep(() => di = r.Plcs.AddModule(plc.Id, file.Find("gen.di16")!));
        r.Plcs.PointsOf(di.Id).Should().HaveCount(16);
        r.Plcs.PointsOf(di.Id).Should().OnlyContain(p => p.Address == "");

        r.OneStep(() => r.Plcs.AutoAddress().Should().Be(16));
        var pts = r.Plcs.PointsOf(di.Id);
        pts[0].Address.Should().Be("%IX0.0");
        pts[15].Address.Should().Be("%IX1.7");
        r.Plcs.AutoAddress().Should().Be(0, "adressage idempotent");

        var syms = ElectricalScene.DrawPlcInputs(r.Doc, r.Folio, 4);
        r.OneStep(() => r.Plcs.AssignSymbols(pts.Take(4).Select(p => p.Id).ToList(), syms.Select(s => s.Id).ToList()).Should().Be(4));
        r.Plcs.Check().Count(i => i.Kind == PlcIssueKind.Unassigned).Should().Be(12);
        r.Plcs.BuildTable().Rows.Should().HaveCount(16);

        r.OneStep(() => r.Plcs.GenerateFolios(plc.Id).Should().BeGreaterThan(0));
        r.Doc.Folios.Count(f => f.Kind == FolioKind.Plc).Should().BeGreaterThan(0);
        var snap = r.Snap();
        r.Plcs.GenerateFolios(plc.Id).Should().Be(0);
        r.Snap().Should().BeEquivalentTo(snap);

        r.Plcs.Invoking(p => p.AssignSymbols(new[] { pts[5].Id }, new[] { EntityId.New() })).Should().Throw<InvalidOperationException>();
        r.Plcs.Invoking(p => p.CreatePlc("A1", file)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Removing_a_plc_cascades_in_one_step()
    {
        var r = new Rig();
        var file = r.Library.Files[0];
        var plc = r.Plcs.CreatePlc("A1", file);
        r.Plcs.AddModule(plc.Id, file.Find("gen.mix")!);
        r.OneStep(() => r.Plcs.RemovePlc(plc.Id));
        r.Doc.All<IoPoint>().Should().BeEmpty();
    }

    [Fact]
    public void Wizard_preview_matches_what_apply_creates_in_one_step()
    {
        var r = new Rig();
        var w = new PlcIoWizard(r.Plcs, r.Doc, r.Catalog) { PlcTag = "A7" };
        w.Step.Should().Be(WizardStep.Plc);
        w.Cards.Add(new WizardCard(w.Template!.Find("gen.di16")!, 1));
        w.Cards.Add(new WizardCard(w.Template!.Find("gen.do16")!, 1));
        w.InputStart = 4;
        w.OutputStart = 2;
        w.Format = PlcAddressFormat.German;
        var steps = new List<WizardStep>();
        while (w.Step != WizardStep.Preview) { w.Next().Should().BeTrue(); steps.Add(w.Step); }
        steps.Should().Equal(WizardStep.Cards, WizardStep.Range, WizardStep.Format, WizardStep.Preview);
        var preview = w.Preview();
        preview.Should().HaveCount(32);
        preview[0].Address.Should().Be("E4.0");
        preview.First(p => p.Type == IoType.DO).Address.Should().Be("A2.0");
        r.Doc.All<PlcDevice>().Should().BeEmpty("l'aperçu n'écrit rien");

        r.OneStep(() => w.Apply());
        var points = r.Doc.All<IoPoint>().OrderBy(p => p.Type).ThenBy(p => p.Channel).Select(p => (p.Type, p.Channel, p.Address)).ToList();
        points.Should().BeEquivalentTo(preview.Select(p => (p.Type, p.Channel, p.Address)));
        r.Doc.All<PlcDevice>().Single().Addressing.Should().Be(PlcAddressFormat.German);
    }

    [Fact]
    public void Wizard_refuses_incomplete_or_duplicate_input()
    {
        var r = new Rig();
        r.Plcs.CreatePlc("A1", r.Library.Files[0]);
        var w = new PlcIoWizard(r.Plcs, r.Doc, r.Catalog) { PlcTag = "A1" };
        w.Error.Should().Contain("existe déjà");
        w.Next().Should().BeFalse();
        w.PlcTag = "A2";
        w.Next().Should().BeTrue();
        w.Next().Should().BeFalse("aucune carte");
        w.Invoking(x => x.Apply()).Should().Throw<InvalidOperationException>();
        w.Back().Should().BeTrue();
        w.Back().Should().BeFalse();
    }

    [Fact]
    public void Wizard_adds_cards_to_an_existing_plc_keeping_its_range_and_format()
    {
        var r = new Rig();
        var plc = r.Plcs.CreatePlc("A1", r.Library.Files[0], PlcAddressFormat.Simple, 10, 20);
        var w = new PlcIoWizard(r.Plcs, r.Doc, r.Catalog) { ExistingPlc = plc.Id };
        w.InputStart.Should().Be(10);
        w.Format.Should().Be(PlcAddressFormat.Simple);
        w.Cards.Add(new WizardCard(w.Template!.Find("gen.di16")!, 2));
        r.OneStep(() => w.Apply());
        r.Doc.All<IoModule>().Select(m => m.Slot).Should().BeEquivalentTo(new[] { 1, 2 });
        r.Doc.All<IoPoint>().Where(p => p.Address == "I10.0").Should().HaveCount(1);
        r.Doc.All<IoPoint>().Where(p => p.Address == "I12.0").Should().HaveCount(1);
    }

    [Fact]
    public void Reports_on_1000_terminals_stay_within_a_generous_budget()
    {
        var r = new Rig();
        var times = new List<long>();
        for (int i = 0; i < 3; i++)
        {
            var sw = Stopwatch.StartNew();
            var s2 = r.Terminals.CreateStrip("P" + i);
            r.Terminals.AddTerminals(s2.Id, 1000);
            r.Terminals.AutoNumber(true);
            r.Terminals.BuildReport();
            times.Add(sw.ElapsedMilliseconds);
        }
        times.Order().ElementAt(1).Should().BeLessThan(20_000, "seuil large : garde-fou contre une explosion, pas une mesure");
    }

    [Fact]
    public void Navigation_resolves_logical_objects_to_drawn_entities()
    {
        var r = new Rig();
        var d = ElectricalScene.DrawCabling(r.Doc, r.Folio, 2);
        var x1 = r.Terminals.CreateStrip("X1");
        var ts = r.Terminals.AddTerminals(x1.Id, 2);
        ElectricalNavigation.DrawingTarget(r.Doc, ts[0].Id).Should().BeNull("non dessinée");
        r.Terminals.LinkSymbols(new[] { ts[1].Id }, new[] { d.Top[1].Id });
        ElectricalNavigation.DrawingTarget(r.Doc, ts[1].Id).Should().Be(d.Top[1].Id);
        ElectricalNavigation.DrawingTarget(r.Doc, x1.Id).Should().Be(d.Top[1].Id, "premier niveau dessiné du bornier");
        var w = r.Cables.Create(new CableSpec("W1", 2, 1.5, false));
        r.Cables.AssignWires(w.Id, new[] { d.Wires[0].Id });
        ElectricalNavigation.DrawingTarget(r.Doc, w.Id).Should().Be(d.Wires[0].Id);
        ElectricalNavigation.DrawingTarget(r.Doc, d.Wires[1].Id).Should().Be(d.Wires[1].Id);
        ElectricalNavigation.DrawingTarget(r.Doc, EntityId.New()).Should().BeNull();
    }
}
