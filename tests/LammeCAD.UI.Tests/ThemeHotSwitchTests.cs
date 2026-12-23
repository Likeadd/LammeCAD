using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>
/// Non-régression de la bascule à chaud (spec 17 § 7, ADR-0020) : jetons <c>Volt.*</c> d'application lus par DynamicResource, aucune valeur locale.
/// R1 propriétés (audit) sur toutes les transitions avec popups, panneaux flottants/masqués, fenêtres non modales ; R2 fenêtre créée dans un autre thème ;
/// R3 bascule déclenchée par Windows ; R4 pixels (menu, barres, statut, Calques, popups, ComboBox) ; R5 50 bascules.
/// </summary>
[Collection("MainWindow")]
public class ThemeHotSwitchTests
{
    private static readonly (ThemeMode Mode, string Id)[] Modes =
    {
        (ThemeMode.Light, "light"), (ThemeMode.Dark, "dark"), (ThemeMode.Monochrome, "mono"), (ThemeMode.HighContrast, "high-contrast"),
    };

    public static IEnumerable<object[]> Transitions() =>
        from a in Modes from b in Modes where a.Mode != b.Mode select new object[] { a.Mode, b.Mode };

    internal static T OnSta<T>(Func<T> f)
    {
        return StaHost.Run(f);
    }

    internal static void Flush()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    internal static MainWindow Show(MainViewModel vm, double width = 1366, double height = 768)
    {
        var win = new MainWindow(vm, null)
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = width, Height = height,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0,
        };
        win.Show();
        Flush();
        return win;
    }

    /// <summary>Fenêtre dans la configuration de PRODUCTION (WindowStyle et ResizeMode par défaut), pour les tests de géométrie du cadre (revue L6-d/L6-e, M5).</summary>
    internal static MainWindow ShowProduction(MainViewModel vm, double width = 1366, double height = 768)
    {
        var win = new MainWindow(vm, null)
        {
            Width = width, Height = height, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0,
        };
        win.Show();
        Flush();
        return win;
    }

    internal static string Summary(IEnumerable<StaleBrush> stale) =>
        string.Join("\n", stale.GroupBy(s => s.ToString()).Select(g => $"{g.Key} x{g.Count()}").Take(25));

    private static string IdOf(ThemeMode m) => Modes.First(x => x.Mode == m).Id;

    internal static void SetMode(MainViewModel vm, ThemeMode mode)
    {
        vm.Registry.Execute("appearance.interface.set", IdOf(mode)).Should().BeTrue();
        Flush();
    }

    private static MenuItem? FirstSubmenu(ItemsControl parent) => parent.Items.OfType<MenuItem>().FirstOrDefault(m => m.HasItems && m.IsEnabled);

    /// <summary>Ouvre tout ce qui vit dans un HWND séparé ou être créé tardivement (H1, H2, H3) et renvoie les racines à auditer en plus de la fenêtre.</summary>
    private static List<DependencyObject> OpenEverything(MainWindow win, MainViewModel vm, bool nonModal = true)
    {
        var roots = new List<DependencyObject> { win };
        // sous-menu et sous-sous-menu
        var file = win.MainMenu.Items.OfType<MenuItem>().First(m => m.HasItems);
        file.IsSubmenuOpen = true;
        Flush();
        if (FirstSubmenu(file) is { } nested) { nested.IsSubmenuOpen = true; Flush(); }
        // menu contextuel
        var cm = new ContextMenu();
        cm.Items.Add(new MenuItem { Header = "Menu contextuel" });
        cm.Items.Add(new Separator());
        cm.Items.Add(new MenuItem { Header = "Autre", IsCheckable = true, IsChecked = true });
        win.TopBar.ContextMenu = cm;
        cm.PlacementTarget = win.TopBar; cm.IsOpen = true;
        Flush();
        // infobulle
        var button = win.MainToolBar.Items.OfType<Button>().First();
        var tip = new ToolTip { Content = "Info-bulle", PlacementTarget = button };
        button.ToolTip = tip; tip.IsOpen = true;
        Flush();
        // paramètres (apparence, raccourcis, langue) puis « Plus » de la rangée des domaines
        ((MenuItem)win.TopBar.SettingsMenu.Items[0]).IsSubmenuOpen = true;
        Flush();
        vm.ActiveDomain = "project";
        Flush();
        win.TopBar.More.IsSubmenuOpen = true;
        Flush();
        // panneaux AvalonDock : flottant (Calques) et masqué automatiquement (Historique)
        win.LayersPane.IsActive = true;
        Flush();
        if (win.LayersPane.CanFloat) { win.LayersPane.Float(); Flush(); }
        if (win.HistoryPane.CanAutoHide) { win.HistoryPane.ToggleAutoHide(); Flush(); }
        foreach (Window w in System.Windows.Application.Current.Windows) if (!ReferenceEquals(w, win)) roots.Add(w);
        return roots;
    }

    private static void CloseOthers(MainWindow win)
    {
        foreach (var w in System.Windows.Application.Current.Windows.OfType<Window>().Where(w => !ReferenceEquals(w, win)).ToList()) w.Close();
    }

    // ---------- R1 : propriétés, matrice de transitions ----------

    [Theory, MemberData(nameof(Transitions))]
    public void R1_no_stale_brush_after_a_hot_switch_including_popups_floating_panes_and_modeless_windows(ThemeMode from, ThemeMode to)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        SetMode(vm, from);
        OnSta(() =>
        {
            var win = Show(vm);
            var modeless = new RevisionWindow(vm) { Owner = win, ShowInTaskbar = false, ShowActivated = false };
            modeless.Show();
            var import = new ImportWindow(vm, null) { Owner = win, ShowInTaskbar = false, ShowActivated = false };
            import.Show();
            Flush();
            OpenEverything(win, vm);
            SetMode(vm, to);
            Flush();
            vm.ActiveThemeMode.Should().Be(to);
            var roots = OpenEverything(win, vm);
            roots.Should().Contain(modeless).And.Contain(import);
            var stale = ThemeAudit.FindStaleBrushes(roots, vm.Tokens);
            stale.Should().BeEmpty(Summary(stale));
            CloseOthers(win);
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void R1_no_stale_brush_in_a_freshly_built_window_for_every_mode()
    {
        using var rig = new Rig();
        foreach (var (mode, _) in Modes)
        {
            var vm = rig.Vm();
            SetMode(vm, mode);
            OnSta(() =>
            {
                var win = Show(vm);
                win.LayersPane.IsActive = true; win.PropsPane.IsActive = true; win.ResultsPane.IsActive = true;
                Flush();
                var stale = ThemeAudit.FindStaleBrushes(new DependencyObject[] { win }, vm.Tokens);
                stale.Should().BeEmpty($"{mode} : " + Summary(stale));
                win.Close();
                return 0;
            });
        }
    }

    [Fact]
    public void Audit_flags_a_local_brush_and_a_foreign_colour()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = Show(vm);
            win.MainStatusBar.Background = Brushes.HotPink;
            var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
            stale.Should().Contain(s => s.Element.StartsWith("StatusBar") && s.Reason == "valeur locale");
            win.MainStatusBar.ClearValue(Control.BackgroundProperty);
            ThemeAudit.FindStaleBrushes(win, vm.Tokens).Should().BeEmpty();
            win.Close();
            return 0;
        });
    }

    /// <summary>Les éléments d'arbre ne sont audités que s'ils sont réalisés : bibliothèque remplie et dépliée (gabarit TreeViewItem et son chevron).</summary>
    [Fact]
    public void R1_realized_tree_items_and_their_expanders_use_only_tokens()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Library.Categories.Add(new CategoryNode
        {
            Name = "Catégorie", IsExpanded = true,
            Items = new System.Collections.ObjectModel.ObservableCollection<SymbolNode> { new() { Key = "k", Display = "Symbole" } },
        });
        OnSta(() =>
        {
            var win = Show(vm);
            foreach (var (mode, _) in Modes)
            {
                SetMode(vm, mode);
                var category = (TreeViewItem)win.LibTree.ItemContainerGenerator.ContainerFromIndex(0);
                category.Should().NotBeNull();
                FindDescendant<ToggleButton>(category, b => b.Name == "Expander")!.IsLoaded.Should().BeTrue("chevron réalisé, donc audité");
                var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
                stale.Should().BeEmpty($"{mode} : " + Summary(stale));
            }
            win.Close();
            return 0;
        });
    }

    // ---------- R2 : fenêtre créée dans un autre thème (H5) ----------

    [Theory]
    [InlineData(ThemeMode.Dark, ThemeMode.Light)]
    [InlineData(ThemeMode.HighContrast, ThemeMode.Monochrome)]
    public void R2_window_created_in_one_theme_then_switched_has_no_stale_brush(ThemeMode created, ThemeMode then)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        SetMode(vm, created);
        OnSta(() =>
        {
            var win = Show(vm);
            win.LayersPane.IsActive = true; Flush();
            ThemeAudit.FindStaleBrushes(win, vm.Tokens).Should().BeEmpty("créée en " + created);
            SetMode(vm, then);
            var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
            stale.Should().BeEmpty(Summary(stale));
            ((SolidColorBrush)win.MainMenu.Background).Color.Should().Be(((SolidColorBrush)System.Windows.Application.Current.Resources["Volt.Surface"]).Color);
            win.Close();
            return 0;
        });
    }

    // ---------- R3 : bascule déclenchée par Windows (H6) ----------

    [Fact]
    public void R3_system_mode_follows_windows_without_any_command_and_unsubscribes_on_close()
    {
        using var rig = new Rig();
        var system = new SystemThemeInfo(false, false);
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = new FakeUi(), AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero,
            Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"), SystemTheme = () => system,
        });
        try
        {
            vm.Registry.Execute("appearance.interface.set", "system").Should().BeTrue();
            var before = SystemThemeWatcher.SubscriberCount;
            OnSta(() =>
            {
                var win = Show(vm);
                win.ThemeWatcher.Should().NotBeNull("mode système : écoute de Windows");
                SystemThemeWatcher.SubscriberCount.Should().Be(before + 1);
                vm.ActiveThemeMode.Should().Be(ThemeMode.Light);
                var light = ((SolidColorBrush)win.MainMenu.Background).Color;

                system = new SystemThemeInfo(false, true);   // Windows passe en sombre
                win.ThemeWatcher!.Notify();
                Flush();
                vm.ActiveThemeMode.Should().Be(ThemeMode.Dark);
                ((SolidColorBrush)win.MainMenu.Background).Color.Should().NotBe(light);
                ThemeAudit.FindStaleBrushes(win, vm.Tokens).Should().BeEmpty();

                system = new SystemThemeInfo(true, true);    // contraste élevé
                win.ThemeWatcher!.Notify();
                Flush();
                vm.ActiveThemeMode.Should().Be(ThemeMode.HighContrast);

                vm.Registry.Execute("appearance.interface.set", "dark");   // un choix explicite arrête l'écoute
                Flush();
                win.ThemeWatcher.Should().BeNull();
                SystemThemeWatcher.SubscriberCount.Should().Be(before);
                vm.Registry.Execute("appearance.interface.set", "system");
                Flush();
                win.ThemeWatcher.Should().NotBeNull();
                win.Close();
                return 0;
            });
            SystemThemeWatcher.SubscriberCount.Should().Be(before, "désabonnement à la fermeture");
        }
        finally { vm.Shutdown(); }
    }

    // ---------- R5 : 50 bascules ----------

    [Fact]
    public void R5_fifty_switches_keep_dictionaries_subscribers_and_memory_stable()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = Show(vm);
            var app = System.Windows.Application.Current;
            var dictionaries = app.Resources.MergedDictionaries.Count;
            var watchers = SystemThemeWatcher.SubscriberCount;
            var applied = ChromeResources.ApplyCount;
            long Memory() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); }
            for (int i = 0; i < 10; i++) SetMode(vm, i % 2 == 0 ? ThemeMode.Light : ThemeMode.Monochrome);   // échauffement (gabarits, caches)
            var baseline = Memory();
            // 50 bascules sans changement de thème AvalonDock (clair <-> noir et blanc) : mémoire stable à +/- 10 %
            for (int i = 0; i < 50; i++)
            {
                SetMode(vm, i % 2 == 0 ? ThemeMode.Monochrome : ThemeMode.Light);
                app.Resources.MergedDictionaries.Count.Should().Be(dictionaries, $"bascule {i}");
            }
            Memory().Should().BeLessThan((long)(baseline * 1.10) + 1_000_000, "pas de fuite de pinceaux (+/- 10 %)");
            // 50 bascules sur les quatre modes : dictionnaires et abonnés constants ; le thème AvalonDock à jetons (L6-e) n'est affecté qu'une fois, donc plus aucune
            // fuite de ~290 Ko par changement de Dock.Theme : écart STRICT de 10 % comme pour le reste de l'interface
            baseline = Memory();
            for (int i = 0; i < 50; i++)
            {
                SetMode(vm, Modes[(i + 1) % 4].Mode);
                app.Resources.MergedDictionaries.Count.Should().Be(dictionaries, $"bascule {i}");
            }
            ChromeResources.ApplyCount.Should().BeGreaterOrEqualTo(applied + 100);
            SystemThemeWatcher.SubscriberCount.Should().Be(watchers);
            Memory().Should().BeLessThan((long)(baseline * 1.10) + 1_000_000, "écart strict de 10 % avec le thème AvalonDock par jetons (plus de croissance par changement de thème)");
            win.Dock.Theme.Should().BeSameAs(VoltDockTheme.Instance);
            var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
            stale.Should().BeEmpty(Summary(stale));
            win.Close();
            return 0;
        });
    }

    // ---------- échelle et police : aucun texte de menu tronqué ----------

    [Fact]
    public void Scale_2_and_font_18_never_truncate_menu_headers()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var win = Show(vm, 1920, 1080);
            var scaled = AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Scale = 2.0, FontSize = 18 } };
            ChromeResources.Apply(AppearanceComposer.Tokens(scaled, ThemeMode.Light));
            Flush();
            win.UpdateLayout();
            var menus = (MenuItem)win.MainMenu.Items[0];
            menus.IsSubmenuOpen = true;
            Flush();
            foreach (var item in new[] { menus }.Concat(menus.Items.OfType<MenuItem>()))
            {
                if (!item.IsLoaded) { item.ApplyTemplate(); item.Measure(new Size(2000, 2000)); item.Arrange(new Rect(item.DesiredSize)); item.UpdateLayout(); }   // sous-menu non affiché par Windows
                var header = FindDescendant<ContentPresenter>(item, c => Equals(c.Content, item.Header))!;
                header.Should().NotBeNull($"en-tête du menu {item.Header}");
                var text = new FormattedText(MenuBuilder.PlainName((string)item.Header), System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(item.FontFamily, item.FontStyle, item.FontWeight, item.FontStretch), item.FontSize, Brushes.Black, 1.0);
                item.FontSize.Should().BeApproximately(36, 1e-9);
                header.ActualWidth.Should().BeGreaterOrEqualTo(text.WidthIncludingTrailingWhitespace - 2, $"menu {item.Header}");
                header.ActualHeight.Should().BeGreaterOrEqualTo(text.Height - 1);
            }
            ChromeResources.Apply(vm.Tokens);
            win.Close();
            return 0;
        });
    }

    private static T? FindDescendant<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && match(t)) return t;
            if (FindDescendant(c, match) is { } r) return r;
        }
        return null;
    }

    // ---------- R4 : pixels (isolés, sans fenêtre) ----------

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>
    /// Part des pixels d'une zone qui ont exactement la couleur du jeton de fond (± 1 par canal ; un pixel transparent ne compte pas).
    /// Une moyenne de luminance est faussée par le texte, les icônes et les marges transparentes ; cette part ne l'est pas et s'effondre
    /// dès qu'un contrôle, ou un morceau de contrôle, garde une autre couleur de fond.
    /// </summary>
    private static double TokenShare(byte[] px, int w, int h, Rect r, RgbColor t)
    {
        int hit = 0, n = 0;
        for (int y = (int)r.Top; y < r.Bottom && y < h; y++)
            for (int x = (int)r.Left; x < r.Right && x < w; x++)
            {
                int o = (y * w + x) * 4; n++;
                if (px[o + 3] == 255 && Math.Abs(px[o + 2] - t.R) <= 1 && Math.Abs(px[o + 1] - t.G) <= 1 && Math.Abs(px[o] - t.B) <= 1) hit++;
            }
        n.Should().BeGreaterThan(0);
        return (double)hit / n;
    }

    /// <summary>Pixels d'un élément rendu hors fenêtre (mesuré/arrangé).</summary>
    private static (byte[] Pixels, int Width, int Height) RenderIsolated(FrameworkElement e, ResourceDictionary tokens, double w, double h)
    {
        var host = new Border { Width = w, Height = h, Child = e };
        host.Resources.MergedDictionaries.Add(tokens);
        host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var px = new byte[(int)w * (int)h * 4];
        bmp.CopyPixels(px, (int)w * 4, 0);
        return (px, (int)w, (int)h);
    }

    [ScreenTheory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void R4_isolated_chrome_controls_render_with_the_token_colours(ThemeMode mode)
    {
        var tokens = AppearanceComposer.Tokens(AppearanceSettings.Default, mode);
        var results = OnSta(() =>
        {
            var dict = ChromeResources.Build(tokens);
            var controls = new ResourceDictionary { Source = new Uri("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute) };
            var list = new List<(string Name, double Share, double Minimum)>();
            ResourceDictionary Both() { var d = new ResourceDictionary(); d.MergedDictionaries.Add(dict); d.MergedDictionaries.Add(controls); return d; }
            var menu = new Menu(); menu.Items.Add(new MenuItem { Header = "Fichier" });
            var bar = new ToolBar(); bar.Items.Add(new Button { Content = "x" });
            var status = new StatusBar(); status.Items.Add(new StatusBarItem { Content = "Prêt" });
            var listView = new ListView(); listView.Items.Add("ligne");
            var submenu = new MenuItem { Header = "Ouvrir", IsSubmenuOpen = false };
            submenu.Items.Add(new MenuItem { Header = "Récent" });
            var tab = new TabControl(); tab.Items.Add(new TabItem { Header = "Propriétés", Content = new TextBlock { Text = "x" } });
            // seuils sous la part mesurée sur écran (menu, barres 0,97 à 0,99 ; liste 0,94 ; onglets 0,79 : la bande de pastilles, volontairement
            // transparente, a une hauteur fixe ; le contenu doit être assez haut pour dominer)
            foreach (var (name, el, bg, minimum, height) in new (string, FrameworkElement, RgbColor, double, double)[]
            {
                ("menu", menu, tokens.Surface, 0.95, 60), ("toolbar", bar, tokens.Surface, 0.95, 60), ("status", status, tokens.Surface, 0.95, 60),
                ("calques", listView, tokens.Field, 0.90, 60), ("onglets", tab, tokens.Bg, 0.70, 200),
            })
            {
                var r = RenderIsolated(el, Both(), 220, height);
                list.Add((name, TokenShare(r.Pixels, r.Width, r.Height, new Rect(0, 0, r.Width, r.Height), bg), minimum));
            }
            return list;
        });
        foreach (var (name, share, minimum) in results)
            share.Should().BeGreaterThan(minimum, $"{name} en {mode} : fond au jeton");
    }

    // ---------- R4 : pixels de la fenêtre complète et de chaque popup (session interactive) ----------

    private static byte[] Render(FrameworkElement root, out int w, out int h)
    {
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        w = bmp.PixelWidth; h = bmp.PixelHeight;
        var stride = w * 4;
        var px = new byte[stride * h];
        bmp.CopyPixels(px, stride, 0);
        return px;
    }

    [ScreenTheory]
    [InlineData(ThemeMode.Light, ThemeMode.Dark)] [InlineData(ThemeMode.Dark, ThemeMode.Light)]
    [InlineData(ThemeMode.Light, ThemeMode.HighContrast)] [InlineData(ThemeMode.Monochrome, ThemeMode.Dark)]
    public void R4_after_a_hot_switch_menu_toolbars_status_layers_and_popups_render_the_new_tokens(ThemeMode from, ThemeMode to)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        SetMode(vm, from);
        OnSta(() =>
        {
            var win = Show(vm);
            win.LayersPane.IsActive = true; Flush();
            var root = (FrameworkElement)win.Content;
            var file = win.MainMenu.Items.OfType<MenuItem>().First(m => m.HasItems);
            file.IsSubmenuOpen = true;
            Flush();
            var old = vm.Tokens.Surface;
            SetMode(vm, to);
            root.UpdateLayout();
            var px = Render(root, out var w, out var h);
            var t = vm.Tokens;
            Rect Area(FrameworkElement el) => el.TransformToAncestor(root).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            // seuils sous la part mesurée sur écran (marge pour une entrée survolée par le pointeur réel) : menu 0,77 (une seule entrée « Menus », ouverte : fond de surbrillance) ; barre de fichiers 0,73 (liste de langue) ; statut 0,79 (une seule ligne, remplie de texte) ; Calques 0,80
            foreach (var (name, el, bg, minimum) in new (string, FrameworkElement, RgbColor, double)[]
            {
                ("menu", win.MainMenu, t.Highlight, 0.70), ("toolbar", win.MainToolBar, t.Surface, 0.70),
                ("statut", win.MainStatusBar, t.Surface, 0.70), ("calques", win.LayersList, t.Field, 0.75),
            })
                TokenShare(px, w, h, Area(el), bg).Should().BeGreaterThan(minimum, $"{name} {from}->{to}");
            // popup du menu : contenu du popup rendu hors HWND
            var popup = FindDescendant<Popup>(file, p => p.Name == "PART_Popup")!;
            // pas d'exigence sur popup.IsOpen : Windows referme un menu dont la fenêtre n'est pas au premier plan ; le contenu, réalisé à l'ouverture, est rendu hors HWND
            var child = (FrameworkElement)popup.Child;
            child.Measure(new Size(400, 400)); child.Arrange(new Rect(child.DesiredSize));
            var ppx = Render(child, out var pw, out var ph);
            TokenShare(ppx, pw, ph, new Rect(0, 0, pw, ph), t.Surface).Should().BeGreaterThan(0.80, "sous-menu : 0,94 mesuré, 0,88 avec une entrée sous le pointeur");
            TokenShare(ppx, pw, ph, new Rect(0, 0, pw, ph), t.Surface).Should().BeLessThan(0.99, "les entrées du sous-menu sont bien dessinées");
            // témoin négatif : une barre restée dans l'ancien thème doit être détectée par le même critère
            win.MainToolBar.Background = new SolidColorBrush(Color.FromRgb(old.R, old.G, old.B));
            root.UpdateLayout();
            var stuck = Render(root, out var sw, out var sh);
            TokenShare(stuck, sw, sh, Area(win.MainToolBar), t.Surface).Should().BeLessThan(0.50, "une barre restée à l'ancienne couleur est rejetée");
            win.Close();
            return 0;
        });
    }

    // ---------- audit par RÔLE (sans écran) : ressource effective de l'élément = jeton attendu, et change de luminance entre thèmes ----------

    private static RgbColor? Effective(Brush? b) => b is SolidColorBrush s ? new RgbColor(s.Color.R, s.Color.G, s.Color.B) : null;

    private static double Lum(RgbColor c) => Luma(Color.FromRgb(c.R, c.G, c.B));

    [Theory]
    [InlineData(ThemeMode.Light, ThemeMode.Monochrome)] [InlineData(ThemeMode.Light, ThemeMode.Dark)] [InlineData(ThemeMode.Dark, ThemeMode.Light)]
    [InlineData(ThemeMode.Monochrome, ThemeMode.Dark)] [InlineData(ThemeMode.Dark, ThemeMode.HighContrast)]
    public void Role_audit_menu_toolbars_status_and_layers_take_their_token_and_change_luminance(ThemeMode from, ThemeMode to)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        SetMode(vm, from);
        OnSta(() =>
        {
            var win = Show(vm);
            RgbColor?[] Roles(InterfaceTokens t) => new[]
            {
                Effective(win.MainMenu.Background), Effective(win.MainToolBar.Background),
                Effective(win.MainStatusBar.Background), Effective(win.LayersList.Background),
            };
            var before = Roles(vm.Tokens); var tf = vm.Tokens;
            SetMode(vm, to);
            var tt = vm.Tokens;
            var after = Roles(tt);
            var expected = new[] { tt.Surface, tt.Surface, tt.Surface, tt.Field };
            var names = new[] { "menu", "barre", "statut", "calques" };
            for (int i = 0; i < names.Length; i++)
            {
                after[i].Should().Be(expected[i], $"{names[i]} {from}->{to}");
                var oldToken = new[] { tf.Surface, tf.Surface, tf.Surface, tf.Field }[i];
                before[i].Should().Be(oldToken, $"{names[i]} avant {from}");
                if (Lum(oldToken) != Lum(expected[i])) Lum(after[i]!.Value).Should().NotBe(Lum(before[i]!.Value), $"{names[i]} doit changer de luminance {from}->{to}");
            }
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void M3_audit_whitelist_no_longer_hides_signal_row_colours_and_tokens_exist()
    {
        ThemeAudit.SignalColors.Should().NotContain(new[] { "#FFD9D9", "#FFE099", "#FFF0C8", "#FFC8C8" });
        ChromeResources.BrushKeys.Should().Contain(new[] { "Volt.ErrorBg", "Volt.ErrorText", "Volt.WarningBg", "Volt.WarningText", "Volt.Highlight", "Volt.HoverFill" });
    }

    [Theory]
    [InlineData(typeof(Button))] [InlineData(typeof(CheckBox))] [InlineData(typeof(ListBoxItem))] [InlineData(typeof(TabItem))] [InlineData(typeof(TreeViewItem))] [InlineData(typeof(ToggleButton))]
    public void Focus_is_visible_on_every_focusable_control_style(Type type)
    {
        OnSta(() =>
        {
            var d = new ResourceDictionary { Source = new Uri("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute) };
            d.Contains("Volt.FocusVisual").Should().BeTrue();
            var style = (Style)d[type];
            var has = type == typeof(Button) || style.Setters.OfType<Setter>().Any(x => x.Property == FrameworkElement.FocusVisualStyleProperty);
            has.Should().BeTrue(type.Name);
            return 0;
        });
    }
}
