using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FluentAssertions;
using Xunit;

namespace LammeCAD.UI.Tests;

[Collection("MainWindow")]
public sealed class StatusBarThemeTests
{
    private static IEnumerable<TextBlock> Texts(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock t) yield return t;
            foreach (var nested in Texts(child)) yield return nested;
        }
    }

    [Fact]
    public void Status_bar_text_uses_the_theme_text_colour_in_every_mode()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "light", "dark", "mono", "high-contrast" })
        {
            ThemeHotSwitchTests.OnSta(() =>
            {
                vm.Registry.Execute("appearance.interface.set", id).Should().BeTrue();
                var win = ThemeHotSwitchTests.Show(vm);
                var expected = ((SolidColorBrush)System.Windows.Application.Current.FindResource("Volt.Text")).Color;
                var texts = Texts(win.MainStatusBar).ToList();
                texts.Should().NotBeEmpty();
                texts.Should().OnlyContain(t => ((SolidColorBrush)t.Foreground).Color == expected, id);
                win.Close();
                return 0;
            });
        }
    }
}
