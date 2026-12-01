using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Cables;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec P12 L2 : commandes au registre (raccourcis, I6), ViewModels des fenêtres (sans affichage), fils et navigation liée.</summary>
public class DailyCommandsUiTests
{
    private static readonly string[] Ids =
    {
        "component.edit.properties", "component.attribute.edit", "component.tag.assign", "wire.number.manual", "wire.break", "wire.trace",
        "wire.color.assign", "wire.length.calc", "cable.properties", "window.goto.related",
    };

    private static void Add(MainViewModel vm, params Entity[] es)
    {
        using var tx = vm.Doc.Begin("scène");
        foreach (var e in es) tx.Add(e);
        tx.Commit();
    }

    private static Wire Wire(MainViewModel vm, params (double X, double Y)[] p) =>
        new() { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>Bornes ElectricalScene (pins ±5) : borne haute (50 ; 100) — fil vertical — borne basse (50 ; 200) ; second fil isolé.</summary>
    private static (MainViewModel Vm, FakeUi Ui, Wire A, Wire B) WireVm(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var a = Wire(vm, (50, 105), (50, 150), (50, 195));
        var b = Wire(vm, (100, 105), (100, 195));
        Add(vm,
            new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = ElectricalScene.Term, Position = new Point2(50, 100) },
            new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio.FolioId, SymbolKey = ElectricalScene.Term, Position = new Point2(50, 200) },
            a, b);
        return (vm, ui, a, b);
    }

    [Fact]
    public void I6_l2_commands_are_registered_with_fr_en_titles_and_no_duplicated_shortcut()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        reg.Find("component.edit.properties")!.DefaultShortcut.Should().Be("Alt+Enter");
        reg.Find("window.goto.related")!.DefaultShortcut.Should().Be("Ctrl+Shift+G");
        reg.CommandFor("Alt+Enter").Should().Be("component.edit.properties");
        reg.All.Select(d => CommandRegistry.Normalize(d.DefaultShortcut)).Where(s => s != null).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void F2_on_a_wire_runs_the_manual_wire_number_on_the_potential()
    {
        using var rig = new Rig();
        var (vm, ui, a, _) = WireVm(rig);
        vm.ActiveFolio!.Selection.Set(new[] { a.Id });
        ui.Prompt = "101";
        vm.Registry.Execute(vm.Registry.CommandFor("F2")!).Should().BeTrue();
        vm.Doc.Get<Wire>(a.Id)!.Should().Match<Wire>(w => w.Number == "101" && w.NumberLocked);
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.number"));
        ui.Prompt = null;                                           // annulé : rien
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("wire.number.manual");
        vm.Doc.UndoHistory.Should().HaveCount(steps);
    }

    [Fact]
    public void Wire_break_tool_trace_and_escape()
    {
        using var rig = new Rig();
        var (vm, _, a, b) = WireVm(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("wire.break").Should().BeTrue();
        f.Tool.Should().BeOfType<WireBreakTool>();
        f.PointerMove(new Point2(50.3, 130.2), ModifierKeys.None);
        f.PointerDown(new Point2(50.3, 130.2), ModifierKeys.None);
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.break"));
        vm.Doc.All<Wire>().Should().HaveCount(3);
        f.Tool.Should().BeOfType<WireBreakTool>("l'outil reste actif");
        f.SendKey(ToolKey.Escape);
        f.Tool.Should().BeOfType<SelectTool>();

        f.Selection.Set(new[] { a.Id });
        int rev = vm.Doc.Revision;
        vm.Registry.Execute("wire.trace").Should().BeTrue();
        vm.Options.Trace.Should().NotBeNull();
        vm.Options.Trace!.Wires.Should().HaveCount(2).And.NotContain(b.Id);
        vm.TraceRows.Should().HaveCount(vm.Options.Trace.Wires.Count + vm.Options.Trace.Pins.Count);
        vm.Doc.Revision.Should().Be(rev);
        f.SendKey(ToolKey.Escape);
        vm.Options.Trace.Should().BeNull();
        vm.TraceRows.Should().BeEmpty();
    }

    [Fact]
    public void Wire_color_form_with_scope_and_invalid_code()
    {
        using var rig = new Rig();
        var (vm, ui, a, b) = WireVm(rig);
        vm.ActiveFolio!.Selection.Set(new[] { a.Id, b.Id });
        ui.FormEdit = fields => { FakeUi.Fill(fields, Text.Get("p12.l2.color.label"), "rd"); };
        vm.Registry.Execute("wire.color.assign").Should().BeTrue();
        vm.Doc.All<Wire>().Should().OnlyContain(w => w.Color == "RD");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.color"));
        ui.FormEdit = fields => FakeUi.Fill(fields, Text.Get("p12.l2.color.label"), "rose bonbon");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("wire.color.assign");
        ui.Messages.Should().Contain(m => m.StartsWith("form:"));
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        vm.Registry.Execute("wire.color.assign", new WireColorArgs("GNYE"));
        vm.Results.Should().Contain(r => r.Contains(Text.Format("p12.l2.color.gnye", 2)));
    }

    [Fact]
    public void Component_properties_and_tag_assign_through_the_forms()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(RealSymbols.Catalog());
        var folio = vm.ActiveFolio!.FolioId;
        var k1 = new Component { Id = EntityId.New(), Tag = "K1" };
        var coil = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 50), ComponentId = k1.Id, Tag = "K1" };
        var contact = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.ContactNo, Position = new Point2(150, 50), Tag = "K5" };
        Add(vm, k1, coil, contact);
        var f = vm.ActiveFolio;

        f.Selection.Set(new[] { coil.Id });
        ui.FormEdit = fields => { FakeUi.Fill(fields, Text.Get("p12.l2.props.function"), "P1"); FakeUi.Fill(fields, Text.Get("p12.l2.props.location"), "CAB1"); };
        vm.Registry.Execute(vm.Registry.CommandFor("Alt+Enter")!).Should().BeTrue();
        vm.Doc.Get<Component>(k1.Id)!.Attributes["function"].Should().Be("P1");
        vm.Doc.Get<Component>(k1.Id)!.Attributes["location"].Should().Be("CAB1");
        vm.Doc.Get<Component>(k1.Id)!.Tag.Should().Be("K1", "champ non modifié : non écrit");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.component.properties"));

        f.Selection.Set(new[] { coil.Id, contact.Id });
        IReadOnlyList<FormField>? seen = null;
        ui.FormEdit = fields => seen = fields;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("component.edit.properties");
        seen!.Single(x => x.Label == Text.Get("p12.l2.props.tag")).Text.Should().Be(Text.Get("p12.l2.mixed"));
        vm.Doc.UndoHistory.Should().HaveCount(steps, "rien de modifié : aucune transaction");

        f.Selection.Set(new[] { contact.Id });
        ui.FormEdit = fields => FakeUi.Fill(fields, Text.Get("p12.l2.tag.label"), "K1");
        vm.Registry.Execute("component.tag.assign").Should().BeTrue();
        vm.Doc.Get<SymbolInstance>(contact.Id)!.ComponentId.Should().Be(k1.Id);
        vm.Doc.Undo();
        vm.Doc.Get<SymbolInstance>(contact.Id)!.ComponentId.Should().BeNull();
    }

    [Fact]
    public void Attribute_grid_view_model_validates_then_applies_in_one_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(RealSymbols.Catalog());
        var k1 = new Component { Id = EntityId.New(), Tag = "K1", Attributes = ValueMap.Empty.With("function", "P1") };
        var coil = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 50), ComponentId = k1.Id };
        Add(vm, k1, coil);
        vm.ActiveFolio.Selection.Set(new[] { coil.Id });
        ui.AttributesEdit = g =>
        {
            g.HasComponent.Should().BeTrue();
            g.ComponentRows.Should().BeEmpty();
            g.ComponentRows.Add(new AttributeRow { Key = "location", Value = "+X" });
        };
        vm.Registry.Execute("component.attribute.edit");
        ui.Messages.Should().Contain(m => m.StartsWith("form:"));
        vm.Doc.Get<Component>(k1.Id)!.Attributes.Should().HaveCount(1);
        ui.AttributesEdit = g => { g.ComponentRows.Add(new AttributeRow { Key = "maker", Value = "ACME" }); g.SymbolRows.Add(new AttributeRow { Key = "note", Value = "n" }); };
        vm.Registry.Execute("component.attribute.edit");
        vm.Doc.Get<Component>(k1.Id)!.Attributes["maker"].Should().Be("ACME");
        vm.Doc.Get<Component>(k1.Id)!.Attributes["function"].Should().Be("P1");
        vm.Doc.Get<SymbolInstance>(coil.Id)!.Attributes["note"].Should().Be("n");
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.component.attributes"));
    }

    [Fact]
    public void Cable_properties_form_and_goto_related()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var term = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = ElectricalScene.Term, Position = new Point2(50, 100) };
        Add(vm, term);
        vm.Registry.Execute("terminal.strip.new", new NewStripArgs("X1"));
        var strip = vm.Doc.All<TerminalStrip>().Single();
        vm.Registry.Execute("terminal.add", new AddTerminalsArgs(1, strip.Id));
        var t = vm.Doc.All<Terminal>().Single();
        vm.Registry.Execute("terminal.assign-symbols", new AssignSymbolsArgs(new[] { t.Id }, new[] { term.Id }));
        vm.Registry.Execute("cable.new", new NewCableArgs(new CableSpec("W1", 3, 1.5, true)));
        var cable = vm.Doc.All<Cable>().Single();

        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("p12.l2.cable.f.section"), "2,5");
            FakeUi.Fill(fields, Text.Get("p12.l2.cable.f.length"), "12");
            FakeUi.Fill(fields, Text.Get("p12.l2.cable.f.from"), "X1");
        };
        vm.Registry.Execute("cable.properties", cable.Id).Should().BeTrue();
        var c = vm.Doc.Get<Cable>(cable.Id)!;
        (c.CrossSection, c.Length, c.From).Should().Be((2.5, 12.0, strip.Id));
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.cable.properties"));
        ui.FormEdit = fields => FakeUi.Fill(fields, Text.Get("p12.l2.cable.f.to"), "ZZ9");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.properties", cable.Id);
        ui.Messages.Should().Contain(m => m.StartsWith("warn:"));
        vm.Doc.UndoHistory.Should().HaveCount(steps);

        // aller à l'élément lié : symbole de borne → borne (cible unique, sélection logique)
        vm.ActiveFolio.Selection.Set(new[] { term.Id });
        vm.Registry.Execute(vm.Registry.CommandFor("Ctrl+Shift+G")!).Should().BeTrue();
        vm.SelectedLogical.Should().Be(t.Id);
        // depuis la borne : retour au symbole sur le folio
        vm.ActiveFolio.Selection.Clear();
        vm.Registry.Execute("window.goto.related").Should().BeTrue();
        vm.ActiveFolio.Selection.Ids.Should().Equal(term.Id);
    }

    [Fact]
    public void Wire_length_calc_logs_disclaimer_assumptions_and_rows_without_storing_anything()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var (vm, _, _, _) = WireVm(rig);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("wire.length.calc", 150.0).Should().BeTrue();
        vm.Doc.UndoHistory.Should().HaveCount(steps, "réserve inchangée (défaut 150 mm) : aucune transaction");
        vm.LastWireLengths.Should().NotBeNull();
        vm.Results.Should().Contain(r => r.Contains(Text.Get("x.disclaimer.calc")));
        vm.Results.Should().Contain(r => r.Contains(Text.Get("p12.l2.length.h3")));
        vm.Registry.Execute("wire.length.calc", 200.0);
        vm.Doc.UndoName.Should().Be(Text.Get("p12.tx.wire.reserve"));
        vm.LastWireLengths!.EndReserve.Should().Be(200);
        _ = ui;
    }
}
