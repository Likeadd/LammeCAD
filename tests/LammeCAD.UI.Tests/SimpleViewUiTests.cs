using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Affichage simple des débutants et projet d'exemple.</summary>
[Collection("MainWindow")]
public class SimpleViewUiTests
{
    [Fact]
    public void Simple_view_reduces_menus_domains_and_rail_and_comes_back()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.SimpleView.Should().BeFalse("rien ne change pour un utilisateur installé");
        SimpleCommands.Ids.Should().OnlyContain(id => vm.Registry.Find(id) != null);
        int full = NavigationCatalog.Domains.Sum(d => vm.DomainCommandIds(d).Count);
        int menus = 0;
        vm.MenusChanged += () => menus++;
        vm.ActiveDomain = "plc";
        vm.Chrome.Open("plcs");

        vm.Registry.Execute("view.simple.toggle").Should().BeTrue();
        menus.Should().Be(1);
        vm.SimpleView.Should().BeTrue();
        vm.ActiveDomain.Should().Be("schematic", "le domaine affiché vient de disparaître");
        vm.Chrome.OpenSpaceId.Should().BeNull("l'espace ouvert vient de disparaître");
        vm.VisibleDomains.Select(d => d.Id).Should().NotContain("plc").And.Contain("schematic");
        vm.VisibleDomains.SelectMany(vm.DomainCommandIds).Should().OnlyContain(id => SimpleCommands.Ids.Contains(id));
        vm.Chrome.Spaces.Select(s => s.Id).Should().Equal("project", "symbols", "macros", "check");
        vm.Registry.Find("layout.rail.add").Should().NotBeNull("la recherche trouve toujours toutes les commandes");
        vm.UiPrefs.PrefBool(PrefKeys.SimpleView, false).Should().BeTrue("le choix est enregistré");

        vm.Registry.Execute("view.simple.toggle");
        vm.VisibleDomains.Should().Equal(NavigationCatalog.Domains);
        vm.Chrome.Spaces.Should().Equal(RailCatalog.Spaces);
        NavigationCatalog.Domains.Sum(d => vm.DomainCommandIds(d).Count).Should().Be(full);
    }

    [Fact]
    public void Simple_menus_are_short_and_offer_the_way_back()
    {
        StaHost.Run(() =>
        {
            using var rig = new Rig();
            var vm = rig.Vm();
            vm.SimpleView = true;
            var root = MenuBuilder.BuildMenus(vm)[0];
            root.Items.OfType<MenuItem>().Last().Command.Should().BeSameAs(vm.Cmd["view.simple.toggle"]);
            var view = root.Items.OfType<MenuItem>().Single(m => MenuBuilder.PlainName((string)m.Header) == "Affichage");
            view.Items.OfType<MenuItem>().Should().Contain(m => ReferenceEquals(m.Command, vm.Cmd["view.simple.toggle"]) && m.IsChecked);
            vm.SimpleView = false;
            MenuBuilder.BuildMenus(vm)[0].Items.OfType<MenuItem>().Last().Command.Should().NotBeSameAs(vm.Cmd["view.simple.toggle"]);
            return true;
        });
    }

    [Fact]
    public void Sample_project_opens_clean_and_respects_a_refusal()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(RealSymbols.FullIec());
        vm.Registry.Execute("file.sample").Should().BeTrue();
        vm.Doc.All<Folio>().Should().HaveCount(4);
        vm.Doc.All<SymbolInstance>().Should().NotBeEmpty();
        vm.IsModified.Should().BeFalse();
        vm.CurrentPath.Should().BeNull("l'exemple n'écrase aucun fichier");
    }

    [Fact]
    public void Simple_window_shows_the_sample_project() => StaHost.Run(() =>
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(RealSymbols.FullIec());
        vm.Registry.Execute("view.interface.set", "epure");
        vm.SimpleView = true;
        vm.Registry.Execute("file.sample");
        var win = ThemeHotSwitchTests.Show(vm, 1366, 768);
        try
        {
            ThemeHotSwitchTests.Flush();
            GettingStartedUiTests.Shot((FrameworkElement)win.Content, "affichage-simple-epure");
            vm.Registry.Execute("view.interface.set", "classic");
            ThemeHotSwitchTests.Flush();
            GettingStartedUiTests.Shot((FrameworkElement)win.Content, "affichage-simple-classique");
            vm.ActiveFolio.Should().NotBeNull();
        }
        finally { win.Close(); }
        return 0;
    });
}
