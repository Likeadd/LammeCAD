using System.Windows;
using System.Windows.Controls;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Fenêtres adaptées à la taille de l'écran : petit portable (1024×600), écran courant (1366×768) et Full HD (1920×1080), échelle 100 % et 150 %.</summary>
[Collection("MainWindow")]
public class ScreenFitTests
{
    /// <summary>Zones de travail (barre des tâches de 40 px exclue) des écrans audités.</summary>
    public static IEnumerable<object[]> Screens() =>
        from s in new[] { (1024, 560), (1366, 728), (1920, 1040) } select new object[] { s.Item1, s.Item2 };

    private static Window Plain(double width, double height, SizeToContent size = SizeToContent.Manual, UIElement? content = null) => new()
    {
        Width = width, Height = height, SizeToContent = size, ShowInTaskbar = false, ShowActivated = false,
        WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Content = content,
    };

    private static void AssertInside(Window w, Rect area)
    {
        w.Width.Should().BeLessThanOrEqualTo(area.Width + 0.5);
        w.Height.Should().BeLessThanOrEqualTo(area.Height + 0.5);
        w.Left.Should().BeGreaterThanOrEqualTo(area.Left - 0.5);
        w.Top.Should().BeGreaterThanOrEqualTo(area.Top - 0.5);
        (w.Left + w.Width).Should().BeLessThanOrEqualTo(area.Right + 0.5);
        (w.Top + w.Height).Should().BeLessThanOrEqualTo(area.Bottom + 0.5);
        w.MinWidth.Should().BeLessThanOrEqualTo(area.Width + 0.5);
        w.MinHeight.Should().BeLessThanOrEqualTo(area.Height + 0.5);
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_window_larger_than_the_screen_is_brought_inside_its_work_area(int width, int height) => StaHost.Run(() =>
    {
        var area = new Rect(0, 0, width, height);
        var w = Plain(2400, 1500);
        w.MinWidth = 2000; w.MinHeight = 1200;
        w.Left = 300; w.Top = 200;
        ScreenFit.Fit(w, area);
        AssertInside(w, area);
        return 0;
    });

    [Theory]
    [MemberData(nameof(Screens))]
    public void A_window_partly_off_screen_is_moved_back_without_being_resized(int width, int height) => StaHost.Run(() =>
    {
        var area = new Rect(0, 0, width, height);
        var w = Plain(500, 400);
        w.Left = width - 100; w.Top = -50;
        ScreenFit.Fit(w, area);
        w.Width.Should().Be(500);
        w.Height.Should().Be(400);
        AssertInside(w, area);
        return 0;
    });

    [Fact]
    public void A_content_sized_dialog_taller_than_the_screen_scrolls_so_its_buttons_stay_reachable() => StaHost.Run(() =>
    {
        var area = new Rect(0, 0, 1024, 560);
        var ok = new Button { Content = "OK" };
        var body = new StackPanel { Children = { new Border { Height = 1400 }, ok } };
        var w = Plain(double.NaN, double.NaN, SizeToContent.WidthAndHeight, body);
        w.Show();
        try
        {
            ThemeHotSwitchTests.Flush();
            ScreenFit.Fit(w, area);
            ThemeHotSwitchTests.Flush();
            w.Content.Should().BeOfType<ScrollViewer>().Which.Content.Should().BeSameAs(body);
            w.SizeToContent.Should().Be(SizeToContent.Width, "la hauteur est désormais celle de l'écran");
            w.Height.Should().Be(area.Height);
            ((ScrollViewer)w.Content).ExtentHeight.Should().BeGreaterThan(((ScrollViewer)w.Content).ViewportHeight, "le bas du dialogue est atteint en faisant défiler");
        }
        finally { w.Close(); }
        return 0;
    });

    [Fact]
    public void A_dialog_that_fits_and_a_maximized_window_are_left_untouched() => StaHost.Run(() =>
    {
        var area = new Rect(0, 0, 1366, 728);
        var small = Plain(600, 400);
        small.Left = 100; small.Top = 80;
        ScreenFit.Fit(small, area);
        (small.Width, small.Height, small.Left, small.Top).Should().Be((600d, 400d, 100d, 80d));

        var max = Plain(3000, 2000);
        max.WindowState = WindowState.Maximized;
        ScreenFit.Fit(max, area);
        max.Width.Should().Be(3000, "une fenêtre agrandie occupe déjà l'écran entier");
        return 0;
    });

    [Theory]
    [InlineData(560, 1.0, true)]    // 1024×600
    [InlineData(728, 1.0, false)]   // 1366×768 à 100 %
    [InlineData(728, 1.25, true)]   // 1366×768 à 125 %
    [InlineData(1040, 1.0, false)]  // 1920×1080 à 100 %
    [InlineData(1040, 1.5, true)]   // 1920×1080 à 150 %
    public void On_a_short_screen_stacked_panels_become_tabs_of_one_pane(double screenHeight, double scale, bool compact)
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(new FakeUi(), interfaceMode: "classic");
            vm.PreviewAppearance(vm.Appearance with { Interface = vm.Appearance.Interface with { Scale = scale } });
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.CompactForScreen(screenHeight).Should().Be(compact);
                var panes = win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().ToDictionary(a => a.ContentId, a => a.Parent);
                if (compact)
                {
                    panes["library"].Should().BeSameAs(panes["properties"]);
                    panes["preview"].Should().BeSameAs(panes["properties"]);
                    panes["history"].Should().BeSameAs(panes["explorer"]);
                    panes["layers"].Should().BeSameAs(panes["explorer"]);
                    win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a => a.ContentId == "properties").IsSelected.Should().BeTrue();
                }
                else panes["library"].Should().NotBeSameAs(panes["properties"]);
            }
            finally { win.Close(); }
            return 0;
        });
    }
}
