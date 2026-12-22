using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shape = System.Windows.Shapes.Shape;
using System.Windows.Threading;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>
/// P16/L6-d : la fenêtre « Apparence » construite en code (propriétés, audit des pinceaux, noms d'automatisation, ordre de tabulation, fermeture) et son aperçu Skia.
/// Les planches de la fenêtre (<see cref="ScreenTheoryAttribute"/>) ne s'exécutent que dans une session avec écran ; sinon elles sont ignorées, jamais simulées.
/// </summary>
[Collection("MainWindow")]
public class AppearanceWindowShotsTests
{
    private static readonly string[] Fonts = { "Segoe UI", "Consolas", "Arial" };

    private static T OnSta<T>(Func<T> f) => StaHost.Run(f);

    private static void Flush()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Fenêtre « Apparence » affichée (Show) avec les jetons de la fenêtre principale appliqués à chaque changement, comme MainWindow.ApplyTheme.</summary>
    private sealed class Session : IDisposable
    {
        public Rig Rig = new();
        public MainViewModel Vm;
        public AppearanceViewModel Dlg;
        public AppearanceWindow Win;
        private readonly Action _apply;

        public Session(ThemeMode mode = ThemeMode.Light)
        {
            Vm = Rig.Vm();
            Vm.Registry.Execute("appearance.interface.set", mode switch { ThemeMode.Dark => "dark", ThemeMode.Monochrome => "mono", ThemeMode.HighContrast => "high-contrast", _ => "light" });
            _apply = () => ChromeResources.Apply(Vm.Tokens);
            Vm.ThemeChanged += _apply;
            _apply();
            Dlg = new AppearanceViewModel(Vm, Fonts);
            Win = new AppearanceWindow(Dlg) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            Win.Show();
            Flush();
        }

        public void Dispose()
        {
            Vm.ThemeChanged -= _apply;
            if (Win.IsLoaded) Win.Close();
            Rig.Dispose();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static void SelectTab(AppearanceWindow win, int index)
    {
        Descendants(win).OfType<TabControl>().Single().SelectedIndex = index;
        Flush();
    }

    private static T Find<T>(AppearanceWindow win, string name) where T : DependencyObject =>
        Descendants(win).OfType<T>().First(c => AutomationProperties.GetName(c) == name);

    // ---------- construction ----------

    [Fact]
    public void Window_has_three_tabs_a_preview_and_the_footer_buttons()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var tabs = Descendants(s.Win).OfType<TabControl>().Single();
            tabs.Items.Cast<TabItem>().Select(t => (string)t.Header).Should().Equal(Text.Get("appearance.tab.interface"), Text.Get("appearance.tab.folio"), Text.Get("appearance.tab.themes"));
            s.Win.Title.Should().Be(Text.Get("appearance.title"));
            Descendants(s.Win).OfType<Button>().Select(b => b.Content).OfType<string>().Should().Contain(new[] { Text.Get("dialog.verb.apply"), Text.Get("dialogs.009"), Text.Get("appearance.reset.button") });
            Descendants(s.Win).Any(d => d.GetType().Name == "FolioSampleCanvas").Should().BeTrue("folio d'aperçu Skia");
            Descendants(s.Win).OfType<Button>().Count(b => b.Content is Shape).Should().Be(8, "huit pastilles d'accent");
            return 0;
        });
    }

    [Fact]
    public void Every_interactive_control_has_an_automation_name()
    {
        OnSta(() =>
        {
            using var s = new Session();
            for (int i = 0; i < 3; i++)
            {
                SelectTab(s.Win, i);
                var unnamed = Descendants(s.Win)
                    .Where(d => d is Button or ComboBox or TextBox or ListBox or CheckBox or TabItem or TabControl)
                    .Where(d => d is not (ListBoxItem or ComboBoxItem))
                    .Where(d => AutomationProperties.GetName(d).Length == 0 && d is not Button { Content: string })
                    .Select(d => d.GetType().Name).ToList();
                unnamed.Should().BeEmpty($"onglet {i}");
            }
            return 0;
        });
    }

    [Fact]
    public void Tab_order_follows_the_visual_order_without_explicit_tab_indices()
    {
        OnSta(() =>
        {
            using var s = new Session();
            s.Win.Measure(new Size(900, 680)); s.Win.Arrange(new Rect(0, 0, 900, 680)); s.Win.UpdateLayout();
            foreach (var c in Descendants(s.Win).OfType<Control>())
                KeyboardNavigation.GetTabIndex(c).Should().Be(int.MaxValue, c.GetType().Name + " : ordre = ordre de création");
            for (int i = 0; i < 3; i++)
            {
                SelectTab(s.Win, i);
                var stops = Descendants(s.Win).OfType<Control>().Where(c => c.IsVisible && c.IsTabStop && c.Focusable && c is not (TabItem or ListBoxItem or ComboBoxItem or ScrollViewer)).ToList();
                var ys = stops.Select(c => c.TransformToAncestor(s.Win).Transform(new Point(0, 0)).Y).ToList();
                for (int k = 1; k < ys.Count; k++) ys[k].Should().BeGreaterOrEqualTo(ys[k - 1] - 8, $"onglet {i}, contrôle {k} ({stops[k].GetType().Name})");
            }
            // pied après le contenu : le bouton OK est sous les onglets
            var ok = s.Win.OkButton.TransformToAncestor(s.Win).Transform(new Point(0, 0)).Y;
            ok.Should().BeGreaterThan(Descendants(s.Win).OfType<TabControl>().Single().TransformToAncestor(s.Win).Transform(new Point(0, 0)).Y);
            return 0;
        });
    }

    // ---------- aperçu en direct : fenêtre ⇄ modèle ----------

    [Fact]
    public void Controls_drive_the_preview_and_the_model_updates_the_controls()
    {
        OnSta(() =>
        {
            using var s = new Session();
            Find<ComboBox>(s.Win, Text.Get("appearance.mode")).SelectedIndex = 1;      // Sombre
            s.Vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            ChromeResources.Current!.Mode.Should().Be(ThemeMode.Dark, "jetons rappliqués à chaud");
            Find<Slider>(s.Win, Text.Get("appearance.scale")).Value = 1.3;
            s.Vm.Appearance.Interface.Scale.Should().BeApproximately(1.3, 1e-9);
            Find<Slider>(s.Win, Text.Get("appearance.size")).Value = 14;
            s.Vm.Appearance.Interface.FontSize.Should().Be(14);
            Find<Slider>(s.Win, Text.Get("appearance.corners")).Value = 4;
            s.Vm.Appearance.Interface.CornerRadius.Should().Be(4);
            Find<ComboBox>(s.Win, Text.Get("appearance.density")).SelectedIndex = 0;
            s.Vm.Appearance.Interface.Density.Should().Be(Density.Compact);
            // modèle → contrôles
            s.Dlg.Mode = ThemeMode.Monochrome;
            Find<ComboBox>(s.Win, Text.Get("appearance.mode")).SelectedIndex.Should().Be(2);
            s.Dlg.TrySetAccent("#C04000");
            Find<TextBox>(s.Win, Text.Get("appearance.accent.custom")).Text.Should().Be("#C04000");
            s.Dlg.Scale = 1.0;
            Find<Slider>(s.Win, Text.Get("appearance.scale")).Value.Should().BeApproximately(1.0, 1e-9);
            return 0;
        });
    }

    [Fact]
    public void Sliders_use_spec_bounds_and_show_their_value()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var size = Find<Slider>(s.Win, Text.Get("appearance.size"));
            (size.Minimum, size.Maximum, size.TickFrequency).Should().Be((10d, 18d, 0.5));
            var scale = Find<Slider>(s.Win, Text.Get("appearance.scale"));
            (scale.Minimum, scale.Maximum, scale.TickFrequency).Should().Be((0.8, 2.0, 0.05));
            var corners = Find<Slider>(s.Win, Text.Get("appearance.corners"));
            (corners.Minimum, corners.Maximum, corners.TickFrequency).Should().Be((0d, 8d, 1d));
            s.Dlg.Scale = 1.5; s.Dlg.FontSize = 14.5; s.Dlg.CornerRadius = 3;
            scale.Value.Should().BeApproximately(1.5, 1e-9);
            Descendants(s.Win).OfType<TextBlock>().Select(t => t.Text).Should().Contain(new[] { "150 %", "14.5", "3" }.Select(x => x.Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator)));
            return 0;
        });
    }

    [Fact]
    public void Frame_choice_edits_the_draft_and_icon_list_offers_filled()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var frame = Find<ComboBox>(s.Win, Text.Get("appearance.frame"));
            frame.Items.Cast<string>().Should().Equal(Text.Get("appearance.frame.native"), Text.Get("appearance.frame.custom"));
            frame.SelectedIndex.Should().Be(0);
            frame.SelectedIndex = 1;
            s.Vm.Appearance.Interface.WindowFrame.Should().Be(WindowFrameMode.Custom);
            s.Dlg.WindowFrame = WindowFrameMode.Native;
            frame.SelectedIndex.Should().Be(0);
            var icons = Find<ComboBox>(s.Win, Text.Get("appearance.icons"));
            icons.Items.Cast<string>().Last().Should().Be(Text.Get("appearance.icons.filled"));
            icons.SelectedIndex = 3;
            s.Vm.Appearance.Interface.Icons.Should().Be(IconStyle.Filled);
            return 0;
        });
    }

    [Fact]
    public void View_menu_has_an_Appearance_submenu_with_open_builtin_themes_and_reset()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        OnSta(() =>
        {
            var view = MenuBuilder.BuildMenuList(vm).Single(m => AutomationProperties.GetName(m) == "Affichage");
            var sub = view.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetName(m) == Text.Get("appearance.title"));
            var commands = sub.Items.OfType<MenuItem>().ToList();
            commands.First().Command.Should().BeSameAs(vm.Cmd["appearance.open"]);
            commands.Last().Command.Should().BeSameAs(vm.Cmd["appearance.reset"]);
            var themes = commands.Where(c => c.Command == vm.Cmd["appearance.theme.apply"]).ToList();
            themes.Select(t => (string)t.CommandParameter).Should().Equal(vm.Themes.BuiltIn.Select(t => t.Name));
            themes.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(AutomationProperties.GetName(t)));
            view.Items.OfType<MenuItem>().Where(m => m.Command == vm.Cmd["appearance.open"]).Should().BeEmpty("plus de doublon à plat");
            return 0;
        });
    }

    [Theory]
    [InlineData(ThemeMode.Light, false, true)] [InlineData(ThemeMode.HighContrast, false, false)]
    [InlineData(ThemeMode.Light, true, false)] [InlineData(ThemeMode.System, true, false)]
    public void Frame_choice_is_locked_to_native_in_high_contrast(ThemeMode mode, bool windowsHighContrast, bool selectable)
    {
        AppearanceWindow.FrameSelectable(mode, windowsHighContrast).Should().Be(selectable);
    }

    [Fact]
    public void Accent_swatch_and_custom_entry_apply_with_contrast_refusal_shown_in_the_window()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var swatch = Descendants(s.Win).OfType<Button>().First(b => AutomationProperties.GetName(b) == AppearanceViewModel.AccentPresets[5].ToString());
            swatch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            s.Vm.Appearance.Interface.Accent.Should().Be(AppearanceViewModel.AccentPresets[5]);
            var box = Find<TextBox>(s.Win, Text.Get("appearance.accent.custom"));
            box.Text = "#FFFFFF";
            PressEnter(s.Win, box);
            s.Vm.Appearance.Interface.Accent.Should().Be(AppearanceViewModel.AccentPresets[5], "accent invisible refusé");
            s.Dlg.MessageIsError.Should().BeTrue();
            var bar = Descendants(s.Win).OfType<Border>().First(b => b.Child is TextBlock);
            bar.Visibility.Should().Be(Visibility.Visible, "le message de refus est affiché");
            return 0;
        });
    }

    /// <summary>Appui sur Entrée dans un champ (la saisie est validée comme à la perte du focus).</summary>
    private static void PressEnter(AppearanceWindow win, UIElement target)
    {
        var source = PresentationSource.FromVisual(win)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    [Fact]
    public void Folio_role_row_applies_its_colour_and_refuses_an_invisible_one()
    {
        OnSta(() =>
        {
            using var s = new Session();
            SelectTab(s.Win, 1);
            var wire = Find<TextBox>(s.Win, Text.Get("appearance.role.wire"));
            wire.Text = "#FF8800";
            PressEnter(s.Win, wire);
            s.Vm.Appearance.Folio.Overrides!.Wire.Should().Be(new RgbColor(0xFF, 0x88, 0x00));
            var ink = Find<TextBox>(s.Win, Text.Get("appearance.role.ink"));
            ink.Text = "#FFFFFF";
            PressEnter(s.Win, ink);
            s.Vm.Appearance.Folio.Overrides!.Ink.Should().BeNull();
            ink.Text.Should().Be("#000000", "la saisie refusée est remplacée par la couleur effective");
            return 0;
        });
    }

    [Fact]
    public void Themes_tab_lists_builtin_and_saved_themes()
    {
        OnSta(() =>
        {
            using var s = new Session();
            SelectTab(s.Win, 2);
            var list = Find<ListBox>(s.Win, Text.Get("appearance.themes.list"));
            list.Items.Cast<string>().Should().Contain(new[] { "Clair", "Sombre", "Noir et blanc" });
            list.SelectedItem = "Sombre";
            Descendants(s.Win).OfType<Button>().First(b => b.Content as string == Text.Get("appearance.apply")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            s.Vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            return 0;
        });
    }

    // ---------- fermeture ----------

    [Fact]
    public void Closing_without_ok_restores_the_exact_previous_state()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var snapshot = s.Vm.Appearance; var theme = s.Vm.Options.Theme;
            s.Dlg.Mode = ThemeMode.Dark; s.Dlg.TrySetAccent("#C04000"); s.Dlg.SetFolioSource("mono-white-on-black");
            s.Win.Close();
            Flush();
            s.Vm.Appearance.Should().Be(snapshot);
            s.Vm.Options.Theme.Should().Be(theme);
            ChromeResources.Current.Should().Be(s.Vm.Tokens, "jetons restaurés dans les ressources de l'application");
            File.Exists(UiSettings.FilePath(s.Rig.UiDir)).Should().BeFalse();
            return 0;
        });
    }

    [Fact]
    public void Cancel_button_and_ok_button_close_a_window_opened_by_Show()
    {
        OnSta(() =>
        {
            using (var s = new Session())
            {
                var snapshot = s.Vm.Appearance;
                s.Dlg.Mode = ThemeMode.Dark;
                Descendants(s.Win).OfType<Button>().First(b => b.Content as string == Text.Get("dialogs.009")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Flush();
                s.Vm.Appearance.Should().Be(snapshot);
            }
            using (var s = new Session())
            {
                s.Dlg.Mode = ThemeMode.Dark;
                var closed = false; s.Win.Closed += (_, _) => closed = true;
                s.Win.OkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Flush();
                closed.Should().BeTrue("OK ferme la fenêtre même ouverte par Show");
                s.Dlg.Committed.Should().BeTrue();
                s.Vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
                UiSettings.Load(s.Rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            }
            return 0;
        });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Modal_window_closes_on_cancel_or_escape_and_returns_false_after_restoring(bool escape)
    {
        OnSta(() =>
        {
            using var rig = new Rig();
            var vm = rig.Vm();
            var snapshot = vm.Appearance;
            var dlg = new AppearanceViewModel(vm, Fonts);
            var win = new AppearanceWindow(dlg) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                dlg.Mode = ThemeMode.Dark;
                if (escape)
                {
                    var source = PresentationSource.FromVisual(win)!;
                    win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
                }
                else Descendants(win).OfType<Button>().First(b => b.Content as string == Text.Get("dialogs.009")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, DispatcherPriority.ApplicationIdle);
            win.ShowDialog().Should().BeFalse();
            vm.Appearance.Should().Be(snapshot);
            return 0;
        });
    }

    [Fact]
    public void Modal_window_returns_true_after_ok()
    {
        OnSta(() =>
        {
            using var rig = new Rig();
            var vm = rig.Vm();
            var dlg = new AppearanceViewModel(vm, Fonts);
            var win = new AppearanceWindow(dlg) { ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            Dispatcher.CurrentDispatcher.BeginInvoke(() =>
            {
                dlg.Mode = ThemeMode.Dark;
                win.OkButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }, DispatcherPriority.ApplicationIdle);
            win.ShowDialog().Should().BeTrue();
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            return 0;
        });
    }

    // ---------- audit : aucune couleur posée à la main ----------

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void ThemeAudit_stays_green_on_every_tab_and_after_live_changes(ThemeMode start)
    {
        OnSta(() =>
        {
            using var s = new Session(start);
            void Audit(string when)
            {
                for (int i = 0; i < 3; i++)
                {
                    SelectTab(s.Win, i);
                    var stale = ThemeAudit.FindStaleBrushes(s.Win, s.Vm.Tokens);
                    stale.Should().BeEmpty($"{when}, onglet {i}, départ {start} : " + ThemeHotSwitchTests.Summary(stale));
                }
            }
            Audit("à l'ouverture");
            s.Dlg.Mode = start == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.Dark;
            s.Dlg.TrySetAccent("#C04000"); s.Dlg.Scale = 1.4; s.Dlg.Density = Density.Comfortable; s.Dlg.CornerRadius = 6;
            s.Dlg.TrySetRoleColor(FolioRole.Wire, "#FFAA00");
            Audit("après changements");
            s.Dlg.TrySetAccent("#FFFFFF");     // refus : la barre de message est visible
            Audit("avec message de refus");
            s.Dlg.Cancel();
            Audit("après annulation");
            return 0;
        });
    }

    // ---------- aperçu Skia du folio ----------

    private static SKBitmap Paint(Rendering.Theme theme, int w = FolioSamplePainter.Width, int h = FolioSamplePainter.Height)
    {
        var bmp = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bmp);
        FolioSamplePainter.Paint(canvas, w, h, theme);
        return bmp;
    }

    private static Rendering.Theme ThemeOf(AppearanceSettings a, ThemeMode m) => FolioThemeMapper.ToTheme(AppearanceComposer.FolioSafe(a, m));

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void Sample_folio_paints_background_paper_and_drawing_with_the_palette(ThemeMode mode)
    {
        var theme = ThemeOf(AppearanceSettings.Default, mode);
        using var bmp = Paint(theme);
        bmp.GetPixel(2, 2).Should().Be(theme.Background);
        bmp.GetPixel(15, 15).Should().Be(theme.Paper);
        var colours = new HashSet<SKColor>();
        for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++) colours.Add(bmp.GetPixel(x, y));
        colours.Should().Contain(theme.Pin, "une broche est tracée au centre de son disque");
        var dark = theme.Ink == theme.Paper;
        dark.Should().BeFalse();
        // la scène contient de l'encre, des fils et la sélection (au moins un pixel franc de chaque rôle ou un mélange proche)
        bmp.GetPixel(110, 100).Should().NotBe(theme.Paper);
    }

    [Fact]
    public void Sample_folio_is_deterministic_and_reflects_palette_changes_and_scaling()
    {
        var light = ThemeOf(AppearanceSettings.Default, ThemeMode.Light);
        var custom = ThemeOf(AppearanceSettings.Default with { Folio = new FolioAppearance(FolioSource.Preset, "mono-white-on-black") }, ThemeMode.Light);
        using var a = Paint(light); using var b = Paint(light); using var c = Paint(custom);
        a.Bytes.Should().Equal(b.Bytes);
        a.Bytes.Should().NotEqual(c.Bytes);
        c.GetPixel(15, 15).Should().Be(custom.Paper);
        using var big = Paint(light, 640, 400);
        big.GetPixel(30, 30).Should().Be(light.Paper, "le tracé suit la taille de la surface");
    }

    [Fact]
    public void Preview_canvas_reads_the_draft_theme()
    {
        OnSta(() =>
        {
            using var s = new Session();
            var theme = s.Dlg.FolioTheme;
            s.Dlg.SetFolioSource("mono-white-on-black");
            s.Dlg.FolioTheme.Should().NotBe(theme);
            s.Dlg.FolioTheme.Paper.Should().Be(new SKColor(0, 0, 0));
            return 0;
        });
    }

    // ---------- planches (session avec écran uniquement) ----------

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "LammeCAD.slnx"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    [ScreenTheory]
    [InlineData(0, ThemeMode.Light, "interface")] [InlineData(0, ThemeMode.Dark, "interface")]
    [InlineData(1, ThemeMode.Light, "folio")] [InlineData(1, ThemeMode.Dark, "folio")]
    [InlineData(2, ThemeMode.Light, "themes")] [InlineData(2, ThemeMode.Dark, "themes")]
    public void Shot_appearance_window(int tab, ThemeMode mode, string name)
    {
        var path = Path.Combine(Root(), "artifacts", "ui-shots", "appearance", $"appearance-{name}-{(mode == ThemeMode.Dark ? "dark" : "light")}.png");
        OnSta(() =>
        {
            using var s = new Session(mode);
            SelectTab(s.Win, tab);
            s.Win.UpdateLayout();
            // taille de la zone cliente : la taille de la fenêtre inclut le cadre Windows, que le rendu WPF ne dessine pas (bandes transparentes)
            var client = (FrameworkElement)VisualTreeHelper.GetChild(s.Win, 0);
            var bmp = new RenderTargetBitmap((int)client.ActualWidth, (int)client.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(s.Win);
            var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
            px.Any(b => b != 0).Should().BeTrue("capture réelle non transparente");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(path); enc.Save(fs);
            return 0;
        });
        File.Exists(path).Should().BeTrue();
    }
}
