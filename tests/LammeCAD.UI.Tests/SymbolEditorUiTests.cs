using System.Globalization;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec 21 § 4-6 : commandes de l'éditeur de symboles, dessin à la souris, enregistrement, copie d'un livré, mise à jour des occurrences.</summary>
public class SymbolEditorUiTests
{
    private static readonly string[] Ids = { "symbol.editor.new", "symbol.editor.copy", "symbol.editor.edit", "symbol.user.import", "symbol.user.export", "symbol.user.delete" };
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.Catalog.Set(Iec.Value);
        vm.SymbolEditorOpener = null;
        return vm;
    }

    private static void Click(SymbolEditorViewModel e, double x, double y)
    {
        e.PointerMove(new Point2(x, y));
        e.PointerDown(new Point2(x, y), false);
        e.PointerUp(new Point2(x, y));
    }

    /// <summary>Bobine dessinée à la souris : rectangle, deux conducteurs, broches A1/A2.</summary>
    private static SymbolEditorViewModel DrawCoil(MainViewModel vm, string key)
    {
        vm.Registry.Execute("symbol.editor.new").Should().BeTrue();
        var e = vm.LastSymbolEditor!;
        e.Key = key;
        e.NameFr = "Bobine maison";
        e.Category = "Relais";
        e.Role = SymbolRole.Coil;
        e.FunctionLetter = "k";
        e.Tool = SymbolEditorTool.Rect;
        Click(e, -5, -5); Click(e, 5, 5);
        e.Tool = SymbolEditorTool.Line;
        Click(e, 0, -10); Click(e, 0, -5);
        Click(e, 0, 5); Click(e, 0, 10);
        e.Tool = SymbolEditorTool.Pin;
        Click(e, 0.6, -10.4); Click(e, -0.2, 9.7);
        var pins = e.Model.Symbol.ConnectionPoints;
        e.Model.ReplacePin(0, pins[0] with { Id = "A1", Label = "A1" });
        e.Model.ReplacePin(1, e.Model.Symbol.ConnectionPoints[1] with { Id = "A2", Label = "A2" });
        return e;
    }

    [Fact]
    public void Commands_are_in_the_insertion_menu_with_both_languages_and_the_symbols_space_has_the_tiles()
    {
        using var rig = new Rig();
        var reg = Vm(rig).Registry;
        foreach (var id in Ids)
        {
            var d = reg.Find(id);
            d.Should().NotBeNull(id);
            d!.Menu.Should().Be("Insertion");
            d.DefaultShortcut.Should().BeNull("les raccourcis de l'éditeur sont propres à sa fenêtre");
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("fr")).Should().NotBe("cmd." + id);
        }
        RailCatalog.Find("symbols")!.TileCommands.Should().Contain("symbol.editor.new");
    }

    [Fact]
    public async Task A_symbol_drawn_with_the_mouse_is_saved_and_appears_in_the_library_and_quick_search()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var e = DrawCoil(vm, "user.bobine.maison");
        e.FunctionLetter.Should().Be("K");
        e.Model.Symbol.Primitives.Should().HaveCount(3);
        e.Model.Symbol.ConnectionPoints.Select(c => c.Position).Should().Equal(new Point2(0, -10), new Point2(0, 10));
        e.Issues.Should().BeEmpty();
        e.CanSave.Should().BeTrue();
        e.Title.Should().EndWith("*");

        e.Save().Should().BeTrue(e.Status);
        e.Model.IsDirty.Should().BeFalse();
        File.Exists(Path.Combine(rig.Root, "symbols", "user-bobine-maison.vsym")).Should().BeTrue();
        vm.Catalog.Find("user.bobine.maison").Should().NotBeNull();
        vm.Catalog.Find("iec.contact.no").Should().NotBeNull("le catalogue livré reste en place");
        vm.IsUserSymbol("user.bobine.maison").Should().BeTrue();
        new SymbolQuickSearchViewModel(vm) { Query = "bobine maison" }.Results.Select(r => r.Key).Should().Contain("user.bobine.maison");
        vm.Library.SearchText = "maison";
        await vm.Library.SearchTask;
        Flatten(vm.Library.Categories).Should().Contain("user.bobine.maison");
    }

    private static IEnumerable<string> Flatten(IEnumerable<CategoryNode> nodes) => nodes.SelectMany(n => n.Items.Select(i => i.Key).Concat(Flatten(n.Groups)));

    [Fact]
    public void Saving_is_refused_while_a_blocking_issue_remains_and_an_issue_click_selects_the_item()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("symbol.editor.new");
        var e = vm.LastSymbolEditor!;
        e.HasBlocking.Should().BeTrue("aucune primitive");
        e.Save().Should().BeFalse();
        ui.Messages.Should().Contain(m => m.StartsWith("warn: "));
        Directory.Exists(Path.Combine(rig.Root, "symbols")).Should().BeFalse();

        e.Tool = SymbolEditorTool.Line;
        Click(e, 1, 1); Click(e, 1, 1);
        e.Tool = SymbolEditorTool.Polyline;
        Click(e, 0, 0);
        e.Finish();
        e.Model.Symbol.Primitives.Should().ContainSingle("ligne de longueur nulle posée, polyligne d'un point abandonnée");
        var row = e.Issues.First(i => i.Issue.Item != null);
        e.FocusIssue(row);
        e.Model.Selection.Should().Equal(row.Issue.Item!.Value);
        e.Execute("edit.delete").Should().BeTrue();
        e.Execute("edit.undo").Should().BeTrue();
        e.Model.Symbol.Primitives.Should().HaveCount(1);
    }

    [Fact]
    public void Drag_marquee_properties_and_editor_actions_edit_the_model()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var e = DrawCoil(vm, "user.k");
        e.Tool = SymbolEditorTool.Select;
        e.PointerDown(new Point2(-20, -20), false);
        e.PointerMove(new Point2(20, 20));
        e.PointerUp(new Point2(20, 20));
        e.Model.Selection.Should().HaveCount(5, "cadre : 3 primitives + 2 broches");
        e.PointerDown(new Point2(5, 0), false, 1);
        e.PointerMove(new Point2(8.2, 1));
        e.Scene().Symbol.ConnectionPoints[0].Position.Should().Be(new Point2(5, -10), "aperçu du déplacement accroché à 5 mm");
        e.PointerUp(new Point2(8.2, 1));
        e.Model.Symbol.ConnectionPoints[0].Position.Should().Be(new Point2(5, -10));
        e.Execute("edit.undo");

        e.Model.Select(new[] { SymbolItemRef.Pin(1) });
        var x = e.Properties.Single(p => p.Label == Text.Get("symed.prop.x"));
        x.Value = "7,4";
        e.Model.Symbol.ConnectionPoints[1].Position.Should().Be(new Point2(5, 10), "broche réaccrochée à 5 mm");
        e.Properties.Single(p => p.Label == Text.Get("symed.prop.pin.type")).Value = "Power";
        e.Model.Symbol.ConnectionPoints[1].Type.Should().Be(PinType.Power);
        e.Model.Select(new[] { SymbolItemRef.Primitive(0) });
        var w = e.Properties.Single(p => p.Label == Text.Get("symed.prop.width"));
        w.Value = "abc";
        w.Value.Should().Be("0", "saisie invalide refusée");
        e.Execute("edit.rotate"); e.Execute("edit.mirror"); e.Execute("edit.copy"); e.Execute("edit.paste");
        e.Model.Symbol.Primitives.Should().HaveCount(4);
        e.Execute("view.unknown").Should().BeFalse();
        e.Tool = SymbolEditorTool.Origin;
        Click(e, 0, -10);
        e.Model.Symbol.ConnectionPoints[0].Position.Should().Be(new Point2(0, 0));
        e.Tool.Should().Be(SymbolEditorTool.Select);
        e.Tool = SymbolEditorTool.Arc;
        Click(e, 0, 0); Click(e, 3, 0); Click(e, 0, 3);
        e.Model.Symbol.Primitives[^1].Should().Match<SymbolPrimitive>(p => p.Kind == PrimitiveKind.Arc && p.Start == 0 && p.Sweep == 90 && p.Radius == 3);
    }

    [Fact]
    public void A_copy_of_a_shipped_symbol_is_saved_under_user_and_never_replaces_the_shipped_one()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var shipped = vm.Catalog.Find("iec.contact.no")!;
        vm.Registry.CanExecute("symbol.editor.edit", "iec.contact.no").Should().BeFalse();
        vm.Registry.Execute("symbol.editor.copy", "iec.contact.no").Should().BeTrue();
        var e = vm.LastSymbolEditor!;
        e.Key.Should().Be("user.contact.no");
        e.SourceKey.Should().Be("iec.contact.no");
        e.Key = "iec.contact.no";
        e.HasBlocking.Should().BeTrue();
        e.Save().Should().BeFalse();
        e.Key = "user.contact.no";
        e.Save().Should().BeTrue(e.Status);
        vm.Catalog.Find("iec.contact.no").Should().BeSameAs(shipped);
        vm.Registry.Execute("symbol.editor.copy", "iec.contact.no");
        vm.LastSymbolEditor!.Key.Should().Be("user.contact.no_2", "identifiant libre suivant");
    }

    [Fact]
    public void Updating_a_used_user_symbol_keeps_connections_or_is_refused_with_the_wires_listed()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        DrawCoil(vm, "user.k").Save().Should().BeTrue();
        var folio = vm.ActiveFolio!.FolioId;
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "user.k", Position = new Point2(100, 100), Tag = "-K1" };
        var wire = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(100, 70), new Point2(100, 90)), Number = "21" };
        using (var tx = vm.Doc.Begin("pose")) { tx.Add(sym); tx.Add(wire); tx.Commit(); }
        var file = Path.Combine(rig.Root, "symbols", "user-k.vsym");
        var saved = File.ReadAllBytes(file);

        vm.Registry.Execute("symbol.editor.edit", "user.k").Should().BeTrue();
        var e = vm.LastSymbolEditor!;
        e.Role = SymbolRole.Generic;                                   // une bobine exige 2 broches : on isole la règle de raccordement
        e.Model.Select(new[] { SymbolItemRef.Pin(0) });
        e.Execute("edit.delete");
        e.Model.Symbol.Primitives.Should().HaveCount(3);
        var before = ui.Questions;
        e.Save().Should().BeFalse("A1 raccordée disparaîtrait");
        ui.Questions.Should().Be(before, "refus sans question");
        e.Status.Should().Contain("A1").And.Contain("21");
        File.ReadAllBytes(file).Should().Equal(saved);

        e.Execute("edit.undo");
        e.Model.Select(new[] { SymbolItemRef.Pin(0) });
        e.Model.MoveSelection(new Vector2(0, -5));
        e.Save().Should().BeFalse("A1 raccordée bougerait sous le fil");

        e.Execute("edit.undo");
        e.Save().Should().BeFalse("le rôle d'un symbole utilisé ne change pas (bobine → générique : renvois et potentiels)");
        e.Status.Should().Contain(Text.Get("symed.change.rolechanged"));
        e.Role = SymbolRole.Coil;

        e.Model.Select(new[] { SymbolItemRef.Pin(1) });
        e.Model.MoveSelection(new Vector2(0, 5));                      // A2 non raccordée
        ui.YesNo = false;
        e.Save().Should().BeFalse("mise à jour refusée par l'utilisateur");
        File.ReadAllBytes(file).Should().Equal(saved);
        ui.YesNo = true;
        vm.Doc.CanUndo.Should().BeTrue();
        bool dirty = vm.Doc.IsDirty;
        e.Save().Should().BeTrue(e.Status);
        vm.Doc.CanUndo.Should().BeFalse("les étapes passées, calculées avec l'ancien dessin, ne sont plus rejouables (revue P20 I2)");
        vm.Doc.IsDirty.Should().Be(dirty, "vider l'historique ne change pas l'état « modifié »");
        vm.Catalog.Find("user.k")!.Pin("A2")!.Position.Should().Be(new Point2(0, 15));
        SymbolReplace.ConnectedPins(sym, vm.Catalog.Find("user.k"), new[] { wire }, null).Should().Equal("A1");

        vm.Registry.Execute("symbol.user.delete", new SymbolFileArgs("user.k", Confirmed: true));
        vm.Catalog.Find("user.k").Should().NotBeNull("symbole utilisé : suppression refusée");
    }

    [Fact]
    public void A_saved_project_carries_its_user_symbols_and_its_version_wins_over_a_different_local_one()
    {
        string path;
        Point2 a2;
        using (var rig = new Rig())
        {
            var ui = new FakeUi();
            var vm = Vm(rig, ui);
            DrawCoil(vm, "user.k").Save().Should().BeTrue();
            a2 = vm.Catalog.Find("user.k")!.Pin("A2")!.Position;
            var folio = vm.ActiveFolio!.FolioId;
            using (var tx = vm.Doc.Begin("pose")) { tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "user.k", Position = new Point2(100, 100), Tag = "-K1" }); tx.Commit(); }
            path = Path.Combine(Path.GetTempPath(), "lammecad-embed-" + Guid.NewGuid().ToString("N") + ".vcad");
            ui.SaveFile = path;
            vm.Save().Should().BeTrue();
            vm.Doc.All<EmbeddedSymbol>().Select(e => e.Definition.Key).Should().Equal("user.k");
            vm.IsModified.Should().BeFalse("l'embarquement fait partie de l'enregistrement");
            vm.Registry.Execute("file.new");
        }
        try
        {
            LammeCAD.Infrastructure.Persistence.ProjectStore.OpenProject(path).Document.All<EmbeddedSymbol>().Single().Definition.Pin("A2")!.Position.Should().Be(a2);

            using var other = new Rig();                                 // autre poste : bibliothèque vide
            var vm2 = Vm(other);
            vm2.Open(path);
            vm2.Catalog.Find("user.k").Should().NotBeNull("le symbole vient du projet");
            var missingPrefix = Text.Get("symed.embed.missing").Split(':')[0];
            vm2.Results.Should().NotContain(l => l.Contains("user.k") && l.Contains(missingPrefix));

            using var third = new Rig();                                 // poste avec une autre version locale de user.k
            var vm3 = Vm(third);
            var local = DrawCoil(vm3, "user.k");
            local.Model.Select(new[] { SymbolItemRef.Pin(1) });
            local.Model.MoveSelection(new Vector2(0, 5));
            local.Save().Should().BeTrue();
            vm3.Catalog.Find("user.k")!.Pin("A2")!.Position.Should().NotBe(a2);
            vm3.Open(path);
            vm3.Catalog.Find("user.k")!.Pin("A2")!.Position.Should().Be(a2, "la définition du projet fait foi pour ce projet");
            vm3.Results.Should().Contain(l => l.Contains("user.k"), "la différence avec la bibliothèque locale est signalée");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_editor_window_opens_with_its_canvas_and_closes_without_saving_when_asked()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var ui = new FakeUi { YesNoCancel = false };
            var vm = Vm(rig, ui);
            var e = DrawCoil(vm, "user.fenetre");
            var win = new SymbolEditorWindow(e);
            win.Show();
            win.UpdateLayout();
            win.Title.Should().Contain("user.fenetre").And.EndWith("*");
            Descendants(win).OfType<SymbolEditorCanvas>().Should().ContainSingle();
            Descendants(win).OfType<System.Windows.Controls.RadioButton>().Should().HaveCount(Enum.GetValues<SymbolEditorTool>().Length);
            win.Close();
            ui.Questions.Should().Be(1, "symbole modifié : question avant fermeture");
            vm.SymbolStore.List().Should().BeEmpty("fermé sans enregistrer");
            return 0;
        });
    }

    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    [Fact]
    public void Export_import_and_delete_user_symbols()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        DrawCoil(vm, "user.a").Save().Should().BeTrue();
        DrawCoil(vm, "user.b").Save().Should().BeTrue();
        var lot = Path.Combine(rig.Root, "lot.json");
        vm.Registry.Execute("symbol.user.export", new SymbolFileArgs(Path: lot));
        File.Exists(lot).Should().BeTrue();
        vm.Registry.Execute("symbol.user.delete", new SymbolFileArgs("user.a", Confirmed: true));
        vm.Registry.Execute("symbol.user.delete", new SymbolFileArgs("user.b", Confirmed: true));
        vm.Catalog.Find("user.a").Should().BeNull();
        vm.Registry.Execute("symbol.user.import", new SymbolFileArgs(Path: lot));
        vm.Catalog.Find("user.a").Should().NotBeNull();
        vm.Catalog.Find("user.b").Should().NotBeNull();
        vm.SymbolStore.List().Should().HaveCount(2);
    }

    [Fact]
    public void Tag_and_pin_number_positions_are_stored_on_the_definition_and_drawn_there()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var e = DrawCoil(vm, "user.coil.textpos");
        e.TagTextPosition = "-8;2,5";
        e.TagTextPosition.Should().Be("-8;2.5");
        e.TagTextPosition = "n'importe quoi";
        e.TagTextPosition.Should().Be("-8;2.5", "saisie illisible refusée");

        e.Model.Select(new[] { SymbolItemRef.Pin(0) });
        var row = e.Properties.Single(r => r.Label == Text.Get("symed.prop.pin.textpos"));
        row.Value = "3;-12";
        e.Model.Symbol.Attributes[LammeCAD.Domain.Drawing.DrawPlacement.PinTextPrefix + "A1"].Should().Be("3;-12");
        e.Model.Select(new[] { SymbolItemRef.Pin(0) });
        e.Properties.Single(r => r.Label == Text.Get("symed.prop.pin.id")).Value = "B1";
        e.Model.Symbol.Attributes.Should().ContainKey(LammeCAD.Domain.Drawing.DrawPlacement.PinTextPrefix + "B1").And.NotContainKey(LammeCAD.Domain.Drawing.DrawPlacement.PinTextPrefix + "A1");

        var def = e.Model.Symbol;
        var pin = def.ConnectionPoints.Single(c => c.Id == "B1");
        LammeCAD.Domain.Drawing.DrawPlacement.PinLabelAnchor(def, pin, "A1", false, 2).Should().Be(new Point2(3, -12));
        var auto = def.ConnectionPoints.Single(c => c.Id == "A2");
        LammeCAD.Domain.Drawing.DrawPlacement.PinLabelAnchor(def, auto, "A2", false, 2).Should().Be(LammeCAD.Domain.Drawing.DrawPlacement.PinLabelAnchor(def.Bounds(), auto.Position, "A2", false, 2));
        var inst = new SymbolInstance { Id = EntityId.New(), FolioId = EntityId.New(), SymbolKey = def.Key, Position = new Point2(100, 50), Tag = "-K1" };
        LammeCAD.Domain.Drawing.DrawPlacement.TagPosition(def, inst, new Rect2(0, 0, 1, 1), 3.5).Should().Be(new Point2(92, 52.5), "position locale déplacée avec le symbole");
        e.TagTextPosition = "";
        LammeCAD.Domain.Drawing.DrawPlacement.TagPosition(e.Model.Symbol, inst, new Rect2(0, 0, 10, 10), 3.5).Should().Be(LammeCAD.Domain.Drawing.DrawPlacement.TagPosition(new Rect2(0, 0, 10, 10), 3.5));
    }
}
