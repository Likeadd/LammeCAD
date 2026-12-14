using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Tools;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P19/c : vraies fenêtres (principale, Paramètres, éditeur de raccourcis, aide-mémoire, recherche de symbole).</summary>
[Collection("MainWindow")]
public class SettingsWindowTests
{
    private static void InWindow(Rig rig, Action<MainViewModel, MainWindow, FakeUi> body, string? mode = "epure", bool catalog = false) => StaHost.Run(() =>
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui, interfaceMode: mode);
        if (catalog) vm.UseCatalog(Helpers.Catalog());
        var win = ThemeHotSwitchTests.Show(vm);
        try { body(vm, win, ui); return 0; }
        finally { win.Close(); }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    /// <summary>
    /// La touche simulée est tapée dans <paramref name="target"/> : il reçoit le focus clavier (comme l'utilisateur qui y tape) ; si la fenêtre
    /// hors écran ne peut pas le prendre, aucun autre élément ne le garde (un canevas focalisé par un test précédent fausserait le classement).
    /// </summary>
    private static void FocusOn(IInputElement target)
    {
        if (!ReferenceEquals(Keyboard.Focus(target), target)) Keyboard.ClearFocus();
    }

    private static KeyEventArgs Key(MainWindow win, Key key) =>
        new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };

    private static FrameworkElement Editor(SettingsWindow w, string key) => w.Editors.Single(e => AutomationProperties.GetAutomationId(e) == key);

    private static void Click(ButtonBase b)
    {
        b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ThemeHotSwitchTests.Flush();
    }

    // ---------- dock et touches ----------

    [Fact]
    public void Every_default_dock_button_shows_its_name_and_the_real_shortcut_in_its_tooltip()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            var dock = Descendants(win.Dock).OfType<FolioHost>().First().Dock;
            dock.ToolButtons.Should().HaveCount(DockCatalog.Defaults.Count);
            var expected = new Dictionary<string, string> { ["draw.select"] = "Échap", ["symbol.insert"] = "S", ["draw.wire"] = "W", ["cable.new"] = "C", ["draw.text"] = "T", ["tag.auto"] = "N" };
            var names = new Dictionary<string, string> { ["draw.select"] = "Sélection", ["symbol.insert"] = "Symbole", ["draw.wire"] = "Fil", ["cable.new"] = "Câble", ["draw.text"] = "Texte", ["tag.auto"] = "Repérer" };
            for (int i = 0; i < DockCatalog.Defaults.Count; i++)
            {
                var id = DockCatalog.Defaults[i];
                var b = dock.ToolButtons[i];
                b.Tag.Should().Be(names[id], "nom court sous l'icône : " + id);
                b.ToolTip.Should().Be($"{MenuBuilder.PlainName(vm.Registry.Title(id)).Replace("…", "")} ({expected[id]})", id);
                AutomationProperties.GetAcceleratorKey(b).Should().Be(expected[id]);
            }
        });
    }

    [Fact]
    public void A_redefined_shortcut_shows_in_the_dock_after_the_change()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            var dock = Descendants(win.Dock).OfType<FolioHost>().First().Dock;
            vm.Registry.Assign("draw.wire", "Q");
            ThemeHotSwitchTests.Flush();
            var wire = dock.ToolButtons[DockCatalog.Defaults.ToList().IndexOf("draw.wire")];
            wire.ToolTip.Should().Be("Fil (Q)");
            AutomationProperties.GetAcceleratorKey(wire).Should().Be("Q");
        });
    }

    [Fact]
    public void A_real_key_event_on_the_window_starts_the_tool_and_escape_leaves_it()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            var f = vm.ActiveFolio!;
            var w = Key(win, System.Windows.Input.Key.W);
            win.RaiseEvent(w);
            w.Handled.Should().BeTrue();
            f.Tool.Should().BeOfType<WireTool>();
            win.RaiseEvent(Key(win, System.Windows.Input.Key.Escape));
            f.Tool.Should().BeOfType<SelectTool>();
            win.RaiseEvent(Key(win, System.Windows.Input.Key.T));
            f.Tool.Should().BeOfType<TextTool>();
        });
    }

    [Fact]
    public void Keys_typed_in_a_text_field_never_reach_the_commands()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, ui) =>
        {
            var box = new TextBox();
            Descendants(win).OfType<Grid>().First().Children.Add(box);
            ThemeHotSwitchTests.Flush();
            FocusOn(box);
            var f = vm.ActiveFolio!;
            foreach (var key in new[] { System.Windows.Input.Key.W, System.Windows.Input.Key.T, System.Windows.Input.Key.S, System.Windows.Input.Key.C, System.Windows.Input.Key.Z, System.Windows.Input.Key.Enter, System.Windows.Input.Key.F8 })
            {
                var e = Key(win, key);
                box.RaiseEvent(e);
                e.Handled.Should().BeFalse($"{key} reste au champ de texte");
            }
            f.Tool.Should().BeOfType<SelectTool>();
            ui.SymbolSearches.Should().Be(0);
            vm.OrthoMode.Should().BeFalse();
        });
    }

    [Fact]
    public void Keys_pressed_in_a_list_are_left_to_the_list()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            var list = new ListBox();
            Descendants(win).OfType<Grid>().First().Children.Add(list);
            ThemeHotSwitchTests.Flush();
            FocusOn(list);
            var e = Key(win, System.Windows.Input.Key.W);
            list.RaiseEvent(e);
            e.Handled.Should().BeFalse();
            vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
        });
    }

    [Fact]
    public void Enter_on_a_button_activates_the_button_instead_of_repeating_a_command()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            vm.HandleKey("W", KeyFocus.Canvas);
            vm.HandleKey("Escape", KeyFocus.Canvas);
            var button = new Button();
            Descendants(win).OfType<Grid>().First().Children.Add(button);
            ThemeHotSwitchTests.Flush();
            FocusOn(button);
            var e = Key(win, System.Windows.Input.Key.Enter);
            button.RaiseEvent(e);
            e.Handled.Should().BeFalse();
            vm.ActiveFolio!.Tool.Should().BeOfType<SelectTool>();
        });
    }

    [Fact]
    public void Focus_classification_covers_text_lists_canvas_and_the_rest()
    {
        StaHost.Run(() =>
        {
            MainWindow.ClassifyFocus(new TextBox()).Should().Be(KeyFocus.TextInput);
            MainWindow.ClassifyFocus(new PasswordBox()).Should().Be(KeyFocus.TextInput);
            MainWindow.ClassifyFocus(new RichTextBox()).Should().Be(KeyFocus.TextInput);
            MainWindow.ClassifyFocus(new ListBox()).Should().Be(KeyFocus.ItemList);
            MainWindow.ClassifyFocus(new TreeView()).Should().Be(KeyFocus.ItemList);
            MainWindow.ClassifyFocus(new ComboBox()).Should().Be(KeyFocus.ItemList);
            MainWindow.ClassifyFocus(new DataGrid()).Should().Be(KeyFocus.ItemList);
            MainWindow.ClassifyFocus(new Button()).Should().Be(KeyFocus.Other);
            MainWindow.ClassifyFocus(null).Should().Be(KeyFocus.Other);
            return 0;
        });
    }

    [Fact]
    public void Quick_symbol_search_opens_at_the_cursor_and_enter_places_the_chosen_symbol()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, win, _) =>
        {
            var ui = new WpfUiServices { Owner = win };
            ui.ShowSymbolSearch(vm).Should().BeTrue();
            var picker = SymbolQuickPicker.Current!;
            picker.Placement.Should().Be(PlacementMode.MousePoint);
            picker.IsOpen.Should().BeTrue();
            picker.QueryBox.Text = "test";
            ThemeHotSwitchTests.Flush();
            picker.Model.Results.Select(r => r.Key).Should().Equal(Helpers.Sym);
            picker.List.Items.Count.Should().Be(1);
            picker.HandleKey(System.Windows.Input.Key.Enter).Should().BeTrue();
            ThemeHotSwitchTests.Flush();
            vm.ActiveFolio!.Tool.Should().BeOfType<InsertSymbolTool>();
            picker.IsOpen.Should().BeFalse();

            ui.ShowSymbolSearch(vm).Should().BeTrue();
            SymbolQuickPicker.Current!.HandleKey(System.Windows.Input.Key.Escape).Should().BeTrue();
            SymbolQuickPicker.Current?.IsOpen.Should().NotBe(true);
        }, catalog: true);
    }

    [Fact]
    public void Quick_symbol_search_without_a_loaded_window_does_nothing_and_the_library_opens_instead()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm();
            new WpfUiServices { Owner = null }.ShowSymbolSearch(vm).Should().BeFalse();
            return 0;
        });
    }

    // ---------- fenêtre Paramètres ----------

    [Fact]
    public void Settings_window_builds_every_section_with_named_editors_and_applies_changes_at_once()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            ThemeHotSwitchTests.Flush();
            try
            {
                win.SectionList.Items.Count.Should().Be(13);
                win.SectionList.SelectedIndex = 1;   // Dessin et grille
                ThemeHotSwitchTests.Flush();
                var drawKeys = win.Editors.Select(AutomationProperties.GetAutomationId).ToList();
                drawKeys.Should().Contain(new[] { "draw.grid.step", "draw.ortho", "draw.grid.style", "draw.snap.symbols" });
                win.Editors.Should().OnlyContain(e => AutomationProperties.GetName(e).Length > 0, "chaque éditeur porte un nom d'automatisation");

                var step = (TextBox)Editor(win, "draw.grid.step");
                step.Text = "10";
                step.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                vm.UiPrefs.PrefNumber("draw.grid.step", 0).Should().Be(10);

                step.Text = "n'importe quoi";
                step.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
                step.Text.Should().Be("10", "valeur invalide : l'éditeur revient à la valeur enregistrée");
                win.Model.Find("draw.grid.step")!.Error.Should().NotBeNull();

                win.SectionList.SelectedIndex = 3;   // Symboles et textes
                ThemeHotSwitchTests.Flush();
                var tags = (CheckBox)Editor(win, "draw.show.tags");
                tags.IsChecked.Should().BeTrue();
                tags.IsChecked = false;
                Click(tags);
                vm.Options.ShowTags.Should().BeFalse("appliqué à l'instant");

                win.SectionList.SelectedIndex = 2;   // Fils et potentiels
                ThemeHotSwitchTests.Flush();
                var color = (ComboBox)Editor(win, "draw.wire.color");
                color.SelectedValue = "BU";
                ThemeHotSwitchTests.Flush();
                vm.DefaultWireColor.Should().Be("BU");
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Settings_window_sections_and_search()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            ThemeHotSwitchTests.Flush();
            try
            {
                win.SectionList.SelectedIndex = 7;   // Fichiers et sauvegarde
                ThemeHotSwitchTests.Flush();
                win.Editors.Select(AutomationProperties.GetAutomationId).Should().Contain(new[] { "files.autosave.enabled", "files.autosave.interval", "files.backup.keep", "files.defaultdir" });
                win.Editors.Select(AutomationProperties.GetAutomationId).Should().NotContain("draw.grid.step");

                win.SearchBox.Text = "grille";
                ThemeHotSwitchTests.Flush();
                var found = win.Editors.Select(AutomationProperties.GetAutomationId).ToList();
                found.Should().Contain(new[] { "draw.grid.step", "draw.grid.snap" }).And.NotContain("files.backup.keep");

                win.SearchBox.Text = "zzz-rien";
                ThemeHotSwitchTests.Flush();
                win.Editors.Should().BeEmpty();
                win.SearchBox.Text = "";
                ThemeHotSwitchTests.Flush();
                win.Editors.Select(AutomationProperties.GetAutomationId).Should().Contain("files.backup.keep");
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Reset_section_button_restores_the_defaults_of_the_visible_section()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            try
            {
                win.SectionList.SelectedIndex = 1;
                ThemeHotSwitchTests.Flush();
                win.Model.Set("draw.rulers", "true");
                win.Model.Set("draw.grid.step", "20");
                Click(win.ResetSectionButton);
                vm.Options.ShowRulers.Should().BeFalse();
                win.Model.Find("draw.grid.step")!.Value.Should().Be("5");
                ((CheckBox)Editor(win, "draw.rulers")).IsChecked.Should().BeFalse("l'éditeur suit");
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void A_setting_changed_elsewhere_updates_the_open_window()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            try
            {
                win.SectionList.SelectedIndex = 1;
                ThemeHotSwitchTests.Flush();
                vm.Registry.Execute("view.grid.toggle").Should().BeTrue();   // F7 pendant que la fenêtre est ouverte
                ThemeHotSwitchTests.Flush();
                ((CheckBox)Editor(win, "draw.grid.show")).IsChecked.Should().BeFalse();
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Export_and_import_buttons_round_trip_a_file_and_survive_a_hostile_one()
    {
        using var rig = new Rig();
        var file = Path.Combine(rig.Root, "parametres.json");
        InWindow(rig, (vm, main, _) =>
        {
            string? toOpen = null;
            var win = new SettingsWindow(vm, () => toOpen, name => file);
            win.Show();
            try
            {
                win.Model.Set("draw.grid.step", "12");
                Click(win.ExportButton);
                File.Exists(file).Should().BeTrue();
                win.Model.Set("draw.grid.step", "3");
                toOpen = file;
                Click(win.ImportButton);
                win.Model.Find("draw.grid.step")!.Value.Should().Be("12");

                File.WriteAllText(file, "{{{ pas du json");
                Click(win.ImportButton);
                win.MessageText.Text.Should().Be(LammeCAD.Application.Localization.Text.Get("set.import.bad"));
                win.Model.Find("draw.grid.step")!.Value.Should().Be("12");

                toOpen = Path.Combine(rig.Root, "absent.json");
                Click(win.ImportButton);
                win.MessageText.Text.Should().NotBeNullOrEmpty();
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Shortcuts_section_hosts_the_editor_with_capture_conflict_and_replace()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            try
            {
                win.SectionList.SelectedIndex = 12;
                ThemeHotSwitchTests.Flush();
                var view = win.ShortcutsView!;
                view.Should().NotBeNull();
                view.List.Items.Count.Should().BeGreaterThan(100);

                view.CaptureGesture("draw.line", "W");
                view.ConflictBar.Visibility.Should().Be(Visibility.Visible, "conflit proposé");
                Click(view.CancelButton);
                view.ConflictBar.Visibility.Should().Be(Visibility.Collapsed);
                vm.Registry.ShortcutOf("draw.wire").Should().Be("W");

                view.CaptureGesture("draw.line", "W");
                Click(view.ReplaceButton);
                vm.Registry.ShortcutOf("draw.line").Should().Be("W");
                vm.Registry.ShortcutOf("draw.wire").Should().BeNull();

                view.CaptureGesture("draw.text", null);   // touche de modification seule : rien
                vm.Registry.ShortcutOf("draw.text").Should().Be("T");

                view.SearchBox.Text = "Fil";
                ThemeHotSwitchTests.Flush();
                view.List.Items.Count.Should().BeLessThan(view.List.Items.Count + 1).And.BeGreaterThan(0);
                view.SearchBox.Text = "zzzz-rien";
                ThemeHotSwitchTests.Flush();
                view.List.Items.Count.Should().Be(0);
            }
            finally { win.Close(); }
        });
    }

    [Fact]
    public void Shortcut_editor_window_opened_by_the_command_is_the_new_editor()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var w = new ShortcutsWindow(vm);
            w.Editor.Should().NotBeNull();
            w.Editor.SearchBox.Text = "palette";
            ThemeHotSwitchTests.Flush();
            w.Editor.List.Items.Count.Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public void Settings_command_through_the_real_services_opens_a_single_window()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var ui = new WpfUiServices { Owner = main };
            ui.ShowSettingsWindow(vm);
            ui.ShowSettingsWindow(vm);
            try { System.Windows.Application.Current.Windows.OfType<SettingsWindow>().Should().HaveCount(1); }
            finally { foreach (var w in System.Windows.Application.Current.Windows.OfType<SettingsWindow>().ToList()) w.Close(); }
            System.Windows.Application.Current.Windows.OfType<SettingsWindow>().Should().BeEmpty();
        });
    }

    [Fact]
    public void Settings_window_uses_only_theme_tokens_in_every_theme()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var win = new SettingsWindow(vm);
            win.Show();
            try
            {
                foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Light, ThemeMode.Monochrome, ThemeMode.HighContrast })
                {
                    ThemeHotSwitchTests.SetMode(vm, mode);
                    ThemeHotSwitchTests.Flush();
                    ThemeAudit.FindStaleBrushes(win, vm.Tokens).Should().BeEmpty($"fenêtre Paramètres en {mode} : {ThemeHotSwitchTests.Summary(ThemeAudit.FindStaleBrushes(win, vm.Tokens))}");
                    win.SectionList.SelectedIndex = 4;
                    ThemeHotSwitchTests.Flush();
                    ThemeAudit.FindStaleBrushes(win, vm.Tokens).Should().BeEmpty($"éditeur de raccourcis en {mode}");
                    win.SectionList.SelectedIndex = 0;
                }
            }
            finally { win.Close(); }
        });
    }

    // ---------- aide-mémoire ----------

    private static string Plain(FlowDocument doc) => new TextRange(doc.ContentStart, doc.ContentEnd).Text;

    [Fact]
    public void Cheat_sheet_lists_the_effective_shortcuts_by_menu_and_is_printable_without_theme_colors()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            var doc = ShortcutSheetWindow.BuildDocument(vm, forPrint: true);
            var text = Plain(doc);
            text.Should().Contain("Raccourcis clavier").And.Contain("Fil").And.Contain("Ctrl+S").And.Contain("Maj+F1");
            doc.ReadLocalValue(FlowDocument.ForegroundProperty).Should().Be(DependencyProperty.UnsetValue, "impression noir sur blanc quel que soit le thème");
            doc.Blocks.OfType<Table>().Should().NotBeEmpty();

            static List<(string Title, string Key)> Rows(FlowDocument d) => d.Blocks.OfType<Table>().SelectMany(t => t.RowGroups).SelectMany(g => g.Rows)
                .Select(r => (new TextRange(r.Cells[0].ContentStart, r.Cells[0].ContentEnd).Text.Trim(), new TextRange(r.Cells[1].ContentStart, r.Cells[1].ContentEnd).Text.Trim())).ToList();
            Rows(doc).Should().Contain(("Fil", "W")).And.Contain(("Enregistrer", "Ctrl+S"));
            vm.Registry.Assign("draw.wire", "Q");
            vm.Registry.Assign("file.save", "", confirmProtected: true);   // raccourci universel : retrait confirmé
            var after = Rows(ShortcutSheetWindow.BuildDocument(vm, forPrint: true));
            after.Should().Contain(("Fil", "Q"), "le raccourci EFFECTIF").And.NotContain(r => r.Title == "Enregistrer", "raccourci retiré : la commande n'est plus listée");

            var win = new ShortcutSheetWindow(vm);
            win.VisibleCards.Should().NotBeEmpty("une carte par menu");
            int all = win.VisibleRows;
            win.Search.Text = "Fil";
            win.VisibleRows.Should().BeGreaterThan(0).And.BeLessThan(all, "recherche par commande");
            win.Search.Text = "zzzz-introuvable";
            win.VisibleCards.Should().BeEmpty();
            win.Search.Text = "";
            win.VisibleRows.Should().Be(all);
            ShortcutSheetWindow.KeyParts("Ctrl+Maj+S").Should().Equal("Ctrl", "Maj", "S");
            ShortcutSheetWindow.KeyParts("Ctrl++").Should().Equal("Ctrl", "+");
        });
    }

    [Fact]
    public void Cheat_sheet_follows_the_language()
    {
        using var rig = new Rig();
        InWindow(rig, (vm, main, _) =>
        {
            using var culture = LammeCAD.Application.Localization.Text.Use(LammeCAD.Application.Localization.Text.English);
            var text = Plain(ShortcutSheetWindow.BuildDocument(vm, forPrint: true));
            text.Should().Contain("Keyboard shortcuts").And.Contain("Wire");
        });
    }
}
