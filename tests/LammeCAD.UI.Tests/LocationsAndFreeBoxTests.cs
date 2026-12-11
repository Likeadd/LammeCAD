using FluentAssertions;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.UI.Tests;

public class LocationsAndFreeBoxTests
{
    [Fact]
    public void Folio_properties_form_sets_title_type_number_and_location()
    {
        using var rig = new Rig();
        var ui = new FakeUi
        {
            FormEdit = fields =>
            {
                FakeUi.Fill(fields, Text.Get("folioprops.title"), "Équipements extérieurs");
                FakeUi.Fill(fields, Text.Get("folioprops.kind"), MainViewModel.KindLabel(FolioKind.SingleLine));
                FakeUi.Fill(fields, Text.Get("folioprops.label"), "12");
                FakeUi.Fill(fields, Text.Get("folioprops.location"), "+EXT");
            },
        };
        var vm = rig.Vm(ui);
        var id = vm.ActiveFolio!.FolioId;
        vm.Registry.Execute("folio.properties").Should().BeTrue();
        var f = vm.Doc.Get<Folio>(id)!;
        (f.Title, f.Kind).Should().Be(("Équipements extérieurs", FolioKind.SingleLine));
        vm.FolioSvc.Numbering.Label(f).Should().Be("12");
        vm.FolioSvc.Aspects(id).Location.Should().Be("EXT");
        ExplorerActions.For(ExplorerKind.Folio).Should().Contain("folio.properties");

        ui.FormEdit = fields => FakeUi.Fill(fields, Text.Get("folioprops.location"), "local pompe");
        vm.Registry.Execute("folio.properties");
        ui.Messages.Should().Contain(m => m.StartsWith("form: "), "localisation invalide refusée dans le formulaire");
        vm.FolioSvc.Aspects(id).Location.Should().Be("EXT");
    }

    [Fact]
    public void Location_frame_encloses_the_selection_and_symbols_inside_inherit_its_location()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(RealSymbols.Catalog());
        var folio = vm.ActiveFolio!;
        var q1 = new SymbolInstance { Id = EntityId.New(), FolioId = folio.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(100, 100) };
        var q2 = new SymbolInstance { Id = EntityId.New(), FolioId = folio.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(300, 200) };
        using (var tx = vm.Doc.Begin("init")) { tx.Add(q1); tx.Add(q2); tx.Commit(); }
        folio.Selection.Set(new[] { q1.Id });
        vm.Registry.Execute("draw.location.frame", new LocationFrameArgs("+EXT")).Should().BeTrue();
        var frame = vm.Doc.All<GraphicShape>().Single();
        frame.IsLocationFrame.Should().BeTrue();
        frame.Location.Should().Be("EXT");
        frame.Stroke.Dash.Should().Be(DashStyle.DashDot);
        LammeCAD.Domain.Tagging.LocationFrames.Bounds(frame).Contains(q1.Position).Should().BeTrue();
        LammeCAD.Domain.Tagging.LocationFrames.Bounds(frame).Contains(q2.Position).Should().BeFalse();
        vm.EffectiveLocation(q1, "").Should().Be(("EXT", LammeCAD.Domain.Tagging.LocationSource.Frame));
        vm.EffectiveLocation(q2, "").Value.Should().BeEmpty();
        vm.EffectiveLocation(q1, "L9").Should().Be(("L9", LammeCAD.Domain.Tagging.LocationSource.Device));

        folio.Selection.Set(new[] { q1.Id });
        vm.Properties.Rows.Should().Contain(r => r.Name == Text.Get("location.effective") && r.Text == "+EXT");

        folio.Selection.Set(new[] { frame.Id });
        vm.Registry.Execute("draw.location.frame", new LocationFrameArgs("LOCAL-POMPE"));
        vm.Doc.Get<GraphicShape>(frame.Id)!.Location.Should().Be("LOCAL-POMPE", "cadre sélectionné : sa localisation est modifiée");
        vm.Doc.All<GraphicShape>().Should().HaveCount(1);
    }

    [Fact]
    public void Free_box_is_a_generated_symbol_embedded_in_the_project_with_pins_and_a_tag_letter()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("draw.freebox", new FreeBoxArgs("U", "Variateur pompe", 40, 25, 3, 2)).Should().BeTrue();
        var sym = vm.Doc.All<SymbolInstance>().Single();
        sym.SymbolKey.Should().StartWith(MainViewModel.FreeBoxPrefix);
        var def = vm.Catalog.Find(sym.SymbolKey)!;
        def.FunctionLetter.Should().Be("U");
        def.ConnectionPoints.Select(p => p.Id).Should().Equal("E1", "E2", "E3", "S1", "S2");
        def.ConnectionPoints.Where(p => p.Id.StartsWith('E')).Should().OnlyContain(p => p.Position.Y == 0);
        def.ConnectionPoints.Where(p => p.Id.StartsWith('S')).Should().OnlyContain(p => p.Position.Y == 25);
        vm.Doc.All<EmbeddedSymbol>().Should().ContainSingle(e => e.Definition.Key == sym.SymbolKey, "le projet emporte la définition");
        vm.ActiveFolio!.Selection.Ids.Should().Equal(sym.Id);

        vm.Registry.Execute("tag.auto", true);
        vm.TagOf(vm.Doc.Get<SymbolInstance>(sym.Id)!).Should().Contain("U1");

        vm.Registry.Execute("draw.freebox", new FreeBoxArgs("u1", "x"));
        vm.Doc.All<SymbolInstance>().Should().HaveCount(1, "lettre invalide : rien n'est posé");
    }

    [Fact]
    public void Cabinet_template_creates_the_example_dossier()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });
        vm.Registry.Execute("file.new.template", new NewFromTemplateArgs("cabinet-a3", "Station de pompage"));
        vm.Doc.Folios.Should().HaveCount(12);
        vm.Doc.Folios.Select(f => f.Kind).Should().Contain(FolioKind.Layout);
        var outside = vm.Doc.Folios.Single(f => f.Name == "Extérieur");
        vm.FolioSvc.Aspects(outside.Id).Location.Should().Be("EXT");
    }
}
