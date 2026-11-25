using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shell;
using FluentAssertions;
using VoltCAD.Application.Appearance;
using VoltCAD.UI.ViewModels;
using Xunit;

namespace VoltCAD.UI.Tests;

/// <summary>
/// Cadre de fenêtre (spec 17 § L6-e, ADR-0020) sans écran : le cadre natif reste le défaut ; le cadre personnalisé (opt-in) pose <see cref="WindowChrome"/>,
/// affiche la barre de titre et y déplace le menu ; contraste élevé = cadre natif ; plein écran sans débordement ; boutons nommés pour l'accessibilité.
/// Les pixels (barre de titre, bords, ombre) ne sont PAS vérifiés : aucun écran utilisable dans cette session.
/// </summary>
[Collection("MainWindow")]
public class WindowFrameTests
{
    private static readonly ThemeMode[] Cycle = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast };

    private static MainViewModel CustomVm(Rig rig, ThemeMode mode = ThemeMode.Light, double scale = 1.0)
    {
        var settings = AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Mode = mode, WindowFrame = WindowFrameMode.Custom, Scale = scale } };
        new UiSettings { Appearance = settings }.Save(rig.UiDir);
        return rig.Vm();
    }

    private static InterfaceTokens Tokens(ThemeMode m, WindowFrameMode frame, double scale = 1.0) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Mode = m, WindowFrame = frame, Scale = scale } }, m);

    [Fact]
    public void Native_frame_is_the_default_no_chrome_no_title_bar_and_the_menu_stays_in_the_layout()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.CustomFrameActive.Should().BeFalse();
            WindowChrome.GetWindowChrome(win).Should().BeNull();
            win.TitleBar.Visibility.Should().Be(Visibility.Collapsed);
            win.MainMenu.Parent.Should().BeOfType<DockPanel>();
            win.TitleMenuHost.Content.Should().BeNull();
            win.FrameRoot.Margin.Should().Be(new Thickness(0));
            win.FrameRoot.BorderThickness.Should().Be(new Thickness(0));
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Custom_frame_installs_the_chrome_shows_the_title_bar_and_moves_the_menu_into_it()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.CustomFrameActive.Should().BeTrue();
            var chrome = WindowChrome.GetWindowChrome(win).Should().NotBeNull().And.Subject as WindowChrome;
            chrome!.CaptionHeight.Should().Be(32);
            chrome.GlassFrameThickness.Should().Be(new Thickness(0));
            chrome.ResizeBorderThickness.Should().Be(new Thickness(MainWindow.FrameOverflow(System.Windows.Media.VisualTreeHelper.GetDpi(win).PixelsPerDip)), "redimensionnement par les bords : épaisseur du cadre à ce DPI");
            chrome.UseAeroCaptionButtons.Should().BeFalse();
            win.TitleBar.Visibility.Should().Be(Visibility.Visible);
            win.FrameRoot.BorderThickness.Should().Be(new Thickness(1), "contour de 1 px en fenêtre normale");
            WindowChrome.GetIsHitTestVisibleInChrome(win.MainMenu).Should().BeTrue("le menu reste cliquable dans la zone de glisser");
            foreach (var b in new[] { win.MinimizeButton, win.MaximizeButton, win.CloseButton }) WindowChrome.GetIsHitTestVisibleInChrome(b).Should().BeTrue("propriété héritée du conteneur des boutons");
            WindowChrome.GetIsHitTestVisibleInChrome((UIElement)win.CloseButton.Parent).Should().BeTrue("boutons cliquables dans la zone de légende");
            win.TitleText.Text.Should().Be(win.Title);
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Caption_height_follows_the_interface_scale()
    {
        using var rig = new Rig();
        var settings = AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { WindowFrame = WindowFrameMode.Custom, Scale = 1.5 } };
        new UiSettings { Appearance = settings }.Save(rig.UiDir);
        var vm = rig.Vm();
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            WindowChrome.GetWindowChrome(win)!.CaptionHeight.Should().Be(48);
            win.TitleBar.ActualHeight.Should().Be(48);
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void High_contrast_forces_the_native_frame_and_a_return_restores_the_custom_one()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.CustomFrameActive.Should().BeTrue();
            ThemeHotSwitchTests.SetMode(vm, ThemeMode.HighContrast);
            win.CustomFrameActive.Should().BeFalse("contraste élevé : cadre natif obligatoire");
            WindowChrome.GetWindowChrome(win).Should().BeNull();
            win.TitleBar.Visibility.Should().Be(Visibility.Collapsed);
            win.MainMenu.Parent.Should().BeOfType<DockPanel>("le menu revient dans la mise en page, avant la barre d'outils");
            ((DockPanel)win.MainMenu.Parent).Children.IndexOf(win.MainMenu).Should().Be(((DockPanel)win.MainMenu.Parent).Children.IndexOf(win.TitleBar) + 1);
            win.FrameRoot.BorderThickness.Should().Be(new Thickness(0));
            ThemeHotSwitchTests.SetMode(vm, ThemeMode.Dark);
            win.CustomFrameActive.Should().BeTrue();
            WindowChrome.GetWindowChrome(win).Should().NotBeNull();
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Frame_decision_is_native_under_windows_high_contrast_or_chosen_high_contrast()
    {
        MainWindow.UseCustomFrame(Tokens(ThemeMode.Light, WindowFrameMode.Custom), windowsHighContrast: false).Should().BeTrue();
        MainWindow.UseCustomFrame(Tokens(ThemeMode.Light, WindowFrameMode.Custom), windowsHighContrast: true).Should().BeFalse("Windows en contraste élevé");
        MainWindow.UseCustomFrame(Tokens(ThemeMode.HighContrast, WindowFrameMode.Custom), windowsHighContrast: false).Should().BeFalse("contraste élevé choisi");
        MainWindow.UseCustomFrame(Tokens(ThemeMode.Light, WindowFrameMode.Native), windowsHighContrast: false).Should().BeFalse("réglage natif");
    }

    [Fact]
    public void Maximized_window_is_compensated_by_the_resize_border_and_loses_its_outline()
    {
        var border = new Thickness(8, 8, 8, 8);
        MainWindow.MaximizedInset(WindowState.Maximized, border).Should().Be(border);
        MainWindow.MaximizedInset(WindowState.Normal, border).Should().Be(new Thickness(0));
        MainWindow.MaximizedInset(WindowState.Minimized, border).Should().Be(new Thickness(0));
        MainWindow.FrameOutline(custom: true, WindowState.Normal).Should().Be(new Thickness(1));
        MainWindow.FrameOutline(custom: true, WindowState.Maximized).Should().Be(new Thickness(0));
        MainWindow.FrameOutline(custom: false, WindowState.Normal).Should().Be(new Thickness(0));
    }

    [Fact]
    public void Maximize_and_restore_swap_the_glyph_the_accessible_name_and_the_inset()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            var normalName = AutomationProperties.GetName(win.MaximizeButton);
            var normalGlyph = win.MaximizeGlyph.Data;
            normalName.Should().NotBeNullOrWhiteSpace();
            win.ToggleMaximize();
            ThemeHotSwitchTests.Flush();
            win.WindowState.Should().Be(WindowState.Maximized);
            AutomationProperties.GetName(win.MaximizeButton).Should().NotBe(normalName).And.NotBeNullOrWhiteSpace();
            win.MaximizeGlyph.Data.ToString().Should().NotBe(normalGlyph.ToString(), "glyphe Restaurer");
            var overflow = MainWindow.FrameOverflow(System.Windows.Media.VisualTreeHelper.GetDpi(win).PixelsPerDip);
            win.FrameRoot.Margin.Should().Be(new Thickness(overflow), "pas de débordement hors écran en plein écran");
            win.FrameRoot.BorderThickness.Should().Be(new Thickness(0));
            WindowChrome.GetWindowChrome(win)!.CaptionHeight.Should().Be(32 + overflow, "la barre reste entièrement glissable");
            win.ToggleMaximize();
            ThemeHotSwitchTests.Flush();
            win.WindowState.Should().Be(WindowState.Normal);
            AutomationProperties.GetName(win.MaximizeButton).Should().Be(normalName);
            win.FrameRoot.Margin.Should().Be(new Thickness(0));
            WindowChrome.GetWindowChrome(win)!.CaptionHeight.Should().Be(32);
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Caption_buttons_are_named_for_assistive_technology_and_not_in_the_tab_order()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            var names = new[] { win.MinimizeButton, win.MaximizeButton, win.CloseButton }.Select(AutomationProperties.GetName).ToList();
            names.Should().OnlyContain(n => !string.IsNullOrWhiteSpace(n));
            names.Distinct().Count().Should().Be(3);
            foreach (var b in new[] { win.MinimizeButton, win.MaximizeButton, win.CloseButton }) b.ToolTip.Should().BeOfType<string>().Which.Should().NotBeNullOrWhiteSpace("infobulle comme le cadre natif");
            foreach (var b in new[] { win.MinimizeButton, win.MaximizeButton, win.CloseButton })
            {
                b.IsTabStop.Should().BeFalse("Alt+Espace ouvre le menu système natif : Réduire, Agrandir, Fermer au clavier");
                b.Focusable.Should().BeFalse("comme les boutons de légende natifs");
            }
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Minimize_and_close_buttons_act_on_the_window_and_close_goes_through_the_normal_closing_path()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.MinimizeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            win.WindowState.Should().Be(WindowState.Minimized);
            win.WindowState = WindowState.Normal;
            bool closed = false;
            win.Closed += (_, _) => closed = true;
            win.CloseButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            closed.Should().BeTrue("fermeture par OnClosing (ConfirmDiscard) comme le menu Quitter");
            return 0;
        });
    }

    // ---------- géométrie en configuration de production (revue L6-d/L6-e : B1, M1, M3, M5) ----------

    [Theory]
    [InlineData(1366, 1.0)] [InlineData(1366, 1.5)] [InlineData(1366, 2.0)]
    [InlineData(1400, 1.0)] [InlineData(1400, 1.5)] [InlineData(1400, 2.0)]
    [InlineData(1920, 1.0)] [InlineData(1920, 2.0)]
    public void B1_caption_buttons_stay_inside_the_window_and_a_drag_zone_remains(double width, double scale)
    {
        using var rig = new Rig();
        var vm = CustomVm(rig, ThemeMode.Light, scale);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm, width);
            win.CustomFrameActive.Should().BeTrue();
            var close = win.CloseButton.TransformToAncestor(win).Transform(new Point(0, 0));
            (close.X + win.CloseButton.ActualWidth).Should().BeLessOrEqualTo(win.ActualWidth, "Fermer entièrement dans la fenêtre");
            var title = win.TitleText.TransformToAncestor(win).TransformBounds(new Rect(0, 0, win.TitleText.ActualWidth, win.TitleText.ActualHeight));
            win.TitleText.ActualWidth.Should().BeGreaterThan(0, "zone de glisser");
            title.Right.Should().BeLessOrEqualTo(close.X);
            var menu = win.MainMenu.TransformToAncestor(win).TransformBounds(new Rect(0, 0, win.MainMenu.ActualWidth, win.MainMenu.ActualHeight));
            menu.Right.Should().BeLessOrEqualTo(win.ActualWidth, "le menu ne déborde pas de la fenêtre");
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void B1_the_menu_returns_to_the_title_bar_when_the_window_is_wide_enough_and_leaves_it_when_narrowed()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm, 2400);
            win.MainMenu.Parent.Should().BeSameAs(win.TitleMenuHost, "fenêtre large : menu intégré à la barre de titre");
            win.Width = 1366;
            ThemeHotSwitchTests.Flush();
            win.MainMenu.Parent.Should().BeOfType<DockPanel>("fenêtre étroite : menu replié sous la barre de titre");
            win.Width = 2400;
            ThemeHotSwitchTests.Flush();
            win.MainMenu.Parent.Should().BeSameAs(win.TitleMenuHost);
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void M1_maximized_custom_frame_stays_inside_the_work_area_of_the_screen()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.ToggleMaximize();
            ThemeHotSwitchTests.Flush();
            win.WindowState.Should().Be(WindowState.Maximized);
            var work = SystemParameters.WorkArea;
            var m = win.FrameRoot.Margin;
            (win.ActualWidth - m.Left - m.Right).Should().BeLessOrEqualTo(work.Width + 0.5, "contenu dans la zone de travail (largeur)");
            (win.ActualHeight - m.Top - m.Bottom).Should().BeLessOrEqualTo(work.Height + 0.5, "contenu dans la zone de travail (hauteur)");
            (win.ActualWidth - m.Left - m.Right).Should().BeGreaterOrEqualTo(work.Width - 0.5, "rien de rogné : la marge égale le débordement mesuré");
            m.Left.Should().Be(MainWindow.FrameOverflow(System.Windows.Media.VisualTreeHelper.GetDpi(win).PixelsPerDip));
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void M1_overflow_is_size_frame_plus_padded_border_at_the_given_dpi()
    {
        MainWindow.FrameOverflow(1.0).Should().BeGreaterThan(SystemParameters.WindowResizeBorderThickness.Left - 0.01);
        MainWindow.FrameOverflow(2.0).Should().BeGreaterThan(0).And.BeLessThan(MainWindow.FrameOverflow(1.0) * 2);
    }

    [Fact]
    public void M3_caption_buttons_are_not_focusable()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            foreach (var b in new[] { win.MinimizeButton, win.MaximizeButton, win.CloseButton }) b.Focusable.Should().BeFalse();
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Title_shows_the_project_and_the_modified_state()
    {
        using var rig = new Rig();
        ThemeHotSwitchTests.OnSta(() =>
        {
            var vm = CustomVm(rig);   // créé sur le fil de l'interface : les vues de collection (folios) y sont liées
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            win.TitleText.Text.Should().Be(vm.Title);
            vm.IsModified.Should().BeFalse();
            vm.Registry.Execute("folio.add").Should().BeTrue();
            ThemeHotSwitchTests.Flush();
            vm.IsModified.Should().BeTrue();
            win.Title.Should().Contain("*");
            win.TitleText.Text.Should().Be(vm.Title).And.Contain("*");
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Custom_frame_survives_twelve_transitions_without_a_stale_brush_and_with_the_title_bar_audited()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            foreach (var a in Cycle)
                foreach (var b in Cycle.Where(m => m != a))
                {
                    ThemeHotSwitchTests.SetMode(vm, a);
                    ThemeHotSwitchTests.SetMode(vm, b);
                    var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
                    stale.Should().BeEmpty($"{a} -> {b} : {ThemeHotSwitchTests.Summary(stale)}");
                    win.CustomFrameActive.Should().Be(b != ThemeMode.HighContrast);
                }
            win.Close();
            return 0;
        });
    }

    [Fact]
    public void Fifty_switches_with_the_custom_frame_keep_memory_within_ten_percent_including_AvalonDock()
    {
        using var rig = new Rig();
        var vm = CustomVm(rig);
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.ShowProduction(vm);
            var app = System.Windows.Application.Current;
            var dictionaries = app.Resources.MergedDictionaries.Count;
            var dock = win.Dock.Resources.MergedDictionaries.Count;
            long Memory() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); }
            for (int i = 0; i < 12; i++) ThemeHotSwitchTests.SetMode(vm, Cycle[i % 4]);   // échauffement
            var baseline = Memory();
            for (int i = 0; i < 50; i++)
            {
                ThemeHotSwitchTests.SetMode(vm, Cycle[(i + 1) % 4]);
                app.Resources.MergedDictionaries.Count.Should().Be(dictionaries, $"bascule {i}");
                win.Dock.Resources.MergedDictionaries.Count.Should().Be(dock, $"bascule {i}");
            }
            Memory().Should().BeLessThan((long)(baseline * 1.10) + 1_000_000, "AvalonDock ne conserve plus rien par bascule : écart strict de 10 %");
            win.Close();
            return 0;
        });
    }
}
