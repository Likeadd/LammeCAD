using System.Globalization;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P23 : commandes de dessin rapide (accrochage matériel, fils multiples, répétition, contact de bobine, alignement, macros du projet).</summary>
public class DraftingCommandsUiTests
{
    private static readonly string[] Ids =
    {
        "view.snap.symbols.toggle", "view.snap.text.toggle", "draw.wire.multi", "edit.repeat.array", "contact.from.coil",
        "edit.align.left", "edit.align.right", "edit.align.top", "edit.align.bottom", "edit.align.center.h", "edit.align.center.v",
        "edit.distribute.h", "edit.distribute.v", "macro.create.project", "macro.project.save",
        "view.snap.quick", "view.grid.step.next", "symbol.favorite.1", "symbol.favorite.9",
    };

    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm();
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    private static void Click(FolioViewModel f, double x, double y)
    {
        f.PointerMove(new Point2(x, y), ModifierKeys.None);
        f.PointerDown(new Point2(x, y), ModifierKeys.None);
        f.PointerUp(new Point2(x, y), ModifierKeys.None);
    }

    private static SymbolInstance Add(MainViewModel vm, string key, double x, double y)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = vm.Doc.Begin("s");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    [Fact]
    public void Commands_exist_in_both_languages_with_distinct_unprotected_shortcuts()
    {
        using var rig = new Rig();
        var reg = Vm(rig).Registry;
        var seen = new Dictionary<string, string>();
        foreach (var id in Ids)
        {
            reg.Find(id).Should().NotBeNull(id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("fr")).Should().NotBe("cmd." + id);
            if (reg.Find(id)!.DefaultShortcut is not { } sc) continue;
            ShortcutRules.TryParse(sc, out var canonical).Should().BeTrue(id);
            canonical.Should().Be(sc, "forme canonique");
            ShortcutRules.TouchesProtected(id, canonical, null).Should().BeFalse(id);
            ShortcutRules.ReservedReason(canonical, id).Should().BeNull(id);
            ShortcutRules.ToolKeys.Should().NotContainKey(canonical);
            seen.TryAdd(canonical, id).Should().BeTrue($"{id} partage {canonical} avec {(seen.TryGetValue(canonical, out var o) ? o : "")}");
            reg.All.Where(c => c.Id != id && c.DefaultShortcut is { } other && ShortcutRules.TryParse(other, out var oc) && oc == canonical).Should().BeEmpty($"{canonical} libre");
        }
        reg.Find("draw.wire.multi")!.IsTool.Should().BeTrue();
    }

    [Fact]
    public void G_toggles_grid_snap_with_a_notice_and_a_long_press_is_momentary()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        using var _ = Text.Use(Text.French);
        long now = 0;
        vm.ClockMs = () => now;
        vm.Registry.CommandFor("G").Should().Be("view.snap.quick");
        vm.Registry.ShortcutOf("view.snap.toggle").Should().Be("F9", "F9 reste disponible");
        vm.Snapper.GridEnabled.Should().BeTrue();

        vm.HandleKey("G", KeyFocus.Canvas).Should().BeTrue();
        vm.Snapper.GridEnabled.Should().BeFalse();
        vm.QuickNotice.Should().StartWith("Grille : désactivée");
        vm.HandleKey("G", KeyFocus.Canvas);   // répétition clavier pendant l'appui : ignorée
        vm.Snapper.GridEnabled.Should().BeFalse();
        now = 100;
        vm.QuickSnapReleased("G");
        vm.Snapper.GridEnabled.Should().BeFalse("appui bref : la bascule reste");
        vm.UiPrefs.SnapToGrid.Should().BeFalse();

        vm.HandleKey("G", KeyFocus.Canvas);
        vm.Snapper.GridEnabled.Should().BeTrue();
        vm.QuickNotice.Should().Be("Grille : activée, pas 5 mm");
        now += 900;
        vm.QuickSnapReleased("G");
        vm.Snapper.GridEnabled.Should().BeFalse("appui long : accrochage le temps de l'appui seulement");
        vm.QuickSnapReleased("G");
        vm.Snapper.GridEnabled.Should().BeFalse("un relâchement sans appui ne fait rien");
    }

    [Fact]
    public void Digit_keys_place_library_favourites_in_order()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.HandleKey("1", KeyFocus.Canvas);
        vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>("aucun favori : rien n'est posé");
        vm.Results.Last().Should().Contain("1");
        vm.Library.ToggleFavorite("iec.coil.contactor");
        vm.Library.ToggleFavorite("iec.contact.no");
        vm.HandleKey("2", KeyFocus.Canvas).Should().BeTrue();
        vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be(vm.Library.Favorites[1], "ordre de la liste des favoris");
        vm.Library.Favorites.Should().BeEquivalentTo("iec.coil.contactor", "iec.contact.no");
        vm.HandleKey("1", KeyFocus.TextInput).Should().BeFalse("un chiffre tapé dans un champ reste au champ");
    }

    [Fact]
    public void Rail_folios_come_with_named_potential_bars_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        int before = vm.Doc.Folios.Count();
        vm.Registry.Execute("folio.add.power");
        vm.Doc.Folios.Count().Should().Be(before + 1);
        var f = vm.Doc.Folios.OrderBy(x => x.Number).Last();
        vm.ActiveFolio!.FolioId.Should().Be(f.Id);
        var wires = vm.Doc.EntitiesOf(f.Id).OfType<Wire>().OrderBy(w => w.Points[0].Y).ToList();
        wires.Select(w => w.Number).Should().Equal("L1", "L2", "L3", "N", "PE");
        wires.Should().OnlyContain(w => w.NumberLocked && w.Points.Count == 2 && w.Points[0].Y == w.Points[1].Y);
        wires.Select(w => w.Class).Should().Equal("power", "power", "power", "neutral", "pe");
        vm.Doc.EntitiesOf(f.Id).OfType<TextItem>().Select(t => t.Text).Should().BeEquivalentTo("L1", "L2", "L3", "N", "PE");

        vm.Registry.Execute("folio.add.control");
        var c = vm.Doc.Folios.OrderBy(x => x.Number).Last();
        var bars = vm.Doc.EntitiesOf(c.Id).OfType<Wire>().OrderBy(w => w.Points[0].Y).ToList();
        bars.Select(w => w.Number).Should().Equal("24V", "0V");
        var zone = vm.Snapper.Zone(c.Id)!.Value;
        bars[1].Points[0].Y.Should().BeLessThan(zone.TitleBlock.Y, "le 0 V passe au-dessus du cartouche");
        vm.Doc.Undo();
        vm.Doc.Get<Folio>(c.Id).Should().BeNull("folio et barres : une seule étape");
    }

    [Fact]
    public void Shift_G_cycles_the_folio_grid_step_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        using var _ = Text.Use(Text.French);
        double Step() => vm.Doc.Get<Folio>(vm.ActiveFolio!.FolioId)!.GridSpacing;
        Step().Should().Be(5);
        vm.Registry.CommandFor("Shift+G").Should().Be("view.grid.step.next");
        vm.Registry.Execute("view.grid.step.next");
        Step().Should().Be(10);
        vm.QuickNotice.Should().Be("Grille : activée, pas 10 mm");
        vm.Registry.Execute("view.grid.step.next");
        Step().Should().Be(1);
        vm.Registry.Execute("view.grid.step.next");
        Step().Should().Be(2.5);
        vm.Doc.Undo();
        Step().Should().Be(1);
    }

    [Fact]
    public void Frame_snap_places_symbols_on_column_middles_when_enabled()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.Doc.Get<Folio>(vm.ActiveFolio!.FolioId)!;
        var fr = FolioFrame.Of(f);
        double mid = fr.ColumnX(3) + (fr.ColumnWidth / 2), y = fr.RowY(2) + (fr.RowHeight / 2) + 20;
        var raw = new Point2(mid + 1.2, y);
        vm.Snapper.Snap(raw, f.Id, purpose: SnapFor.Symbol).Point.X.Should().Be(Snapper.ToGrid(raw, f.GridSpacing).X, "désactivé par défaut");
        vm.Registry.Execute("view.snap.frame.toggle");
        vm.UiPrefs.SnapToFrame.Should().BeTrue();
        var p = vm.Snapper.Snap(raw, f.Id, purpose: SnapFor.Symbol).Point;
        p.X.Should().BeApproximately(mid, 1e-9);
        p.Y.Should().Be(Snapper.ToGrid(raw, f.GridSpacing).Y, "loin du milieu de rangée : la grille");
        vm.Snapper.Snap(raw, f.Id, purpose: SnapFor.Wire).Point.X.Should().Be(Snapper.ToGrid(raw, f.GridSpacing).X, "les fils gardent la grille");
    }

    [Fact]
    public void Symbol_and_text_snap_toggles_are_independent_persisted_view_states()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Snapper.SymbolGridEnabled.Should().BeTrue();
        vm.Registry.Execute("view.snap.symbols.toggle");
        vm.Snapper.SymbolGridEnabled.Should().BeFalse();
        vm.Snapper.GridEnabled.Should().BeTrue("l'accrochage des fils ne change pas");
        vm.Snapper.TextGridEnabled.Should().BeTrue();
        vm.UiPrefs.SnapSymbolsToGrid.Should().BeFalse();
        vm.Registry.Execute("view.snap.text.toggle");
        vm.Snapper.TextGridEnabled.Should().BeFalse();
        vm.Registry.Execute("view.snap.symbols.toggle");
        vm.Snapper.SymbolGridEnabled.Should().BeTrue();
    }

    [Fact]
    public void Multi_wire_command_starts_the_tool_and_draws_a_set_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("draw.wire.multi", new MultiWireArgs("l123n", 5)).Should().BeTrue();
        f.Tool.Should().BeOfType<MultiWireTool>().Which.Preset.Count.Should().Be(4);
        int steps = vm.Doc.UndoHistory.Count;
        Click(f, 100, 50);
        f.PointerMove(new Point2(100, 100), ModifierKeys.None);
        f.PointerDown(new Point2(100, 100), ModifierKeys.None);
        f.SendKey(ToolKey.Enter);
        vm.Doc.All<Wire>().Should().HaveCount(4);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<Wire>().Select(w => w.Class).Should().BeEquivalentTo("power", "power", "power", "neutral");
        vm.Registry.Execute("draw.wire.multi", new MultiWireArgs("inconnu", 5));
        f.Tool.Should().BeOfType<MultiWireTool>("un jeu inconnu est refusé sans changer d'outil");
    }

    [Fact]
    public void Repeat_command_copies_with_a_constant_pitch_and_incremented_tags()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var k = Add(vm, "iec.coil.contactor", 50, 50);
        vm.Tagging.AutoTag(false);
        f.Selection.Set(new[] { k.Id });
        vm.Registry.Execute("edit.repeat.array", new RepeatArgs(2, 40, 0)).Should().BeTrue();
        vm.Doc.All<SymbolInstance>().OrderBy(s => s.Position.X).Select(s => s.Tag).Should().Equal("-K1", "-K2", "-K3");
        f.Selection.Count.Should().Be(2);
        vm.Doc.Undo();
        vm.Doc.All<SymbolInstance>().Should().ContainSingle();
    }

    [Fact]
    public void Contact_command_offers_the_free_contacts_and_places_the_chosen_one_on_the_coil_tag()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var k = Add(vm, "iec.coil.contactor", 50, 50);
        vm.Tagging.AutoTag(false);
        f.Selection.Set(new[] { k.Id });
        vm.Registry.Execute("contact.from.coil", new ContactArgs("NormallyOpen")).Should().BeTrue();
        f.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be("iec.contact.no");
        Click(f, 200, 100);
        var contact = vm.Doc.All<SymbolInstance>().Single(s => s.SymbolKey == "iec.contact.no");
        contact.Tag.Should().Be("-K1");
        contact.ComponentId.Should().NotBeNull();
        // sans bobine sélectionnée : refus, outil inchangé
        var lamp = Add(vm, "iec.signal.lamp", 300, 50);
        f.Selection.Set(new[] { lamp.Id });
        f.SetTool(new SelectTool(f.Context));
        vm.Registry.Execute("contact.from.coil", new ContactArgs("Power"));
        f.Tool.Should().BeOfType<SelectTool>();
    }

    [Fact]
    public void Align_and_distribute_commands_move_the_selection_in_one_step_each()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var a = Add(vm, "iec.signal.lamp", 50, 50);
        var b = Add(vm, "iec.signal.lamp", 90, 80);
        var c = Add(vm, "iec.signal.lamp", 170, 20);
        f.Selection.Set(new[] { a.Id, b.Id, c.Id });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("edit.align.top").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<SymbolInstance>().Select(s => s.Position.Y).Distinct().Should().ContainSingle();
        vm.Registry.Execute("edit.distribute.h");
        var xs = vm.Doc.All<SymbolInstance>().Select(s => s.Position.X).Order().ToList();
        (xs[1] - xs[0]).Should().BeApproximately(xs[2] - xs[1], 1e-6);
        vm.Registry.Execute("edit.align.left");
        vm.Doc.All<SymbolInstance>().Select(s => s.Position.X).Distinct().Should().ContainSingle();
    }

    [Fact]
    public void Project_macro_is_created_from_the_selection_listed_inserted_and_undone_with_the_document()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight, new Dictionary<string, string>()));
        Click(f, 50, 50);
        f.Selection.Set(vm.Doc.All<FolioEntity>().Select(e => e.Id));
        vm.Registry.Execute("macro.create.project", new MacroCreateArgs("Voyant projet", "Signalisation", "copie")).Should().BeTrue();
        Directory.Exists(Path.Combine(rig.Root, "macros")).Should().BeFalse("rien n'est écrit dans la bibliothèque utilisateur");
        vm.Doc.All<ProjectMacro>().Should().ContainSingle();
        vm.Macros.Items.Should().Contain(i => i.Name == "Voyant projet" && i.IsProject && !i.IsStarter);
        vm.Macros.Items[0].IsProject.Should().BeTrue("source Projet en tête");
        vm.FindMacro("Voyant projet").IsOk.Should().BeTrue();
        vm.IsStarterMacro("Voyant projet").Should().BeFalse();

        // enregistrer une macro de départ dans le projet : elle masque la macro de départ homonyme
        vm.Registry.Execute("macro.project.save", new MacroFileArgs(StarterMacros.Supply24V));
        vm.Doc.All<ProjectMacro>().Should().HaveCount(2);
        vm.Macros.Items.Count(i => i.Name == StarterMacros.Supply24V).Should().Be(1);
        vm.Macros.Items.Single(i => i.Name == StarterMacros.Supply24V).IsProject.Should().BeTrue();

        // renommage en place (P24), puis suppression permise
        vm.Registry.Execute("macro.rename", new MacroFileArgs("Voyant projet", "Autre"));
        vm.Doc.All<ProjectMacro>().Select(m => m.Name).Should().Contain("Autre").And.NotContain("Voyant projet");
        vm.Registry.Execute("macro.rename", new MacroFileArgs("Autre", "Voyant projet"));
        vm.Registry.Execute("macro.delete", new MacroFileArgs("Voyant projet", Confirmed: true));
        vm.Doc.All<ProjectMacro>().Select(m => m.Name).Should().Equal(StarterMacros.Supply24V);
        vm.Doc.Undo();
        vm.Macros.Items.Should().Contain(i => i.Name == "Voyant projet" && i.IsProject, "l'annulation rafraîchit le panneau");
        while (vm.Doc.UndoHistory.Count > 0) vm.Doc.Undo();
        vm.Macros.Items.Should().OnlyContain(i => !i.IsProject);
    }
}
