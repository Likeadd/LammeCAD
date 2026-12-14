using System.Windows.Input;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>T11 : commandes F-12 du registre, scénario d'acceptation « armoire → K1 sur un rail → déplacer le rail → annuler → contrôler → exporter », formulaires et panneau.</summary>
public class LayoutUiTests
{
    private static readonly string[] Commands =
    {
        "layout.panel.place", "layout.panel.edit", "layout.panel.delete", "layout.view.place", "layout.component.place", "layout.rail.add", "layout.duct.add", "layout.accessory.add",
        "layout.item.rotate", "layout.item.mount", "layout.item.delete", "layout.dimension.add", "layout.grid.toggle", "layout.check", "layout.export",
    };

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.LayoutSvc.InvalidateCatalog();
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static void Step(MainViewModel vm, string command, object? p = null)
    {
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute(command, p).Should().BeTrue(command);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, $"{command} : une seule étape d'annulation");
        var after = Snap(vm);
        after.Should().NotEqual(before);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before, $"{command} : annulation");
        vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(after, $"{command} : rétablissement");
    }

    private static void Seed(MainViewModel vm, params Entity[] es)
    {
        using var tx = vm.Doc.Begin("seed");
        foreach (var e in es) tx.Add(e);
        tx.Commit();
    }

    private static Enclosure Template() => Cabinet(1, "CAB1");

    /// <summary>Armoire placée sur un folio d'implantation créé par la commande ; rend le plan de pose des vues.</summary>
    private static (Enclosure Enc, LayoutView Front, LayoutView Plate) PlaceCabinet(MainViewModel vm)
    {
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Template())).Should().BeTrue();
        var enc = vm.Doc.All<Enclosure>().Single();
        var views = vm.Doc.All<LayoutView>().ToList();
        return (enc, views.Single(v => v.Face == LayoutFace.Front), views.Single(v => v.Face == LayoutFace.MountingPlate));
    }

    private static void Click(FolioViewModel f, Point2 p)
    {
        f.PointerMove(p, ModifierKeys.None);
        f.PointerDown(p, ModifierKeys.None);
        f.PointerUp(p, ModifierKeys.None);
    }

    private static void Drag(FolioViewModel f, Point2 from, Point2 to)
    {
        f.PointerDown(from, ModifierKeys.None);
        f.PointerMove(new Point2((from.X + to.X) / 2, (from.Y + to.Y) / 2), ModifierKeys.None);
        f.PointerMove(to, ModifierKeys.None);
        f.PointerUp(to, ModifierKeys.None);
    }

    [Fact]
    public void All_layout_commands_are_registered_in_the_implantation_menu_with_module_F12()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in Commands)
        {
            var def = vm.Registry.Find(id);
            def.Should().NotBeNull(id);
            def!.Menu.Should().Be("Implantation");
            def.Module.Should().Be("F-12");
            id.Should().MatchRegex("^[a-z.]+$");
        }
        vm.Registry.Find("window.layout").Should().NotBeNull();
        vm.MenuOrder.Where(i => i.StartsWith("layout.", StringComparison.Ordinal)).Should().HaveCount(Commands.Length + 1 + 5 + 2 + 2 + 8 + 1 + 1 + 5 + 2, "+ layout.generate et layout.dimension.auto (LayoutProUiTests) + layout.export.dxf (F-22, ajouté en P10) + 5 commandes P23 (LayoutProUiTests) + 2 commandes P24 (LayoutArmoireUiTests) + 2 commandes P25 (LayoutImplantationP25UiTests) + 8 commandes P26 (ArmoireP26UiTests) + 1 commande du lot A (ArmoireLotAUiTests) + 1 commande du lot G (ArmoireLotGUiTests) + 5 commandes barrette PE, poignée de sectionneur et routage des fils (LayoutAccessoryTests, WireRoutingTests)");
        vm.LayoutDisclaimer.Should().Be(LayoutReport.Disclaimer).And.Contain("ni vérification IEC 61439");
        vm.Registry.CanExecute("layout.check").Should().BeFalse("aucune armoire");
        vm.Registry.CanExecute("layout.component.place").Should().BeFalse("aucune vue d'armoire");
    }

    [Fact]
    public void Acceptance_F12_enclosure_K1_on_a_rail_move_rail_undo_check_export()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var k1 = new Component { Id = Id(1500), Tag = "K1", ArticleRef = Contactor };
        Seed(vm, k1);

        // 1. armoire : le folio courant n'est pas un folio d'implantation, un folio est créé dans la même étape
        int steps = vm.Doc.UndoHistory.Count;
        var (enc, front, plate) = PlaceCabinet(vm);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        ui.Questions.Should().Be(1);
        vm.Doc.Get<Folio>(plate.FolioId)!.Kind.Should().Be(FolioKind.Layout);
        vm.ActiveFolio!.FolioId.Should().Be(plate.FolderId());
        plate.ScaleDenominator.Should().Be(5);

        // 2. rail posé par l'outil (clic dans la vue du fond)
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("layout.rail.add", new NewLayoutItemArgs(new Dimensions(500, 35, 7.5), Rail, "Rail 1")).Should().BeTrue();
        f.Tool.Should().BeOfType<LayoutPlaceTool>();
        Click(f, LayoutProjector.ToPaper(plate, new Point2(275, 150)));
        var rail = vm.Doc.All<LayoutItem>().Single(i => i.Kind == LayoutItemKind.Rail);
        f.Tool.Should().BeOfType<LayoutPlaceTool>("un rail laisse l'outil actif");
        f.SendKey(ToolKey.Escape);
        f.Tool.Should().BeOfType<SelectTool>();

        // 3. K1 depuis la liste « À placer », posé sur l'axe du rail
        vm.LayoutPanel.Refresh();
        vm.LayoutPanel.ToPlace.Select(r => r.Item.Tag).Should().Contain("K1");
        vm.Registry.Execute("layout.component.place", vm.LayoutPanel.ToPlace.Single(r => r.Item.Tag == "K1").Item).Should().BeTrue();
        var onRail = LayoutProjector.ToPaper(plate, new Point2(rail.Position.X + 200, rail.Position.Y + 17));
        Click(f, onRail);
        var item = vm.Doc.All<LayoutItem>().Single(i => i.Target == k1.Id);
        item.MountedOn.Should().Be(rail.Id);
        f.Tool.Should().BeOfType<SelectTool>("un objet existant n'est placé qu'une fois");
        vm.LayoutSvc.Report.Issues.Should().NotContain(i => i.Subject == item.Id && i.Kind == LayoutIssueKind.NotOnRail);

        // 4. déplacer le rail : K1 suit, une seule étape ; annuler l'étape
        var before = Snap(vm);
        int stepsBefore = vm.Doc.UndoHistory.Count;
        var grab = LayoutProjector.ToPaper(plate, new Point2(rail.Position.X + 400, rail.Position.Y + 17));
        Drag(f, grab, new Point2(grab.X, grab.Y + 10));                      // 10 mm papier = 50 mm de face
        vm.Doc.UndoHistory.Count.Should().Be(stepsBefore + 1);
        vm.Doc.Get<LayoutItem>(rail.Id)!.Position.Y.Should().BeApproximately(rail.Position.Y + 50, 1e-9);
        vm.Doc.Get<LayoutItem>(item.Id)!.Position.Y.Should().BeApproximately(item.Position.Y + 50, 1e-9, "K1 suit le rail");
        vm.Doc.Get<LayoutItem>(item.Id)!.MountedOn.Should().Be(rail.Id);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);

        // 5. contrôle : bandeau et anomalies dans le journal
        int tab = -1;
        vm.GetType().GetEvent("ResultsTabRequested")!.AddEventHandler(vm, (Action<int>)(i => tab = i));
        vm.Registry.Execute("layout.check").Should().BeTrue();
        vm.Results.Should().Contain(l => l.Contains(LayoutReport.Disclaimer));
        vm.Results.Should().Contain(l => l.Contains("Implantation :") && l.Contains("anomalie(s)"));
        tab.Should().Be(5, "les anomalies sont écrites dans le journal");

        // 6. export Excel puis PDF avec plan
        var xlsx = rig.Project("implantation.xlsx");
        vm.Registry.Execute("layout.export", new ExportLayoutArgs(xlsx)).Should().BeTrue();
        using (var wb = new XLWorkbook(xlsx))
        {
            var ws = wb.Worksheets.Single();
            ws.Cell(1, 1).GetString().Should().Be("Armoire");
            ws.CellsUsed().Select(c => c.GetString()).Should().Contain("K1").And.Contain("Rail 1");
            ws.Cell(ws.LastRowUsed()!.RowNumber(), 1).GetString().Should().Be(LayoutReport.Disclaimer);
        }
        var pdf = rig.Project("implantation.pdf");
        vm.Registry.Execute("layout.export", pdf).Should().BeTrue();
        File.ReadAllBytes(pdf).Take(5).Should().Equal((byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-');
        var png = rig.Project("plan.png");
        vm.Registry.Execute("layout.export", png).Should().BeTrue();
        File.ReadAllBytes(png).Take(4).Should().Equal(0x89, 0x50, 0x4E, 0x47);
        vm.Results.Should().Contain(l => l.Contains("Export :") && l.Contains(LayoutReport.Disclaimer));
    }

    [Fact]
    public void Enclosure_form_has_no_default_dimension_and_is_prefilled_with_the_last_enclosure()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        Seed(vm, new Folio { Id = Id(910), Number = 5, Kind = FolioKind.Layout, Name = "Impl" });
        vm.ActiveFolio = vm.Folios.Single(x => x.FolioId == Id(910));
        string firstWidth = "?";
        ui.FormEdit = fields => { firstWidth = fields.Single(x => x.Label.StartsWith("Largeur extérieure", StringComparison.Ordinal)).Text; };
        vm.Registry.Execute("layout.panel.place").Should().BeTrue();
        firstWidth.Should().BeEmpty("aucune dimension inventée");
        vm.Doc.All<Enclosure>().Should().BeEmpty();
        ui.Messages.Should().Contain(m => m.StartsWith("form:", StringComparison.Ordinal) && m.Contains("nombre invalide"));

        ui.FormEdit = fields =>
        {
            foreach (var (l, v) in new[] { ("Localisation", "CAB7"), ("Largeur extérieure", "600"), ("Hauteur extérieure", "800"), ("Profondeur extérieure", "250"),
                ("Largeur de la plaque", "550"), ("Hauteur de la plaque", "750"), ("Profondeur utile", "200"), ("Écart minimal", "10"), ("Marge au bord", "20") })
                FakeUi.Fill(fields, l, v);
        };
        vm.Registry.Execute("layout.panel.place").Should().BeTrue();
        var enc = vm.Doc.All<Enclosure>().Single();
        (enc.Location, enc.Width, enc.PlateHeight, enc.UsableDepth, enc.Rules).Should().Be(("CAB7", 600.0, 750.0, 200.0, new LayoutRules(10, 20)));
        ui.Questions.Should().Be(0, "le folio courant est déjà un folio d'implantation");

        string secondWidth = "";
        ui.FormEdit = fields => { secondWidth = fields.Single(x => x.Label.StartsWith("Largeur extérieure", StringComparison.Ordinal)).Text; };
        vm.Registry.Execute("layout.panel.place");
        secondWidth.Should().Be("600", "pré-rempli avec la dernière armoire saisie");

        ui.FormEdit = fields => FakeUi.Fill(fields, "Largeur de la plaque", "700");
        vm.Registry.Execute("layout.panel.edit", enc.Id);
        vm.Doc.Get<Enclosure>(enc.Id)!.PlateWidth.Should().Be(550, "plaque plus large que l'armoire : refusé");
        ui.Messages.Should().Contain(m => m.StartsWith("form:", StringComparison.Ordinal) && m.Contains("Armoire invalide"));
    }

    [Fact]
    public void Commands_with_explicit_parameters_are_one_undo_step_each()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (enc, _, plate) = PlaceCabinet(vm);
        var c1 = new Component { Id = Id(1501), Tag = "K1", ArticleRef = Contactor };
        var c2 = new Component { Id = Id(1502), Tag = "K2", ArticleRef = Contactor };
        Seed(vm, c1, c2);
        var rail = vm.LayoutCmds.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(25, 100), new Dimensions(500, 35, 7.5), Rail, "Rail 1");
        var a = vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c1.Id, new Point2(100, 90));
        var b = vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, c2.Id, new Point2(200, 90));

        Step(vm, "layout.item.rotate", a.Id);
        Step(vm, "layout.item.mount", new MountArgs(a.Id, rail.Id));
        Step(vm, "layout.dimension.add", new NewDimensionArgs(enc.Id, LayoutFace.MountingPlate, new Point2(0, 0), new Point2(550, 0), -15));
        vm.Doc.Get<LayoutItem>(a.Id)!.MountedOn.Should().Be(rail.Id);

        // sélection : appareils puis rail → « Poser sur un rail » ; rotation de la sélection
        vm.ActiveFolio!.Selection.Set(new[] { b.Id, rail.Id });
        Step(vm, "layout.item.mount");
        vm.Doc.Get<LayoutItem>(b.Id)!.MountedOn.Should().Be(rail.Id);
        vm.ActiveFolio.Selection.Set(new[] { a.Id, b.Id });
        Step(vm, "layout.item.rotate");
        vm.Doc.Get<LayoutItem>(a.Id)!.Rotation.Should().Be(Rotation90.R180);
        vm.Doc.Get<LayoutItem>(b.Id)!.Rotation.Should().Be(Rotation90.R90);

        // suppression du rail par la commande dédiée : les liens sont remis à nul dans la même étape
        vm.ActiveFolio.Selection.Set(new[] { rail.Id });
        Step(vm, "layout.item.delete");
        vm.Doc.Get<LayoutItem>(a.Id)!.MountedOn.Should().BeNull();

        // et par la suppression générique de la sélection
        vm.Doc.Undo();
        vm.ActiveFolio.Selection.Set(new[] { rail.Id });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("edit.delete").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<LayoutItem>(b.Id)!.MountedOn.Should().BeNull();
        vm.Doc.Undo();
        vm.Doc.Get<LayoutItem>(b.Id)!.MountedOn.Should().Be(rail.Id);
        plate.Face.Should().Be(LayoutFace.MountingPlate);
    }

    [Fact]
    public void Dimension_and_own_item_forms_validate_their_input()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var (enc, _, _) = PlaceCabinet(vm);
        vm.ActiveFolio!.Selection.Set(new[] { vm.Doc.All<LayoutView>().First().Id });
        ui.FormEdit = fields => { foreach (var (l, v) in new[] { ("Point 1 : X", "0"), ("Point 1 : Y", "0"), ("Point 2 : X", "600"), ("Point 2 : Y", "0"), ("Décalage", "-12,5") }) FakeUi.Fill(fields, l, v); };
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.dimension.add").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<LayoutDimension>().Single().Offset.Should().Be(-12.5);

        ui.FormEdit = fields => FakeUi.Fill(fields, "Longueur", "0");
        vm.Registry.Execute("layout.rail.add").Should().BeTrue();
        vm.ActiveFolio.Tool.Should().BeOfType<SelectTool>("dimensions refusées : aucun outil");
        ui.Messages.Should().Contain(m => m.StartsWith("form:", StringComparison.Ordinal));
        enc.Id.Should().Be(vm.Doc.All<Enclosure>().Single().Id);
    }

    [Fact]
    public void Tools_are_refused_on_a_folio_without_enclosure_view_and_the_grid_toggle_works()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.CanExecute("layout.rail.add", new NewLayoutItemArgs(new Dimensions(1, 1, 1))).Should().BeFalse();
        vm.LayoutCmds.FaceGridEnabled.Should().BeTrue();
        vm.Registry.Execute("layout.grid.toggle");
        vm.LayoutCmds.FaceGridEnabled.Should().BeFalse();
        vm.Results.Should().Contain(l => l.Contains("désactivé"));
        vm.Registry.Execute("layout.grid.toggle");
        vm.LayoutCmds.FaceGridEnabled.Should().BeTrue();
    }

    [Fact]
    public void Panel_lists_and_the_window_command()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var (enc, _, _) = PlaceCabinet(vm);
        var k1 = new Component { Id = Id(1501), Tag = "K1", ArticleRef = Contactor, Attributes = ValueMap.Empty.With("location", "CAB1") };
        var k2 = new Component { Id = Id(1502), Tag = "K2" };
        Seed(vm, k1, k2);
        vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, k2.Id, new Point2(10, 10));

        vm.Registry.Execute("window.layout").Should().BeTrue();
        ui.LayoutWindows.Should().Be(1);
        var p = vm.LayoutPanel;
        p.Enclosures.Should().ContainSingle().Which.Text.Should().StartWith("+CAB1");
        p.ToPlace.Should().ContainSingle().Which.Item.Tag.Should().Be("K1");
        p.Rows.Should().ContainSingle().Which.Cells[3].Should().Be("K2");
        p.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.Unplaced && i.Subject == "K1");
        p.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.UnknownSize && i.Subject.Contains("K2"));
        p.Status.Should().Contain(LayoutReport.Disclaimer);
        p.Disclaimer.Should().Be(LayoutReport.Disclaimer);

        // le panneau suit le document quand la fenêtre est ouverte
        vm.LayoutPanelActive = true;
        vm.Doc.Undo();
        p.Rows.Should().BeEmpty();
        vm.LayoutPanelActive = false;
        // « Placer » sans objet choisi : ouvre la fenêtre
        vm.Registry.Execute("layout.component.place").Should().BeTrue();
        ui.LayoutWindows.Should().BeGreaterThan(1);
    }

    [Fact]
    public void Catalog_change_through_the_catalog_commands_is_seen_by_the_layout_without_a_transaction()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (enc, _, _) = PlaceCabinet(vm);
        var k = new Component { Id = Id(1501), Tag = "K1", ArticleRef = "DEMO-NEW" };
        Seed(vm, k);
        var item = vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, k.Id, new Point2(10, 10));
        LayoutSizes.Resolve(item, vm.LayoutSvc.Context).Source.Should().Be(SizeSource.Unknown);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("catalog.new", new Article { Reference = "DEMO-NEW", Size = new Dimensions(30, 40, 50), Designation = "Nouveau" }).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        LayoutSizes.Resolve(item, vm.LayoutSvc.Context).Width.Should().Be(30);
    }

    /// <summary>M4 (revue P8) : Ctrl+A puis Suppr sur le folio d'implantation supprime les vues ; « layout.view.place » les recrée sans toucher aux éléments.</summary>
    [Fact]
    public void M4_view_place_command_recreates_the_views_of_an_enclosure_that_lost_them()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (enc, front, plate) = PlaceCabinet(vm);
        vm.LayoutCmds.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(25, 100), new Dimensions(500, 35, 7.5), label: "R1");
        vm.Registry.CanExecute("layout.view.place", enc.Id).Should().BeFalse("l'armoire est déjà affichée (face et fond)");

        vm.Registry.Execute("edit.select.all").Should().BeTrue();
        vm.Registry.Execute("edit.delete").Should().BeTrue();
        vm.Doc.All<LayoutView>().Should().BeEmpty();
        var items = vm.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).Select(i => DomainJson.Serialize(i)).ToList();
        items.Should().NotBeEmpty("l'armoire et son rail restent dans le projet");

        vm.Registry.CanExecute("layout.view.place", enc.Id).Should().BeTrue();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.view.place", enc.Id).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation");
        var views = vm.Doc.All<LayoutView>().ToList();
        views.Select(v => v.Face).Should().BeEquivalentTo(new[] { LayoutFace.Front, LayoutFace.MountingPlate });
        views.Should().OnlyContain(v => v.EnclosureId == enc.Id && v.FolioId == vm.ActiveFolio!.FolioId);
        vm.Doc.All<LayoutItem>().OrderBy(i => i.Id.Value).Select(i => DomainJson.Serialize(i)).Should().Equal(items, "aucun élément modifié");
        vm.Registry.CanExecute("layout.view.place", enc.Id).Should().BeFalse();
        vm.Doc.Undo();
        vm.Doc.All<LayoutView>().Should().BeEmpty();
    }
}

internal static class LayoutUiTestExtensions
{
    /// <summary>Folio qui porte la vue (écriture claire dans les assertions).</summary>
    public static EntityId FolderId(this LayoutView v) => v.FolioId;
}
