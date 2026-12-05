using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FluentAssertions;
using LammeCAD.Application.Localization;
using Xunit;

namespace LammeCAD.UI.Tests;

public class StartWindowTests
{
    /// <summary>Recherche dans l'arbre LOGIQUE : la fenêtre n'est pas affichée.</summary>
    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T t && match(t)) return t;
            if (Find(child, match) is { } found) return found;
        }
        return null;
    }

    [Theory]
    [InlineData(@"C:\Projets", 56, @"C:\Projets")]
    [InlineData(@"C:\Users\Administrator\AppData\Local\Temp\lammecad-ui-tests\6cbf5b6aa3784fc7b9135b37930feed7", 56, @"C:\Users\…\6cbf5b6aa3784fc7b9135b37930feed7")]
    [InlineData(@"D:\Clients\Acme\2026\Station de pompage\Armoires", 40, @"D:\Clients\…\Station de pompage\Armoires")]
    public void Long_paths_are_shortened_in_the_middle(string path, int max, string expected)
    {
        var compact = StartWindow.CompactPath(path, max);
        compact.Should().Be(expected);
        compact.Length.Should().BeLessThanOrEqualTo(max);
    }

    [Fact]
    public void A_missing_recent_project_can_be_removed_from_the_list()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm();
            var missing = @"C:\Introuvable\Armoire-pompe.vcad";
            vm.Settings.AddRecent(missing);
            var window = new StartWindow(vm);
            window.ProjectCards.Should().ContainSingle("carte du projet sur l'accueil");
            window.Show("projects");
            window.RecentButtons.Should().ContainSingle().Which.IsEnabled.Should().BeFalse("fichier introuvable");
            var forget = Find<Button>(window, b => Equals(b.Content, Text.Get("start.recent.forget")))!;
            forget.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            vm.Settings.RecentProjects.Should().NotContain(missing);
            window.RecentButtons.Should().BeEmpty();
            window.Close();
            return 0;
        });
    }

    [Fact]
    public void Secondary_actions_are_labelled_links_and_read_only_opening_is_among_them()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm();
            var window = new StartWindow(vm);
            window.Show("projects");
            var link = Find<Button>(window,
                b => System.Windows.Automation.AutomationProperties.GetName(b) == Text.Get("start.readonly"))!;
            link.Should().NotBeNull();
            Find<TextBlock>(link, t => t.Text == Text.Get("start.readonly")).Should().NotBeNull("libellé visible, pas une icône seule");
            link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.Choice.Should().NotBeNull();
            window.Choice!.Value.Id.Should().Be("file.open.readonly");
            return 0;
        });
    }
}
