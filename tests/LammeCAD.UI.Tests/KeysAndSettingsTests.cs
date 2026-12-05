using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P19/c : raccourcis de dessin rapide et acheminement des touches (sans fenêtre).</summary>
public class QuickKeysTests
{
    private static (MainViewModel Vm, FakeUi Ui, List<string> Ran) Make(Rig rig, bool catalog = false)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        if (catalog) vm.UseCatalog(Helpers.Catalog());
        var ran = new List<string>();
        vm.Registry.Executed += ran.Add;
        return (vm, ui, ran);
    }

    [Theory]
    [InlineData("Escape", "draw.select")]
    [InlineData("S", "symbol.insert")]
    [InlineData("W", "draw.wire")]
    [InlineData("C", "cable.new")]
    [InlineData("T", "draw.text")]
    [InlineData("N", "tag.auto")]
    [InlineData("B", "terminal.add")]
    [InlineData("Enter", "edit.repeat")]
    [InlineData("Shift+S", "symbol.last")]
    [InlineData("R", "edit.rotate")]
    [InlineData("M", "edit.mirror")]
    [InlineData("F8", "view.ortho.toggle")]
    [InlineData("F7", "view.grid.toggle")]
    [InlineData("F9", "view.snap.toggle")]
    [InlineData("Z", "view.zoom.selection")]
    [InlineData("Ctrl+0", "view.zoom.fit")]
    [InlineData("Ctrl+D", "edit.duplicate")]
    [InlineData("Ctrl+OemComma", "settings.open")]
    [InlineData("Ctrl+Shift+OemComma", "appearance.open")]
    [InlineData("Shift+F1", "help.shortcuts.sheet")]
    [InlineData("F1", "help.docs.open")]
    public void Default_keys_map_to_the_documented_commands(string key, string command)
    {
        using var rig = new Rig();
        rig.Vm().Registry.CommandFor(key).Should().Be(command);
    }

    [Fact]
    public void Ctrl_digits_one_to_nine_insert_the_recent_symbols()
    {
        using var rig = new Rig();
        var r = rig.Vm().Registry;
        for (int n = 1; n <= 9; n++) r.CommandFor($"Ctrl+{n}").Should().Be($"symbol.recent.{n}");
    }

    [Fact]
    public void No_two_commands_share_a_default_shortcut_and_the_previous_defaults_are_unchanged()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        var byKey = reg.All.Where(d => d.DefaultShortcut != null).GroupBy(d => CommandRegistry.Normalize(d.DefaultShortcut));
        byKey.Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(d => d.Id))}").Should().BeEmpty("aucune touche réaffectée en double");
        // raccourcis antérieurs à P19/c : jamais réaffectés
        var before = new Dictionary<string, string>
        {
            ["file.new"] = "Ctrl+N", ["file.open"] = "Ctrl+O", ["file.save"] = "Ctrl+S", ["file.save.as"] = "Ctrl+Shift+S", ["edit.undo"] = "Ctrl+Z", ["edit.redo"] = "Ctrl+Y",
            ["edit.delete"] = "Delete", ["edit.select.all"] = "Ctrl+A", ["view.zoom.in"] = "Ctrl+Add", ["view.zoom.out"] = "Ctrl+Subtract", ["view.zoom.fit"] = "Ctrl+0",
            ["view.theme.toggle"] = "Ctrl+Shift+T", ["draw.wire"] = "W", ["draw.line"] = "L", ["draw.text"] = "T", ["tools.command-palette"] = "Ctrl+Shift+P",
            ["window.folio.next"] = "Ctrl+PageDown", ["window.folio.previous"] = "Ctrl+PageUp", ["help.docs.open"] = "F1", ["component.edit.properties"] = "Alt+Enter",
            ["edit.cut"] = "Ctrl+X", ["edit.copy"] = "Ctrl+C", ["edit.paste"] = "Ctrl+V", ["edit.paste.in.place"] = "Ctrl+Shift+V", ["edit.duplicate"] = "Ctrl+D", ["edit.rotate"] = "R",
            ["edit.rotate.ccw"] = "Shift+R", ["edit.mirror"] = "M", ["edit.rename"] = "F2", ["edit.select.invert"] = "Ctrl+Shift+I", ["edit.find"] = "Ctrl+F", ["edit.find.replace"] = "Ctrl+H",
            ["view.grid.toggle"] = "F7", ["view.snap.toggle"] = "F9", ["view.rulers.toggle"] = "Ctrl+R", ["window.goto"] = "Ctrl+G", ["window.goto.related"] = "Ctrl+Shift+G",
            ["tools.search"] = "Ctrl+K", ["appearance.open"] = "Ctrl+Shift+OemComma", ["file.exit"] = "Alt+F4",
        };
        foreach (var (id, key) in before) reg.DefaultShortcutOf(id).Should().Be(key, id);
    }

    [Fact]
    public void Tool_keys_start_the_tools_when_the_canvas_has_the_focus()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig);
        var f = vm.ActiveFolio!;
        vm.HandleKey("W", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<WireTool>();
        vm.HandleKey("Escape", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<SelectTool>();
        vm.HandleKey("T", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<TextTool>();
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.HandleKey("L", KeyFocus.Other).Should().BeTrue();
        f.Tool.Should().BeOfType<LineTool>();
    }

    [Fact]
    public void Symbol_key_opens_the_quick_search_when_the_interface_has_one_otherwise_the_library()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Make(rig);
        int library = 0; vm.ShowLibraryRequested += () => library++;
        vm.HandleKey("S", KeyFocus.Canvas).Should().BeTrue();
        library.Should().Be(1, "sans recherche rapide : bibliothèque, comme avant");
        ui.SymbolSearches.Should().Be(1);
        ui.SymbolSearchAvailable = true;
        vm.HandleKey("S", KeyFocus.Canvas).Should().BeTrue();
        library.Should().Be(1);
        ui.SymbolSearches.Should().Be(2);
    }

    [Fact]
    public void Cable_tag_and_terminal_keys_run_their_commands()
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        vm.HandleKey("C", KeyFocus.Canvas).Should().BeTrue();
        vm.HandleKey("N", KeyFocus.Canvas).Should().BeTrue();
        ran.Should().Equal("cable.new", "tag.auto");
        // « B » : ajouter des bornes exige un bornier ; sans bornier la touche ne fait rien (et ne plante pas)
        vm.HandleKey("B", KeyFocus.Canvas).Should().BeFalse();
        ran.Should().NotContain("terminal.add");
    }

    [Theory]
    [InlineData("W")]
    [InlineData("T")]
    [InlineData("S")]
    [InlineData("C")]
    [InlineData("N")]
    [InlineData("Z")]
    [InlineData("Shift+S")]
    [InlineData("Enter")]
    [InlineData("F8")]
    [InlineData("Ctrl+1")]
    [InlineData("Ctrl+Z")]
    [InlineData("Ctrl+A")]
    public void Nothing_fires_while_a_text_field_is_being_edited(string key)
    {
        using var rig = new Rig();
        var (vm, ui, ran) = Make(rig);
        vm.HandleKey(key, KeyFocus.TextInput).Should().BeFalse();
        ran.Should().BeEmpty();
        vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
        ui.SymbolSearches.Should().Be(0);
    }

    [Fact]
    public void In_a_text_field_ctrl_shortcuts_like_save_still_work_but_not_the_single_keys()
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        vm.HandleKey("Ctrl+S", KeyFocus.TextInput);
        ran.Should().Contain("file.save");
        ran.Clear();
        vm.HandleKey("F7", KeyFocus.TextInput).Should().BeFalse("les touches de fonction restent aussi au champ");
        ran.Should().BeEmpty();
    }

    [Theory]
    [InlineData("W")]
    [InlineData("S")]
    [InlineData("Z")]
    [InlineData("Enter")]
    public void Bare_keys_are_left_to_lists_and_trees_for_navigation(string key)
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        // revue P19 I5 : une commande répétable existe (W puis Échap sur le canevas) : Entrée dans la liste ne la relance pas
        vm.HandleKey("W", KeyFocus.Canvas).Should().BeTrue();
        vm.HandleKey("Escape", KeyFocus.Canvas).Should().BeTrue();
        vm.LastRepeatableCommand.Should().Be("draw.wire");
        ran.Clear();
        vm.HandleKey(key, KeyFocus.ItemList).Should().BeFalse();
        ran.Should().BeEmpty();
        vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
    }

    [Fact]
    public void Modified_shortcuts_still_work_from_lists_and_the_user_override_wins_over_a_default()
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        vm.HandleKey("Ctrl+K", KeyFocus.ItemList).Should().BeTrue("Ctrl+K : raccourci à Ctrl, actif partout");
        vm.Registry.Assign("draw.wire", "Q").Status.Should().Be(ShortcutCheckStatus.Ok);
        vm.HandleKey("W", KeyFocus.Canvas).Should().BeFalse();
        vm.HandleKey("Q", KeyFocus.Canvas).Should().BeTrue();
        vm.ActiveFolio!.Tool.Should().BeOfType<WireTool>();
        ran.Should().Contain("draw.wire");
    }

    [Fact]
    public void Repeat_replays_the_last_drawing_command_on_an_empty_canvas_only()
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.CanExecute("edit.repeat").Should().BeFalse("rien à répéter au départ");
        vm.HandleKey("W", KeyFocus.Canvas);
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.LastRepeatableCommand.Should().Be("draw.wire");
        vm.HandleKey("Enter", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<WireTool>();
        vm.LastRepeatableCommand.Should().Be("draw.wire", "la répétition ne devient pas elle-même la dernière commande");

        // un outil actif garde Entrée (validation de l'outil) ; une sélection aussi
        vm.Registry.CanExecute("edit.repeat").Should().BeFalse();
        vm.HandleKey("Escape", KeyFocus.Canvas);
        var s = vm.AddSymbol(f.FolioId, 20, 20);
        f.Selection.Set(new[] { s.Id });
        vm.Registry.CanExecute("edit.repeat").Should().BeFalse();
        f.Selection.Clear();
        vm.Registry.CanExecute("edit.repeat").Should().BeTrue();
    }

    [Fact]
    public void Navigation_commands_and_undo_are_never_repeated()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig);
        vm.HandleKey("W", KeyFocus.Canvas);
        vm.HandleKey("Escape", KeyFocus.Canvas);
        foreach (var id in new[] { "view.grid.toggle", "view.zoom.fit", "edit.undo", "file.save", "tools.search", "settings.open", "help.docs.open" })
            vm.Registry.Execute(id);
        vm.LastRepeatableCommand.Should().Be("draw.wire");
    }

    [Fact]
    public void Last_symbol_and_ctrl_digits_reinsert_the_recent_symbols()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig, catalog: true);
        var f = vm.ActiveFolio!;
        int library = 0; vm.ShowLibraryRequested += () => library++;
        vm.HandleKey("Shift+S", KeyFocus.Canvas).Should().BeTrue();
        library.Should().Be(1, "aucun symbole récent : la recherche (ici la bibliothèque) s'ouvre");
        f.Tool.Should().BeOfType<SelectTool>();

        vm.Library.RecordInsert(Helpers.Sym);
        vm.HandleKey("Shift+S", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<InsertSymbolTool>().Which.SymbolKey.Should().Be(Helpers.Sym);
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.HandleKey("Ctrl+1", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<InsertSymbolTool>();
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.HandleKey("Ctrl+4", KeyFocus.Canvas);
        f.Tool.Should().BeOfType<SelectTool>("pas de quatrième symbole récent");
    }

    [Fact]
    public void Repeat_after_a_symbol_insertion_places_the_last_symbol_again()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig, catalog: true);
        var f = vm.ActiveFolio!;
        vm.Library.RecordInsert(Helpers.Sym);
        vm.Registry.Execute("symbol.insert", Helpers.Sym);
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.HandleKey("Enter", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.Should().BeOfType<InsertSymbolTool>();
    }

    [Fact]
    public void Quick_symbol_search_filters_by_name_key_and_accents_and_shows_recents_without_text()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig, catalog: true);
        var search = new SymbolQuickSearchViewModel(vm);
        search.Results.Should().BeEmpty("pas de récent");
        vm.Library.RecordInsert(Helpers.Sym);
        new SymbolQuickSearchViewModel(vm).Results.Select(r => r.Key).Should().Equal(Helpers.Sym);
        search.Query = "TEST";
        search.Results.Select(r => r.Key).Should().Equal(Helpers.Sym);
        search.Query = "t.sy";
        search.Results.Should().HaveCount(1);
        search.Query = "zzz";
        search.Results.Should().BeEmpty();
        search.Selected.Should().Be(-1);
        search.Query = "test";
        search.Move(5);
        search.Selected.Should().Be(0);
        search.Accept().Should().BeTrue();
        vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>();
    }

    [Fact]
    public void Quick_search_refuses_unknown_keys()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig, catalog: true);
        vm.StartSymbolInsertion("n.existe.pas").Should().BeFalse();
        vm.StartSymbolInsertion(Helpers.Sym).Should().BeTrue();
    }

    [Fact]
    public void Ortho_key_toggles_the_mode_persists_it_and_constrains_line_segments()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig);
        var f = vm.ActiveFolio!;
        vm.OrthoMode.Should().BeFalse();
        vm.HandleKey("L", KeyFocus.Canvas);
        f.PointerDown(new LammeCAD.Domain.Geometry.Point2(10, 10), System.Windows.Input.ModifierKeys.None);
        f.PointerMove(new LammeCAD.Domain.Geometry.Point2(50, 14), System.Windows.Input.ModifierKeys.None);
        f.Tool.Preview.Single().Points[^1].Y.Should().NotBe(10, "sans ortho le segment suit la grille");
        f.Tool.Cancel();

        vm.HandleKey("F8", KeyFocus.Canvas).Should().BeTrue();
        vm.OrthoMode.Should().BeTrue();
        vm.HandleKey("Escape", KeyFocus.Canvas);
        vm.HandleKey("L", KeyFocus.Canvas);
        f.PointerDown(new LammeCAD.Domain.Geometry.Point2(10, 10), System.Windows.Input.ModifierKeys.None);
        f.PointerMove(new LammeCAD.Domain.Geometry.Point2(50, 14), System.Windows.Input.ModifierKeys.None);
        var end = f.Tool.Preview.Single().Points[^1];
        (end.Y == 10 || end.X == 10).Should().BeTrue("mode ortho : segment horizontal ou vertical");

        rig.Vm().OrthoMode.Should().BeTrue("réglage enregistré dans ui.json");
    }

    [Fact]
    public void Zoom_selection_and_zoom_all_are_available_without_error()
    {
        using var rig = new Rig();
        var (vm, _, ran) = Make(rig);
        var f = vm.ActiveFolio!;
        vm.HandleKey("Z", KeyFocus.Canvas).Should().BeTrue("sans sélection : zoom tout");
        var s = vm.AddSymbol(f.FolioId, 100, 100);
        f.Selection.Set(new[] { s.Id });
        vm.HandleKey("Z", KeyFocus.Canvas).Should().BeTrue();
        vm.HandleKey("Ctrl+0", KeyFocus.Canvas).Should().BeTrue();
        ran.Should().Equal("view.zoom.selection", "view.zoom.selection", "view.zoom.fit");
    }

    [Fact]
    public void Rotation_and_mirror_keys_act_on_the_symbol_being_placed()
    {
        using var rig = new Rig();
        var (vm, _, _) = Make(rig, catalog: true);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("symbol.insert", Helpers.Sym);
        f.PointerMove(new LammeCAD.Domain.Geometry.Point2(50, 50), System.Windows.Input.ModifierKeys.None);
        var before = f.Tool.GhostSymbol!;
        vm.HandleKey("R", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.GhostSymbol!.Rotation.Should().NotBe(before.Rotation);
        vm.HandleKey("M", KeyFocus.Canvas).Should().BeTrue();
        f.Tool.GhostSymbol!.Mirror.Should().NotBe(before.Mirror);
    }

    [Fact]
    public void Dock_defaults_all_have_a_real_shortcut_from_the_registry()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var expected = new Dictionary<string, string> { ["draw.select"] = "Escape", ["symbol.insert"] = "S", ["draw.wire"] = "W", ["cable.new"] = "C", ["draw.text"] = "T", ["tag.auto"] = "N" };
        LammeCAD.Application.Navigation.DockCatalog.Defaults.Should().BeEquivalentTo(expected.Keys);
        foreach (var (id, key) in expected) vm.Registry.ShortcutOf(id).Should().Be(key, id);
    }

    [Fact]
    public void Every_new_command_has_titles_in_both_languages()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "edit.repeat", "symbol.last", "view.ortho.toggle", "view.zoom.selection", "settings.open", "help.shortcuts.sheet" }.Concat(Enumerable.Range(1, 9).Select(n => $"symbol.recent.{n}")))
        {
            reg.Find(id).Should().NotBeNull(id);
            Text.Has("cmd." + id, Text.French).Should().BeTrue(id);
            Text.Has("cmd." + id, Text.English).Should().BeTrue(id);
            reg.Title(id, Text.French).Should().Be(reg.Find(id)!.Title);
        }
    }

    [Fact]
    public void Settings_and_sheet_commands_open_their_windows()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Make(rig);
        vm.HandleKey("Ctrl+OemComma", KeyFocus.Canvas).Should().BeTrue();
        ui.SettingsWindows.Should().Be(1);
        vm.HandleKey("Shift+F1", KeyFocus.Canvas).Should().BeTrue();
        ui.ShortcutSheets.Should().Be(1);
        vm.Registry.Execute("env.shortcuts.config");
        ui.ShortcutEditors.Should().Be(1);
    }
}

/// <summary>P19/c : éditeur de raccourcis (modèle) : recherche, capture, conflit, réinitialisation, import/export, persistance.</summary>
public class ShortcutEditorTests
{
    [Fact]
    public void Search_matches_title_menu_id_and_shortcut_ignoring_case_and_accents()
    {
        using var rig = new Rig();
        var ed = new ShortcutEditorViewModel(rig.Vm().Registry);
        ed.Rows.Count.Should().BeGreaterThan(100);
        ed.Search = "fil";
        ed.Filtered.Should().Contain(r => r.Id == "draw.wire");
        ed.Search = "edit.undo";
        ed.Filtered.Select(r => r.Id).Should().Contain("edit.undo");
        ed.Search = "ctrl+s";
        ed.Filtered.Select(r => r.Id).Should().Contain("file.save");
        ed.Search = "Parametres";
        ed.Filtered.Select(r => r.Id).Should().Contain("settings.open", "accents ignorés");
        ed.Search = "zzzz-introuvable";
        ed.Filtered.Should().BeEmpty();
        ed.Search = "";
        ed.Filtered.Count.Should().Be(ed.Rows.Count);
    }

    [Fact]
    public void Capture_assigns_and_persists_across_restarts()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Capture("draw.wire", "Q").Should().BeTrue();
        ed.Find("draw.wire")!.Shortcut.Should().Be("Q");
        ed.Find("draw.wire")!.IsCustomized.Should().BeTrue();
        AppSettings.Load(rig.Settings).ShortcutOverrides.Should().ContainKey("draw.wire").WhoseValue.Should().Be("Q");
        var again = rig.Vm();
        again.Registry.ShortcutOf("draw.wire").Should().Be("Q");
        again.Registry.CommandFor("W").Should().BeNull();
    }

    [Fact]
    public void Conflict_waits_for_a_decision_then_replace_moves_the_key_or_cancel_keeps_everything()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Capture("draw.line", "W").Should().BeFalse();
        ed.HasPending.Should().BeTrue();
        ed.Pending!.OtherId.Should().Be("draw.wire");
        ed.Status.Should().Contain("draw.wire".Length > 0 ? vm.Registry.Title("draw.wire") : "");
        vm.Registry.ShortcutOf("draw.line").Should().Be("L");
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");

        ed.CancelPending();
        ed.HasPending.Should().BeFalse();
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");

        ed.Capture("draw.line", "W");
        ed.ConfirmReplace().Should().BeTrue();
        vm.Registry.ShortcutOf("draw.line").Should().Be("W");
        vm.Registry.ShortcutOf("draw.wire").Should().BeNull();
        ed.Find("draw.wire")!.Shortcut.Should().BeEmpty();
        ed.Find("draw.wire")!.Display.Should().Be(Text.Get("keys.none"));
        vm.Registry.CommandFor("W").Should().Be("draw.line");
    }

    [Fact]
    public void Reserved_and_invalid_keys_are_refused_with_a_message()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Capture("draw.wire", "Escape").Should().BeFalse();
        ed.Status.Should().Contain("Escape");
        ed.Capture("draw.wire", "Alt+F4").Should().BeFalse();
        ed.Capture("draw.wire", "Ctrl+Nope").Should().BeFalse();
        ed.Status.Should().Be(Text.Get("keys.invalid"));
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
        ed.Capture("draw.select", "Escape").Should().BeTrue("Échap reste celui de l'outil de sélection");
    }

    [Fact]
    public void Clear_reset_and_reset_all()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Clear("draw.wire");
        vm.Registry.ShortcutOf("draw.wire").Should().BeNull();
        ed.Reset("draw.wire");
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
        ed.Capture("draw.wire", "Q");
        ed.Capture("draw.text", "J");
        ed.ResetAll();
        vm.Registry.Overrides.Should().BeEmpty();
        vm.Registry.ShortcutOf("draw.text").Should().Be("T");
        AppSettings.Load(rig.Settings).ShortcutOverrides.Should().BeEmpty();
    }

    [Fact]
    public void Import_and_export_round_trip_and_hostile_files_change_nothing()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Capture("draw.wire", "Q");
        var json = ed.Export();
        ed.ResetAll();
        ed.Import(json).Should().BeTrue();
        vm.Registry.ShortcutOf("draw.wire").Should().Be("Q");

        foreach (var bad in new[] { "", "nope", "[1]", "{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":{\"f\":{\"g\":{\"h\":{\"i\":1}}}}}}}}}", new string('x', CommandRegistry.MaxProfileChars + 1) })
        {
            ed.Import(bad).Should().BeFalse();
            ed.Status.Should().Be(Text.Get("keys.import.bad"));
        }
        ed.Import("{\"draw.wire\":null,\"draw.text\":7,\"ghost\":\"Q\",\"draw.line\":\"Ctrl+W+X\"}").Should().BeTrue();
        vm.Registry.ShortcutOf("draw.wire").Should().Be("Q", "valeur nulle ignorée");
        vm.Registry.ShortcutOf("draw.text").Should().Be("T");
        vm.Registry.ShortcutOf("draw.line").Should().Be("L");
    }

    [Fact]
    public void Persisted_overrides_that_clash_with_a_default_are_restored_as_the_user_chose()
    {
        using var rig = new Rig();
        new AppSettings { ShortcutOverrides = new Dictionary<string, string> { ["draw.line"] = "W", ["ghost.cmd"] = "Q" } }.Save(rig.Settings);
        var vm = rig.Vm();
        vm.Registry.CommandFor("W").Should().Be("draw.line");
    }

    [Fact]
    public void A_settings_file_with_null_override_values_does_not_stop_the_application()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Settings);
        File.WriteAllText(Path.Combine(rig.Settings, "settings.json"), "{\"ShortcutOverrides\":{\"draw.wire\":null,\"draw.text\":\"J\"}}");
        var vm = rig.Vm();
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
        vm.Registry.ShortcutOf("draw.text").Should().Be("J");
    }
}

/// <summary>P19/c : fenêtre « Paramètres » (modèle) : réglages, effet immédiat, persistance, réinitialisation, recherche, import/export hostile.</summary>
public class SettingsModelTests
{
    private static string Prefs(Rig rig, string key) => UiSettings.Load(rig.UiDir).Prefs is { } p && p.TryGetValue(key, out var v) ? v.GetRawText() : "";

    [Fact]
    public void Every_setting_has_labels_in_both_languages_and_a_valid_default_and_a_unique_key()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        var defs = model.Definitions();
        defs.Select(d => d.Key).Should().OnlyHaveUniqueItems();
        defs.Count.Should().BeGreaterThan(30);
        foreach (var d in defs)
        {
            Text.Has("set." + d.Key, Text.French).Should().BeTrue(d.Key);
            Text.Has("set." + d.Key, Text.English).Should().BeTrue(d.Key);
            if (d.IsEditable) d.Validate(d.Default).Should().NotBeNull($"défaut de {d.Key}");
        }
        foreach (var s in model.Sections) { Text.Has("set.section." + s.Id, Text.French).Should().BeTrue(s.Id); Text.Has("set.section." + s.Id, Text.English).Should().BeTrue(s.Id); }
    }

    [Fact]
    public void Sections_cover_drawing_project_interface_files_and_shortcuts()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        model.Sections.Select(s => s.Id).Should().Equal("general", "draw", "wires", "symbols", "project", "tagging", "interface", "files", "catalog", "cables", "cabinet", "outputs", "shortcuts");
        model.Definitions().Select(d => d.Key).Should().Contain(new[]
        {
            "draw.grid.step", "draw.grid.snap", "draw.ortho", "draw.wire.color", "draw.wire.autonumber", "draw.text.height", "draw.show.unconnected",
            "project.folio.format", "project.titleblock", "project.tag.scheme", "interface.mode", "interface.dock", "interface.card", "interface.minibar",
            "interface.raillabels", "interface.language", "files.autosave.enabled", "files.autosave.interval", "files.backup.keep", "files.defaultdir", "files.articles.path",
        });
    }

    [Fact]
    public void A_change_is_applied_immediately_and_persisted_in_the_existing_storage()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("draw.show.tags", "false").Should().BeTrue();
        vm.Options.ShowTags.Should().BeFalse();
        model.Set("draw.show.unconnected", "false").Should().BeTrue();
        vm.Options.ShowUnconnectedPins.Should().BeFalse();
        Prefs(rig, "draw.show.tags").Should().Be("false");

        // réglages qui ont déjà un champ : stockage d'origine, jamais dupliqués dans Prefs
        model.Set("draw.grid.show", "false").Should().BeTrue();
        vm.Options.ShowGrid.Should().BeFalse();
        UiSettings.Load(rig.UiDir).ShowGrid.Should().BeFalse();
        Prefs(rig, "draw.grid.show").Should().BeEmpty();
        model.Set("draw.grid.snap", "false");
        vm.Snapper.GridEnabled.Should().BeFalse();
        UiSettings.Load(rig.UiDir).SnapToGrid.Should().BeFalse();
        model.Set("interface.dock", "false");
        vm.Chrome.ShowDock.Should().BeFalse();
        UiSettings.Load(rig.UiDir).ShowDock.Should().BeFalse();
        Prefs(rig, "interface.dock").Should().BeEmpty();

        var again = rig.Vm();
        again.Options.ShowTags.Should().BeFalse();
        again.Options.ShowUnconnectedPins.Should().BeFalse();
        again.Options.ShowGrid.Should().BeFalse();
        again.Chrome.ShowDock.Should().BeFalse();
    }

    [Fact]
    public void Tool_settings_reach_the_tool_context_of_open_folios_and_of_new_ones()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("draw.wire.color", "BU").Should().BeTrue();
        model.Set("draw.wire.autonumber", "true");
        model.Set("draw.text.height", "5");
        var ctx = vm.ActiveFolio!.Context;
        ctx.DefaultWireColor.Should().Be("BU");
        ctx.AutoNumberWires.Should().BeTrue();
        ctx.Style.TextHeight.Should().Be(5);
        var again = rig.Vm();
        again.ActiveFolio!.Context.DefaultWireColor.Should().Be("BU");
        again.ActiveFolio!.Context.Style.TextHeight.Should().Be(5);
    }

    [Fact]
    public void A_wire_drawn_after_the_setting_gets_the_color()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        new SettingsViewModel(vm).Set("draw.wire.color", "RD");
        var f = vm.ActiveFolio!;
        vm.HandleKey("W", KeyFocus.Canvas);
        f.PointerDown(new LammeCAD.Domain.Geometry.Point2(10, 10), System.Windows.Input.ModifierKeys.None);
        f.PointerUp(new LammeCAD.Domain.Geometry.Point2(10, 10), System.Windows.Input.ModifierKeys.None);
        f.PointerDown(new LammeCAD.Domain.Geometry.Point2(50, 10), System.Windows.Input.ModifierKeys.None);
        f.PointerUp(new LammeCAD.Domain.Geometry.Point2(50, 10), System.Windows.Input.ModifierKeys.None);
        vm.HandleKey("Enter", KeyFocus.Canvas);
        vm.Doc.All<Wire>().Single().Color.Should().Be("RD");
    }

    [Theory]
    [InlineData("draw.grid.step", "abc")]
    [InlineData("draw.grid.step", "")]
    [InlineData("draw.grid.step", "0.1")]
    [InlineData("draw.grid.step", "1000")]
    [InlineData("draw.grid.step", "NaN")]
    [InlineData("draw.grid.step", "Infinity")]
    [InlineData("draw.grid.step", "1e999")]
    [InlineData("draw.text.height", "-3")]
    [InlineData("draw.show.tags", "peut-être")]
    [InlineData("draw.show.tags", "1")]
    [InlineData("draw.wire.color", "PURPLE")]
    [InlineData("project.folio.format", "A9")]
    [InlineData("project.titleblock", "../../etc")]
    [InlineData("files.autosave.interval", "5000")]
    [InlineData("files.autosave.interval", "10")]
    [InlineData("files.backup.keep", "0")]
    [InlineData("files.defaultdir", "relatif\\dossier")]
    [InlineData("files.defaultdir", "C:\\bon\\\u0007mauvais")]
    [InlineData("interface.language", "klingon")]
    [InlineData("interface.mode", "retro")]
    public void Invalid_input_is_refused_and_the_setting_keeps_its_value(string key, string raw)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        var item = model.Find(key)!;
        var before = item.Value;
        model.Set(key, raw).Should().BeFalse();
        item.Value.Should().Be(before);
        item.Error.Should().Be(Text.Get("set.invalid"));
        UiSettings.Load(rig.UiDir).Prefs.Should().BeNull("rien n'a été écrit");
    }

    [Fact]
    public void Text_is_bounded_and_numbers_are_normalised_with_a_decimal_comma_accepted()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        model.Set("draw.grid.step", "2,5").Should().BeTrue();
        model.Find("draw.grid.step")!.Value.Should().Be("2.5");
        model.Set("files.autosave.interval", "90.4").Should().BeTrue();
        model.Find("files.autosave.interval")!.Value.Should().Be("90");
        model.Set("draw.wire.color", "bu").Should().BeTrue();
        model.Find("draw.wire.color")!.Value.Should().Be("BU", "forme canonique de la liste");
    }

    [Fact]
    public void Reset_removes_the_stored_value_and_restores_the_default_effect()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("draw.grid.step", "10");
        Prefs(rig, "draw.grid.step").Should().Be("10");
        model.Reset("draw.grid.step");
        Prefs(rig, "draw.grid.step").Should().BeEmpty();
        model.Find("draw.grid.step")!.Value.Should().Be("5");

        model.Set("draw.show.tags", "false");
        model.Reset("draw.show.tags");
        vm.Options.ShowTags.Should().BeTrue();
        model.Set("files.backup.keep", "3");
        model.Reset("files.backup.keep");
        vm.Settings.BackupKeep.Should().Be(AppSettings.DefaultBackupKeep);
    }

    [Fact]
    public void Reset_section_only_touches_that_section_and_reset_all_restores_everything()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("draw.show.tags", "false");
        model.Set("draw.grid.show", "false");
        model.Set("draw.ortho", "true");
        model.Set("project.folio.format", "A4");
        model.Set("interface.dock", "false");
        model.Set("files.autosave.interval", "300");
        model.ResetSection("draw");
        vm.Options.ShowTags.Should().BeFalse("autre section");
        model.ResetSection("symbols");
        vm.Options.ShowTags.Should().BeTrue();
        vm.Options.ShowGrid.Should().BeTrue();
        vm.OrthoMode.Should().BeFalse();
        model.Find("project.folio.format")!.Value.Should().Be("A4", "autre section");
        vm.Chrome.ShowDock.Should().BeFalse("autre section");
        model.ResetAll();
        model.Find("project.folio.format")!.Value.Should().Be("A3");
        vm.Chrome.ShowDock.Should().BeTrue();
        vm.Settings.AutosaveIntervalSeconds.Should().Be(AppSettings.DefaultAutosaveSeconds);
    }

    [Fact]
    public void Reset_section_of_shortcuts_restores_every_shortcut()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Shortcuts.Capture("draw.wire", "Q");
        model.ResetSection("shortcuts");
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
    }

    [Fact]
    public void Search_filters_across_sections_ignoring_case_and_accents()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        model.Visible.Should().HaveCount(1, "sans recherche : la section choisie");
        model.Search = "grille";
        model.Visible.SelectMany(v => v.Items).Select(i => i.Key).Should().Contain(new[] { "draw.grid.show", "draw.grid.snap", "draw.grid.step" });
        model.Search = "NUMEROTER";
        model.Visible.SelectMany(v => v.Items).Select(i => i.Key).Should().Contain("draw.wire.autonumber");
        model.Search = "sauvegardes conservees";
        model.Visible.SelectMany(v => v.Items).Select(i => i.Key).Should().Equal("files.backup.keep");
        model.Search = "xyz-rien";
        model.Visible.Should().BeEmpty();
        model.Search = "raccourcis";
        model.Visible.Should().Contain(v => v.Section.IsShortcuts);
        model.Search = "";
        model.Visible.Should().HaveCount(1);
    }

    [Fact]
    public void Search_follows_the_language()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        using var _ = Text.Use(Text.English);
        model.Search = "grid step";
        model.Visible.SelectMany(v => v.Items).Select(i => i.Key).Should().Contain("draw.grid.step");
        model.Find("draw.grid.step")!.Label.Should().Be("Grid step for new projects (mm)");
    }

    [Fact]
    public void Autosave_settings_apply_to_the_application_preferences()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("files.autosave.enabled", "false");
        model.Set("files.autosave.interval", "120");
        model.Set("files.backup.keep", "25");
        vm.Settings.AutosaveEnabled.Should().BeFalse();
        vm.AutosaveInterval.Should().Be(TimeSpan.FromSeconds(120));
        var saved = AppSettings.Load(rig.Settings);
        saved.AutosaveEnabled.Should().BeFalse();
        saved.AutosaveIntervalSeconds.Should().Be(120);
        saved.BackupKeep.Should().Be(25);
    }

    [Fact]
    public void Language_and_interface_settings_use_their_existing_storage()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("interface.language", "en");
        UiSettings.Load(rig.UiDir).Language.Should().Be("en");
        model.Reset("interface.language");
        UiSettings.Load(rig.UiDir).Language.Should().BeNull();
        model.Set("interface.raillabels", "false");
        model.Set("interface.minibar", "false");
        model.Set("interface.card", "false");
        model.Set("interface.statusbar", "true");
        vm.Chrome.ShowRailLabels.Should().BeFalse();
        vm.Chrome.ShowMiniBar.Should().BeFalse();
        vm.Chrome.ShowCard.Should().BeFalse();
        vm.Chrome.ShowStatusBar.Should().BeTrue();
        var saved = UiSettings.Load(rig.UiDir);
        (saved.ShowRailLabels, saved.ShowMiniBar, saved.ShowCard, saved.ShowStatusBar).Should().Be((false, false, false, true));
    }

    [Fact]
    public void Actions_run_existing_commands_and_info_rows_are_read_only()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var model = new SettingsViewModel(vm);
        model.RunAction("interface.appearance");
        ui.AppearanceWindows.Should().Be(1);
        model.Set("files.articles.path", "x").Should().BeFalse();
        model.Set("interface.appearance", "x").Should().BeFalse();
        model.Find("files.library.path")!.Value.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Default_folder_is_given_to_the_file_pickers_only_when_it_exists()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var model = new SettingsViewModel(vm);
        var dir = Path.Combine(rig.Root, "mes-projets");
        model.Set("files.defaultdir", dir).Should().BeTrue("un chemin absolu est admis même s'il n'existe pas encore");
        ui.DefaultDirectory.Should().BeNull("dossier absent : ignoré");
        Directory.CreateDirectory(dir);
        model.Set("files.defaultdir", dir);
        ui.DefaultDirectory.Should().Be(dir);
        rig.Vm(ui);
        ui.DefaultDirectory.Should().Be(dir, "relu au démarrage");
        model.Set("files.defaultdir", "").Should().BeTrue();
        ui.DefaultDirectory.Should().BeNull();
    }

    // ---------- réglages par défaut d'un nouveau projet ----------

    [Fact]
    public void Untouched_defaults_write_nothing_into_a_new_project()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Doc.UndoHistory.Should().BeEmpty();
        vm.IsModified.Should().BeFalse();
        vm.Doc.Info!.Settings.TryGetValue("defaults.folio.width", out _).Should().BeFalse();
        vm.Doc.Folios.Single().Width.Should().Be(420);
    }

    [Fact]
    public void New_project_gets_the_chosen_format_grid_title_block_and_numbering_without_being_modified()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        model.Set("project.folio.format", "A4");
        model.Set("project.folio.orientation", "portrait");
        model.Set("draw.grid.step", "2.5");
        model.Set("project.titleblock", "extended");
        model.Set("project.tag.scheme", "PerFolio");
        model.Set("project.wire.scheme", "FolioColumn");
        vm.Registry.Execute("file.new").Should().BeTrue();
        var folio = vm.Doc.Folios.Single();
        (folio.Width, folio.Height, folio.GridSpacing).Should().Be((210, 297, 2.5));
        var s = vm.Doc.Info!.Settings;
        s.TryGetValue("titleblock.template", out var tb).Should().BeTrue(); tb.Should().Be("extended");
        s.TryGetValue("tag.scheme", out var tag).Should().BeTrue(); tag.Should().Be("PerFolio");
        s.TryGetValue("wire.scheme", out var wire).Should().BeTrue(); wire.Should().Be("FolioColumn");
        vm.IsModified.Should().BeFalse("un projet neuf reste « non modifié »");

        vm.Registry.Execute("folio.add");
        vm.Doc.Folios.Last().Should().Match<Folio>(f => f.Width == 210 && f.Height == 297 && f.GridSpacing == 2.5);

        // le réglage suit aussi un redémarrage
        var restarted = rig.Vm();
        restarted.Doc.Folios.Single().Width.Should().Be(210);
    }

    [Fact]
    public void Landscape_formats_put_the_long_side_first()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        new SettingsViewModel(vm).Set("project.folio.format", "A2");
        vm.Registry.Execute("file.new");
        (vm.Doc.Folios.Single().Width, vm.Doc.Folios.Single().Height).Should().Be((594, 420));
    }

    [Fact]
    public void Corrupt_stored_project_defaults_fall_back_to_the_built_in_values()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"),
            "{\"Prefs\":{\"project.folio.format\":\"Z9\",\"draw.grid.step\":-4,\"project.tag.scheme\":\"Inconnu\",\"project.titleblock\":7,\"draw.wire.color\":\"PURPLE\"}}");
        var vm = rig.Vm();
        vm.Doc.Folios.Single().Width.Should().Be(420);
        vm.Doc.UndoHistory.Should().BeEmpty();
        vm.DefaultWireColor.Should().BeEmpty();
    }

    // ---------- lecture tolérante de ui.json ----------

    [Fact]
    public void Wrong_typed_values_are_ignored_one_by_one_and_the_rest_is_kept()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"),
            "{\"ShowGrid\":false,\"Prefs\":{\"draw.show.tags\":\"oui\",\"draw.show.wirenumbers\":false,\"draw.text.height\":\"grand\",\"draw.ortho\":true,\"x\":{\"a\":[1]}}}");
        var vm = rig.Vm();
        vm.Options.ShowGrid.Should().BeFalse();
        vm.Options.ShowTags.Should().BeTrue("valeur de mauvais type : défaut");
        vm.Options.ShowWireNumbers.Should().BeFalse();
        vm.DefaultTextHeight.Should().Be(3.5);
        vm.OrthoMode.Should().BeTrue();
    }

    [Fact]
    public void A_prefs_field_of_the_wrong_type_does_not_reset_the_other_settings()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"), "{\"ShowGrid\":false,\"Prefs\":5}");
        var vm = rig.Vm();
        vm.Options.ShowGrid.Should().BeFalse();
        vm.OrthoMode.Should().BeFalse();
    }

    [Fact]
    public void Prefs_are_capped_in_number()
    {
        var s = new UiSettings();
        for (int i = 0; i < UiSettings.MaxPrefs + 50; i++) s.SetPref("k" + i, JsonSerializer.SerializeToElement(i));
        s.Prefs!.Count.Should().Be(UiSettings.MaxPrefs);
        s.RemovePref("k0").Should().BeTrue();
        s.SetPref("nouveau", JsonSerializer.SerializeToElement(true));
        s.PrefBool("nouveau", false).Should().BeTrue();
    }

    // ---------- import / export ----------

    [Fact]
    public void Export_then_import_reproduces_every_setting_on_another_installation()
    {
        using var rigA = new Rig();
        var a = new SettingsViewModel(rigA.Vm());
        a.Set("draw.grid.step", "10"); a.Set("draw.ortho", "true"); a.Set("draw.wire.color", "GN"); a.Set("draw.show.junctions", "false");
        a.Set("project.folio.format", "A1"); a.Set("interface.minibar", "false"); a.Set("files.autosave.interval", "240"); a.Set("files.backup.keep", "7");
        a.Shortcuts.Capture("draw.wire", "Q");
        var json = a.Export();
        using (var doc = JsonDocument.Parse(json))
        {
            doc.RootElement.GetProperty("format").GetString().Should().Be("lammecad-settings");
            doc.RootElement.GetProperty("settings").GetProperty("draw.grid.step").GetDouble().Should().Be(10);
            doc.RootElement.GetProperty("settings").GetProperty("draw.ortho").GetBoolean().Should().BeTrue();
            doc.RootElement.GetProperty("shortcuts").GetProperty("draw.wire").GetString().Should().Be("Q");
        }

        using var rigB = new Rig();
        var vmB = rigB.Vm();
        var b = new SettingsViewModel(vmB);
        var result = b.Import(json);
        result.Error.Should().BeNull();
        result.Invalid.Should().BeEmpty();
        foreach (var d in b.Definitions().Where(d => d.IsEditable))
            b.Find(d.Key)!.Value.Should().Be(a.Find(d.Key)!.Value, d.Key);
        vmB.Registry.ShortcutOf("draw.wire").Should().Be("Q");
        vmB.OrthoMode.Should().BeTrue();
        rigB.Vm().Options.ShowJunctions.Should().BeFalse("persisté par l'import");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas du json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("12")]
    [InlineData("\"{}\"")]
    [InlineData("{\"settings\":")]
    [InlineData("{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":{\"f\":{\"g\":{\"h\":{\"i\":1}}}}}}}}}")]
    public void Unreadable_import_files_change_nothing_and_report_an_error(string json)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        var r = model.Import(json);
        r.Error.Should().Be(Text.Get("set.import.bad"));
        r.Applied.Should().Be(0);
        UiSettings.Load(rig.UiDir).Prefs.Should().BeNull();
    }

    [Fact]
    public void An_oversized_import_is_refused_without_parsing()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        var big = "{\"settings\":{\"draw.grid.step\":\"" + new string('9', SettingsViewModel.MaxImportChars) + "\"}}";
        model.Import(big).Error.Should().NotBeNull();
        model.Find("draw.grid.step")!.Value.Should().Be("5");
    }

    [Fact]
    public void Hostile_values_are_ignored_entry_by_entry_and_valid_ones_still_apply()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var model = new SettingsViewModel(vm);
        var json = """
        {
          "format": "lammecad-settings",
          "settings": {
            "draw.grid.step": 1e999,
            "draw.text.height": "grand",
            "draw.show.tags": {"x": 1},
            "draw.wire.color": ["BU"],
            "project.folio.format": "A9",
            "files.defaultdir": "..\\..\\Windows",
            "files.autosave.interval": 99999,
            "interface.language": "klingon",
            "__proto__": {"polluted": true},
            "constructor": 1,
            "draw.show.junctions": false,
            "draw.grid.show": true,
            "files.articles.path": "C:\\x",
            "interface.appearance": "x"
          },
          "shortcuts": { "draw.wire": null, "ghost.cmd": "Q", "draw.text": "Ctrl+W+Z", "draw.line": "Escape", "draw.rect": 5 }
        }
        """;
        var r = model.Import(json);
        r.Error.Should().BeNull();
        r.Applied.Should().Be(2, "seuls draw.show.junctions et draw.grid.show sont valides");
        r.Invalid.Should().BeEquivalentTo("draw.grid.step", "draw.text.height", "draw.show.tags", "draw.wire.color", "project.folio.format", "files.defaultdir", "files.autosave.interval", "interface.language");
        r.Ignored.Should().BeEquivalentTo("__proto__", "constructor", "files.articles.path", "interface.appearance");
        r.Shortcuts!.Applied.Should().BeEmpty();
        r.Shortcuts.Unknown.Should().Equal("ghost.cmd");
        vm.Options.ShowJunctions.Should().BeFalse();
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
        vm.Registry.ShortcutOf("draw.line").Should().Be("L");
        model.Find("draw.grid.step")!.Value.Should().Be("5");
    }

    [Fact]
    public void Import_without_sections_or_with_wrong_section_types_is_harmless()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        var r = model.Import("{\"settings\":[1,2],\"shortcuts\":\"oui\"}");
        r.Error.Should().BeNull();
        r.Applied.Should().Be(0);
        r.Shortcuts.Should().BeNull();
        model.Import("{}").Applied.Should().Be(0);
    }

    [Fact]
    public void Import_cannot_create_unbounded_state_with_thousands_of_keys()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        var keys = string.Join(',', Enumerable.Range(0, 20000).Select(i => $"\"k{i}\":true"));
        var r = model.Import("{\"settings\":{" + keys + "}}");
        r.Applied.Should().Be(0);
        r.Ignored.Count.Should().BeLessThanOrEqualTo(1000);
        UiSettings.Load(rig.UiDir).Prefs.Should().BeNull();
    }

    [Fact]
    public void Changed_event_fires_for_a_set_a_reset_and_an_import()
    {
        using var rig = new Rig();
        var model = new SettingsViewModel(rig.Vm());
        int n = 0;
        model.Changed += () => n++;
        model.Set("draw.ortho", "true");
        model.Reset("draw.ortho");
        model.Import("{\"settings\":{\"draw.ortho\":true}}");
        n.Should().Be(3);
    }

    [Fact]
    public void Culture_does_not_change_how_numbers_are_stored()
    {
        using var rig = new Rig();
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var model = new SettingsViewModel(rig.Vm());
            model.Set("draw.grid.step", "7.5").Should().BeTrue();
            Prefs(rig, "draw.grid.step").Should().Be("7.5");
            new SettingsViewModel(rig.Vm()).Find("draw.grid.step")!.Value.Should().Be("7.5");
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}
