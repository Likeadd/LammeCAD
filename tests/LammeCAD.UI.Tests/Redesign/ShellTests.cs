using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 4 (L7-c) : barre supérieure, navigation par domaine, recherche globale et barre d'état.</summary>
[Collection("MainWindow")]
public class ShellTests
{
    private static T OnSta<T>(Func<T> f) => ThemeHotSwitchTests.OnSta(f);

    private static IEnumerable<MenuItem> Tree(ItemsControl root)
    {
        foreach (var item in root.Items.OfType<MenuItem>())
        {
            yield return item;
            foreach (var nested in Tree(item)) yield return nested;
        }
    }

    private static IEnumerable<FrameworkElement> Visuals(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is FrameworkElement fe)
            {
                if (!fe.IsVisible) continue;
                yield return fe;
            }
            foreach (var x in Visuals(c)) yield return x;
        }
    }

    [Fact]
    public void Every_registry_command_is_reachable_from_the_menus_button_and_from_one_domain()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var root = MenuBuilder.BuildMenus(vm).Should().ContainSingle().Subject;
            var commands = Tree(root).Select(i => i.Command).Where(c => c != null).ToHashSet();
            vm.Registry.All.Where(d => !commands.Contains(vm.Cmd[d.Id])).Select(d => d.Id).Should().BeEmpty("I7 : toute commande reste dans les menus");
            return 0;
        });
        var perDomain = NavigationCatalog.Domains.SelectMany(vm.DomainCommandIds).ToList();
        vm.Registry.All.Select(d => d.Id).Except(perDomain).Should().BeEmpty("toute commande appartient à un domaine");
        vm.DomainCommandIds(NavigationCatalog.Find("schematic")!).Should().StartWith("draw.select").And.Contain(new[] { "symbol.insert", "draw.wire", "draw.line" });
    }

    [Fact]
    public void Every_domain_is_split_into_titled_sub_categories_with_a_few_primary_commands()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var icons = MenuBuilder.LoadIcons();
        foreach (var domain in NavigationCatalog.Domains)
        {
            var ids = vm.DomainCommandIds(domain);
            var groups = LammeCAD.UI.Panels.CommandGroups.For(domain.Id, ids);
            groups.SelectMany(g => g.All).Should().BeEquivalentTo(ids, $"{domain.Id} : chaque commande une seule fois");
            groups.Where(g => g.Key == "other").SelectMany(g => g.All).Should().BeEmpty($"{domain.Id} : aucune commande hors sous-catégorie");
            groups.Should().OnlyContain(g => !g.Title.StartsWith("bar.") && g.Title.Length > 0, "titre traduit");
            var primary = groups.SelectMany(g => g.Primary).ToList();
            primary.Count.Should().BeInRange(4, 12, domain.Id);
            primary.Should().OnlyContain(id => icons[MenuBuilder.IconKey(id)] is System.Windows.Media.Geometry, $"{domain.Id} : commande principale avec pictogramme");
        }
    }

    [Fact]
    public void Ctrl_k_opens_the_search_is_nobody_elses_default_and_ctrl_shift_p_is_unchanged()
    {
        var ui = System.Reflection.DispatchProxy.Create<IUiServices, CountingUi>();
        var calls = ((CountingUi)(object)ui).Calls;
        using var rig = new Rig();
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero,
            Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
        });
        using var shutdown = new Shutdown(vm);
        vm.Registry.All.Where(d => CommandRegistryNormalize(d.DefaultShortcut) == CommandRegistryNormalize("Ctrl+K")).Select(d => d.Id).Should().Equal("tools.search");
        vm.Registry.CommandFor("Ctrl+K").Should().Be("tools.search");
        vm.Registry.CommandFor("Ctrl+Shift+P").Should().Be("tools.command-palette");
        vm.Registry.Execute("tools.search").Should().BeTrue();
        calls.Should().ContainSingle(c => c == nameof(IUiServices.ShowGlobalSearch));
        vm.Registry.SetShortcut("draw.rect", "Ctrl+K");
        vm.Registry.CommandFor("Ctrl+K").Should().Be("draw.rect", "la surcharge utilisateur l'emporte");
    }

    private static string? CommandRegistryNormalize(string? s) => LammeCAD.Application.Commands.CommandRegistry.Normalize(s);

    /// <summary>Doublure qui note les appels (la doublure commune n'implémente pas la recherche) ; valeurs de retour par défaut.</summary>
    public class CountingUi : System.Reflection.DispatchProxy
    {
        public List<string> Calls { get; } = new();

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(targetMethod!.Name);
            var type = targetMethod.ReturnType;
            return type != typeof(void) && type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }

    private sealed class Shutdown(MainViewModel vm) : IDisposable
    {
        public void Dispose() => vm.Shutdown();
    }

    // ---------- géométrie de la barre supérieure ----------

    public static IEnumerable<object[]> Geometry() =>
        from scale in new[] { 1.0, 1.5, 2.0 }
        from font in new[] { 13, 18 }
        from frame in new[] { WindowFrameMode.Native, WindowFrameMode.Custom }
        from language in new[] { "fr", "en" }
        select new object[] { scale, font, frame, language };

    [Theory, MemberData(nameof(Geometry))]
    public void Top_bar_holds_in_two_rows_and_nothing_leaves_a_1366_window(double scale, int font, WindowFrameMode frame, string language)
    {
        using var culture = Text.Use(Text.ForLanguage(language));
        using var rig = new Rig();
        var settings = AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Scale = scale, FontSize = font, WindowFrame = frame } };
        new UiSettings { Appearance = settings, Language = language }.Save(rig.UiDir);
        var vm = rig.Vm();
        var problems = OnSta(() =>
        {
            using var sta = Text.Use(Text.ForLanguage(language));
            var win = ThemeHotSwitchTests.ShowProduction(vm, 1366, 768);
            var found = new List<string>();
            try
            {
                var top = win.TopBar;
                foreach (var domain in NavigationCatalog.Domains)
                {
                    vm.ActiveDomain = domain.Id;
                    ThemeHotSwitchTests.Flush();
                    double row1 = top.Row1.ActualHeight, row2 = top.DomainRow.ActualHeight;
                    if (row1 > 40 * scale + 0.5) found.Add($"{domain.Id} : rangée 1 de {row1} px");
                    if (row2 > 40 * scale + 0.5) found.Add($"{domain.Id} : rangée 2 de {row2} px");
                    foreach (var e in Visuals(top).Where(e => e is ButtonBase or MenuItem or TextBlock))
                    {
                        var r = e.TransformToAncestor(win).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                        if (r.Left < -0.5 || r.Right > win.ActualWidth + 0.5) found.Add($"{domain.Id} : {e.GetType().Name} « {(e as TextBlock)?.Text} » de {r.Left:0} à {r.Right:0}");
                        // aucun libellé tronqué hors nom de projet et champ de recherche
                        if (e is TextBlock { TextTrimming: TextTrimming.None } t && t.ActualWidth + 0.5 < t.DesiredSize.Width - t.Margin.Left - t.Margin.Right) found.Add($"{domain.Id} : texte tronqué « {t.Text} »");
                    }
                    var active = top.DomainButtons.Single(b => (string)b.Tag == domain.Id);
                    if (!active.IsVisible || active.IsChecked != true) found.Add($"{domain.Id} : domaine actif non visible");
                }
                var menus = (MenuItem)win.MainMenu.Items[0];
                if (!win.MainMenu.IsVisible || menus.ActualWidth <= 0) found.Add("bouton Menus invisible");
                if (!top.SearchButton.IsVisible || top.SearchButton.ActualWidth <= 0) found.Add("champ de recherche invisible");
                return found;
            }
            finally { win.Close(); }
        });
        problems.Should().BeEmpty();
    }

    [Fact]
    public void Commands_that_do_not_fit_are_listed_under_more_and_the_row_follows_the_domain()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            var top = win.TopBar;
            vm.ActiveDomain = "project";
            ThemeHotSwitchTests.Flush();
            var ids = vm.DomainCommandIds(NavigationCatalog.Find("project")!);
            top.Groups.SelectMany(g => g.All).Should().BeEquivalentTo(ids, "chaque commande du domaine est dans un groupe");
            top.CommandButtons.Select(b => (string)b.Tag).Should().Equal(top.Groups.SelectMany(g => g.Primary));
            top.CommandButtons.Count.Should().BeInRange(6, 12, "6 à 12 commandes principales par module");
            var visible = top.CommandButtons.Where(b => b.IsVisible).Select(b => (string)b.Tag).ToList();
            visible.Count.Should().BeGreaterThan(0).And.BeLessThan(top.CommandButtons.Count, "le domaine Projet ne tient pas à 1366 px");
            top.More.IsVisible.Should().BeTrue();
            var listed = Tree(top.More).Concat(top.GroupMenus.Where(m => m.IsVisible).SelectMany(Tree)).Select(i => i.Command).ToHashSet();
            ids.Except(visible).Where(id => !listed.Contains(vm.Cmd[id])).Should().BeEmpty("hors place : dans « ▾ » du groupe ou dans « Plus »");
            top.CommandButtons.Single(b => (string)b.Tag == "file.new").IsEnabled.Should().BeTrue();

            vm.ActiveDomain = "terminals";
            ThemeHotSwitchTests.Flush();
            top.Groups.SelectMany(g => g.All).Should().BeEquivalentTo(vm.DomainCommandIds(NavigationCatalog.Find("terminals")!));
            top.Groups.Select(g => g.Key).Should().Equal("strips", "connectors", "lists");
            top.DomainButtons.Single(b => b.IsChecked == true).Tag.Should().Be("terminals");
            top.DomainButtons.Single(b => (string)b.Tag == "wires").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            vm.ActiveDomain.Should().Be("wires");
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Command_buttons_follow_can_execute()
    {
        using var rig = new Rig();
        OnSta(() =>
        {
            var vm = rig.Vm();   // créé sur le fil de l'interface : les vues de collection (folios) y sont liées
            var win = ThemeHotSwitchTests.Show(vm);
            var undo = win.MainToolBar.Items.OfType<Button>().Single(b => b.Command == vm.Cmd["edit.undo"]);
            undo.IsEnabled.Should().BeFalse("rien à annuler");
            vm.Registry.Execute("folio.add");
            CommandManager.InvalidateRequerySuggested();
            ThemeHotSwitchTests.Flush();
            undo.IsEnabled.Should().BeTrue();
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Settings_menu_offers_appearance_shortcuts_and_the_language()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var settings = MenuBuilder.BuildSettingsMenu(vm);
            var commands = Tree(settings).Select(i => i.Command).ToList();
            commands.Should().Contain(vm.Cmd["appearance.open"]).And.Contain(vm.Cmd["env.shortcuts.config"]);
            var languages = Tree(settings).Where(i => i.Command == vm.Cmd["env.language.set"]).ToList();
            languages.Select(i => (string)i.CommandParameter).Should().Equal("fr", "en");
            languages.Should().ContainSingle(i => i.IsChecked);
            var other = languages.Single(i => !i.IsChecked);
            other.Command.Execute(other.CommandParameter);
            vm.UiPrefs.Language.Should().Be((string)other.CommandParameter);
            return 0;
        });
    }

    [Fact]
    public void F10_and_the_menus_button_open_every_menu()
    {
        MainWindow.IsMenuKey(Key.System, Key.F10, ModifierKeys.None).Should().BeTrue();
        MainWindow.IsMenuKey(Key.System, Key.F10, ModifierKeys.Shift).Should().BeFalse("Maj+F10 = menu contextuel");
        MainWindow.IsMenuKey(Key.System, Key.F4, ModifierKeys.Alt).Should().BeFalse();
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            var menus = (MenuItem)win.MainMenu.Items.Cast<object>().Single();
            menus.Header.Should().Be(Text.Get("shell.menus"));
            menus.Items.OfType<MenuItem>().Count().Should().BeGreaterOrEqualTo(16);
            bool opened = false;
            menus.SubmenuOpened += (_, e) => opened |= ReferenceEquals(e.OriginalSource, menus);
            win.TopBar.OpenMenus();
            ThemeHotSwitchTests.Flush();
            opened.Should().BeTrue();
            menus.IsSubmenuOpen = false;
            win.Close();
            return 0;
        });
    }

    // ---------- recherche ----------

    [Fact]
    public void Search_finds_commands_tools_symbols_folios_components_and_checks_and_activates_them()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        var model = new GlobalSearchViewModel(vm);

        model.Query = "> annuler";
        model.Results.Should().NotBeEmpty();
        model.Results.Select(r => r.Hit.Kind).Should().OnlyContain(k => k == SearchKind.Command || k == SearchKind.Tool);

        model.Query = "> retablir";
        var redo = model.Results.Single(r => r.Hit.Target is SearchTarget.Command { Id: "edit.redo" });
        redo.Enabled.Should().BeFalse("visible mais désactivée");
        redo.Detail.Should().Contain(Text.Get("search.unavailable"));
        model.SelectedIndex = model.Results.ToList().IndexOf(redo);
        model.Activate().Should().BeFalse();

        vm.ActiveFolio = vm.Folios[0];
        model = new GlobalSearchViewModel(vm);
        model.Query = "# " + vm.Folios[1].Number;
        model.Results.Should().NotBeEmpty().And.OnlyContain(r => r.Hit.Kind == SearchKind.Folio);
        model.SelectedIndex = model.Results.ToList().FindIndex(r => r.Title == vm.Folios[1].Title);
        model.Activate().Should().BeTrue();
        vm.ActiveFolio.Should().BeSameAs(vm.Folios[1]);

        model.Query = Text.Get("cmd.draw.rect", Text.Current);
        model.Move(0);
        model.Results[0].Hit.Target.Should().Be(new SearchTarget.Command("draw.rect"));
        model.Activate().Should().BeTrue();
        vm.ActiveFolio!.Tool.Id.Should().Be("draw.rect");

        model.Query = "duplicate";
        model.Results.Should().Contain(r => r.Hit.Kind == SearchKind.Check);

        model.Query = "zzzz-introuvable";
        model.Results.Should().BeEmpty();
        model.SelectedIndex.Should().Be(-1);
        model.Activate().Should().BeFalse();
    }

    [Fact]
    public void Search_navigates_to_a_component()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var folio = vm.Folios[0].FolioId;
        vm.Registry.Execute("folio.add");
        var component = new LammeCAD.Domain.Entities.Component { Id = EntityId.New(), Tag = "KM42" };
        var symbol = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = "absent.symbol", Position = new Point2(40, 40), ComponentId = component.Id };
        using (var tx = vm.Doc.Begin("test")) { tx.Add(component); tx.Add(symbol); tx.Commit(); }
        var model = new GlobalSearchViewModel(vm);
        model.Query = "@ km42";
        model.Results.Should().ContainSingle().Which.Title.Should().Be("KM42");
        model.Activate().Should().BeTrue();
        vm.ActiveFolio!.FolioId.Should().Be(folio);
        vm.ActiveFolio.Selection.Ids.Should().Equal(symbol.Id);
    }

    [Fact]
    public void Search_popup_moves_with_the_arrows_activates_with_enter_and_returns_the_focus_with_escape()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            var popup = new GlobalSearchPopup(vm, win);
            popup.IsOpen = true;
            ThemeHotSwitchTests.Flush();
            popup.QueryBox.Text = "> " + Text.Get("cmd.draw.rect", Text.Current);
            popup.List.Items.Count.Should().BeGreaterThan(0);
            popup.List.SelectedIndex.Should().Be(0);
            popup.QueryBox.Text = "> zoom";
            popup.HandleKey(Key.Down).Should().BeTrue();
            popup.List.SelectedIndex.Should().Be(1);
            popup.HandleKey(Key.Up);
            popup.List.SelectedIndex.Should().Be(0);
            popup.HandleKey(Key.A).Should().BeFalse("saisie libre");
            popup.QueryBox.Text = "> " + Text.Get("cmd.draw.rect", Text.Current);
            popup.HandleKey(Key.Enter);
            ThemeHotSwitchTests.Flush();
            popup.IsOpen.Should().BeFalse();
            vm.ActiveFolio!.Tool.Id.Should().Be("draw.rect");

            popup = new GlobalSearchPopup(vm, win) { IsOpen = true };
            ThemeHotSwitchTests.Flush();
            ThemeAudit.FindStaleBrushes(popup.Child, vm.Tokens).Should().BeEmpty();
            popup.HandleKey(Key.Escape).Should().BeTrue();
            popup.IsOpen.Should().BeFalse();
            GlobalSearchPopup.FindCanvas(win, vm.ActiveFolio).Should().NotBeNull("le focus revient à ce canevas");
            win.Close();
            return 0;
        });
        UiFactories.GlobalSearch.Should().NotBeNull();
    }

    // ---------- barre d'état ----------

    [Fact]
    public void Status_shows_position_zoom_scale_grid_snap_layer_tool_and_selection()
    {
        using var french = Text.Use(Text.French);
        using var rig = new Rig();
        var vm = rig.Vm();
        var status = vm.StatusBarState;
        var folio = vm.ActiveFolio!;
        status.CursorText.Should().Contain("—");
        status.SetCursor(folio, new Point2(12.345, 7));
        status.CursorText.Should().Be("X 12.35  Y 7.00 mm");
        status.ScaleText.Should().Be("Échelle —");
        status.GridStepText.Should().Be("Pas 5 mm");
        status.GridText.Should().Be("Grille : affichée");
        status.SnapText.Should().Be("Accrochage : actif");
        status.LayerText.Should().Be("Calque : 0");
        status.ZoomText.Should().StartWith("Zoom ").And.EndWith("%");

        var changed = new List<string?>();
        status.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.Registry.Execute("view.grid.toggle");
        status.GridText.Should().Be("Grille : masquée");
        vm.Registry.Execute("view.snap.toggle");
        status.SnapText.Should().Be("Accrochage : inactif");
        changed.Should().NotBeEmpty();
        vm.Registry.Execute("view.grid.toggle");
        vm.Registry.Execute("view.snap.toggle");

        changed.Clear();
        folio.Camera.ZoomAt(0, 0, 2);
        changed.Should().Contain(nameof(StatusViewModel.ZoomText));
        vm.Registry.Execute("draw.rect");
        changed.Should().Contain(nameof(StatusViewModel.ToolText));
        status.ToolText.Should().Contain(folio.ToolName);

        using (var tx = vm.Doc.Begin("vue"))
        {
            var enclosure = new Enclosure { Id = EntityId.New(), Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750 };
            tx.Add(enclosure);
            tx.Add(new LayoutView { Id = EntityId.New(), FolioId = folio.FolioId, EnclosureId = enclosure.Id, ScaleDenominator = 5 });
            tx.Commit();
        }
        status.ScaleText.Should().Be("Échelle 1:5");
    }

    [Fact]
    public void Status_bar_buttons_toggle_grid_and_snap_and_the_path_is_what_gets_truncated()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            var status = win.Status;
            status.GridToggle.Command.Should().BeSameAs(vm.Cmd["view.grid.toggle"]);
            status.SnapToggle.Command.Should().BeSameAs(vm.Cmd["view.snap.toggle"]);
            status.StatusPath.TextTrimming.Should().Be(TextTrimming.CharacterEllipsis);
            foreach (var e in Visuals(status).OfType<TextBlock>())
            {
                var r = e.TransformToAncestor(win).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                r.Right.Should().BeLessOrEqualTo(win.ActualWidth + 0.5, e.Text);
            }
            status.MainStatusBar.ActualHeight.Should().BeLessOrEqualTo(40, "une seule ligne à l'échelle 1");
            var canvas = GlobalSearchPopup.FindCanvas(win, vm.ActiveFolio)!;
            var folio = vm.ActiveFolio!;
            StatusPanel.WorldAt(folio, new Point(10, 20), 1.5).Should().Be(folio.Camera.ViewToWorld(15, 30));
            canvas.Should().NotBeNull();
            win.Close();
            return 0;
        });
    }
}
