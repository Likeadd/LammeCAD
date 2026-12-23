using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Automation;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Automation;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Automatismes dans l'interface : assistant départ-moteur, liste des récepteurs, propositions, contacts restants, report à l'affectation.</summary>
[Collection("MainWindow")]
public class AutomationUiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi ui, bool articles = true)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(Iec.Value);
        vm.MacroWindowOpener = null;
        vm.ProposalsOpener = null;
        vm.InstallationOpener = null;
        if (articles)
        {
            vm.Registry.Execute("catalog.create", new CreateCatalogArgs(rig.Project("articles.vlib"), "EUR"));
            foreach (var a in AutomationKit.Catalog().All) vm.ArticleCatalog!.Upsert(a);
        }
        return vm;
    }

    private static Component Comp(MainViewModel vm, string letters) => vm.Doc.All<Component>().First(c => c.Tag.TrimStart('-').TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') == letters);

    private static void PlaceFeeder(MainViewModel vm, double kw)
    {
        vm.Registry.Execute("auto.motor.feeder", new MotorFeederArgs("Pompe", new MotorFeederRequest(kw))).Should().BeTrue();
        vm.ActiveFolio!.PointerDown(new Point2(100, 80), ModifierKeys.None);
    }

    [Fact]
    public void The_assistant_sizes_the_feeder_and_places_it_in_one_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi { FormEdit = f => { FakeUi.Fill(f, Text.Get("auto.f.name"), "Pompe P1"); FakeUi.Fill(f, Text.Get("auto.f.power"), "4"); FakeUi.Fill(f, Text.Get("auto.f.length"), "150"); } };
        var vm = Vm(rig, ui);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("auto.motor.feeder").Should().BeTrue();
        ui.Questions.Should().Be(1, "le matériel choisi est montré avant la pose");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.ActiveFolio!.PointerDown(new Point2(100, 80), ModifierKeys.None);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        Comp(vm, "Q").ArticleRef.Should().Be("A-DM-6-10");
        Comp(vm, "KM").Attributes[ReferenceData.Contacts].Should().Be("3P+1NO+1NC");
        vm.Doc.All<TextItem>().Should().Contain(t => t.Text == "Pompe P1");
        vm.Doc.All<Cable>().Single().Length.Should().Be(150);
    }

    [Fact]
    public void An_unreadable_power_is_refused_and_a_refusal_places_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false, FormEdit = f => FakeUi.Fill(f, Text.Get("auto.f.power"), "beaucoup") };
        var vm = Vm(rig, ui, articles: false);
        vm.Registry.Execute("auto.motor.feeder");
        ui.Messages.Should().Contain(m => m.Contains(Text.Get("auto.err.power")));
        ui.FormEdit = _ => { };
        vm.Registry.Execute("auto.motor.feeder");
        vm.ActiveFolio!.PointerDown(new Point2(100, 80), ModifierKeys.None);
        vm.Doc.All<Component>().Should().BeEmpty();
    }

    [Fact]
    public void A_list_of_loads_is_drawn_with_its_equipment()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var w = new InstallationViewModel(vm);
        w.Rows.Should().ContainSingle();
        w.Rows[0].Power = "4";
        w.Rows[0].Equipment.Should().Be("A-DM-6-10, A-CT-9-24Vcc");
        w.Rows[0].Current.Should().Be("8,5 A");
        w.Rows[0].Length = "loin";
        w.Rows[0].Equipment.Should().Be(Text.Get("auto.err.length"));
        w.Rows[0].Length = "150";
        w.Rows[0].Section.Should().Be("2,5 mm² (4,4 %)");
        w.Add();
        w.Rows[1].Power = "x";
        w.Generate().Should().BeFalse();
        ui.Messages.Should().Contain(m => m.Contains(Text.Get("auto.err.power")));
        w.Rows[1].Power = "3";
        w.Rows[1].Start = MotorStart.Drive;
        int folios = vm.Doc.Folios.Count(), steps = vm.Doc.UndoHistory.Count;
        w.Generate().Should().BeTrue();
        vm.Doc.Folios.Count().Should().Be(folios + 3);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.ActiveFolio!.FolioId.Should().Be(vm.Doc.Folios.Single(f => f.Name == w.Rows[0].Name).Id);
    }

    [Fact]
    public void A_table_fills_the_list_of_loads()
    {
        using var rig = new Rig();
        var ui = new FakeUi { OpenFile = rig.Project("recepteurs.csv") };
        File.WriteAllText(ui.OpenFile, "Nom;Puissance;Démarrage;Courant;Longueur\nPompe;4;direct;8,2;35\nTapis;1,5;variateur;\nErreur;;;\n");
        var w = new InstallationViewModel(Vm(rig, ui));
        w.Import();
        w.Rows.Select(r => (r.Name, r.Power, r.Start, r.Amps, r.Length)).Should().Equal(("Pompe", "4", MotorStart.Direct, "8,2", "35"), ("Tapis", "1,5", MotorStart.Drive, "", ""));
        w.Status.Should().Be(Text.Format("auto.inst.imported", 2, 1));
    }

    [Fact]
    public void A_load_can_be_a_lighting_circuit()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi());
        foreach (var x in AutomationKit.CircuitArticles()) vm.ArticleCatalog!.Upsert(x);
        var w = new InstallationViewModel(vm);
        w.Manufacturers.Should().Contain("FICTIF B");
        w.Rows[0].StartIndex = w.Starts.ToList().IndexOf(InstallationPlanner.UseLabel(CircuitUse.Lighting));
        w.Rows[0].Circuit.Should().Be(CircuitUse.Lighting);
        w.Rows[0].Power = "0,8";
        w.Rows[0].Equipment.Should().Be("A-DD-10-1P+N-CA30");
        w.Rows[0].Section.Should().Be("1,5 mm²");
        w.Rows[0].StartIndex = 0;
        w.Rows[0].Circuit.Should().BeNull();
        w.Rows[0].StartIndex = w.Starts.Count - 1;
        w.Generate().Should().BeTrue();
        vm.Doc.All<SymbolInstance>().Should().Contain(s => s.SymbolKey == "iec.prot.rcbo4p");
    }

    [Fact]
    public void Proposals_follow_the_schematic_and_are_applied_at_once()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi());
        PlaceFeeder(vm, 1.5);
        var w = new ProposalsViewModel(vm);
        w.AutomaticCount.Should().Be(0);
        vm.Automation.SetMotor(vm.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.motor.3ph").Id, 7.5, null).Should().BeTrue();
        w.Refresh();
        w.AutomaticCount.Should().BeGreaterThanOrEqualTo(3);
        var breaker = w.Rows.Single(r => r.Advice.Kind == AdviceKind.BreakerRange);
        breaker.Action.Should().Be(Text.Format("auto.act.replace", "A-DM-13-18"));
        w.Show(breaker);
        vm.ActiveFolio!.Selection.Ids.Should().Equal(breaker.Advice.Subject);
        w.Run(breaker);
        Comp(vm, "Q").ArticleRef.Should().Be("A-DM-13-18");
        w.ApplyAll();
        w.AutomaticCount.Should().Be(0);
        Comp(vm, "KM").ArticleRef.Should().Be("A-CT-18-24Vcc");
    }

    [Fact]
    public void Assigning_a_reference_copies_its_data_in_the_same_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi());
        PlaceFeeder(vm, 1.5);
        vm.ActiveFolio!.Selection.Set(new[] { vm.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.coil.contactor").Id });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("component.article.assign", "A-CT-18-24Vcc").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        Comp(vm, "KM").Attributes[ReferenceData.Rating].Should().Be("18");
        vm.Doc.Undo();
        Comp(vm, "KM").Attributes[ReferenceData.Rating].Should().Be("9");
        vm.Registry.Execute("auto.reference.sync").Should().BeTrue();
    }

    [Fact]
    public void Remaining_contacts_are_placed_one_after_another_then_the_tool_stops()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("article.insert", new ArticleInsertArgs("A-CT-9-24Vcc")).Should().BeTrue();
        f.PointerDown(new Point2(100, 100), ModifierKeys.None);
        f.Selection.Set(new[] { vm.Doc.All<SymbolInstance>().Single().Id });
        vm.Registry.Execute("auto.device.complete").Should().BeTrue(string.Join(" ", ui.Messages));
        for (int i = 0; i < 6; i++) f.PointerDown(new Point2(150 + 30 * i, 100), ModifierKeys.None);
        vm.Doc.All<SymbolInstance>().Select(s => s.SymbolKey).Should().HaveCount(4, "bobine, puissance 3P, un NO et un NC : jamais un contact de trop")
            .And.Contain("iec.contact.power3p");
        vm.Doc.All<SymbolInstance>().Select(s => s.Tag).Distinct().Should().ContainSingle("contacts rattachés à la bobine par son repère");
    }

    [Fact]
    public void The_real_windows_are_built()
    {
        StaHost.Run(() =>
        {
            using var rig = new Rig();
            var vm = Vm(rig, new FakeUi());
            PlaceFeeder(vm, 1.5);
            vm.Automation.SetMotor(vm.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.motor.3ph").Id, 7.5, null);
            var proposals = new ProposalsWindow(new ProposalsViewModel(vm));
            proposals.Items.Children.Count.Should().BeGreaterThan(2);
            proposals.AllButton.IsEnabled.Should().BeTrue();
            proposals.Close();
            var model = new InstallationViewModel(vm);
            var list = new InstallationWindow(model);
            model.Add();
            list.Items.Children.Count.Should().Be(2);
            model.Remove(model.Rows[0]);
            list.Items.Children.OfType<Border>().Should().ContainSingle();
            list.Close();
            return true;
        });
    }
}
