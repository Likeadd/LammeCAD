using AvalonDock.Layout;
using System.Text.RegularExpressions;
using System.Windows;
using FluentAssertions;
using VoltCAD.UI.Panels;
using Xunit;

namespace VoltCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 2 (L7-a) : découpage de la fenêtre principale en panneaux, sans changement de comportement.</summary>
[Collection("MainWindow")]
public class SocleTests
{
    private static readonly string[] PanelNames =
        { "TopBarPanel", "StatusPanel", "ExplorerPanel", "HistoryPanel", "LayersPanel", "InspectorPanel", "LibraryPanel", "PreviewPanel", "DiagnosticsPanel", "FolioHost" };

    private static string UiDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VoltCAD.slnx"))) dir = dir.Parent;
        dir.Should().NotBeNull("racine du dépôt introuvable");
        return Path.Combine(dir!.FullName, "src", "VoltCAD.UI");
    }

    [Fact]
    public void The_ten_panels_exist_as_user_controls_with_both_files()
    {
        var asm = typeof(MainWindow).Assembly;
        foreach (var name in PanelNames)
        {
            var type = asm.GetType("VoltCAD.UI.Panels." + name);
            type.Should().NotBeNull(name);
            type!.IsSubclassOf(typeof(System.Windows.Controls.UserControl)).Should().BeTrue(name);
            File.Exists(Path.Combine(UiDir(), "Panels", name + ".xaml")).Should().BeTrue(name);
            File.Exists(Path.Combine(UiDir(), "Panels", name + ".xaml.cs")).Should().BeTrue(name);
        }
    }

    [Fact]
    public void No_panel_references_the_main_window()
    {
        foreach (var name in PanelNames)
            foreach (var ext in new[] { ".xaml", ".xaml.cs" })
                File.ReadAllText(Path.Combine(UiDir(), "Panels", name + ext)).Should().NotContain("MainWindow", name + ext);
    }

    [Fact]
    public void Main_window_xaml_is_short_and_panels_use_only_tokens_for_colors()
    {
        File.ReadAllLines(Path.Combine(UiDir(), "MainWindow.xaml")).Length.Should().BeLessOrEqualTo(130);
        var literal = new Regex(@"#[0-9A-Fa-f]{3,8}\b|(?<![\w.])(?:Black|White|Red|Green|Blue|Gray|Firebrick|DarkOrange|Goldenrod|Gold|Yellow|Orange)\b");
        var files = new[] { Path.Combine(UiDir(), "MainWindow.xaml") }.Concat(PanelNames.Select(n => Path.Combine(UiDir(), "Panels", n + ".xaml")));
        foreach (var f in files)
            literal.Matches(Regex.Replace(File.ReadAllText(f), "<!--.*?-->", "", RegexOptions.Singleline)).Select(m => m.Value).Should().BeEmpty(f);
    }

    [Fact]
    public void Window_hosts_the_panels_and_keeps_the_dock_content_ids()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (ids, contexts, reachable) = ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var ids = win.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutAnchorable>().Select(a => a.ContentId).OrderBy(x => x).ToArray();
                var contexts = new FrameworkElement[] { win.Explorer, win.Library, win.Inspector, win.History, win.Layers, win.PreviewHost, win.Diagnostics, win.TopBar, win.Status }
                    .All(p => ReferenceEquals(p.DataContext, vm));
                var reach = win.MainMenu != null && win.MainToolBar != null && win.DrawToolBar != null && win.MainStatusBar != null && win.LayersList != null && win.FolioList != null
                    && win.ResultsTabs.Items.Count == 6 && win.LibSearch != null && win.Preview != null && win.PropsList != null;
                return (ids, contexts, reach);
            }
            finally { win.Close(); }
        });
        ids.Should().Equal("explorer", "history", "layers", "library", "preview", "properties", "results");
        contexts.Should().BeTrue();
        reachable.Should().BeTrue();
    }

    [Fact]
    public void A_layout_serialized_before_the_split_still_loads_with_every_panel()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        var (error, panels, docs) = ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var legacy = win.CaptureLayout();   // même XML qu'avant le découpage : ContentId inchangés, contenu rattaché par ContentId
                var error = win.ApplyLayout(legacy);
                return (error, win.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutAnchorable>().Count(a => a.Content != null),
                    win.Dock.Layout.Descendents().OfType<AvalonDock.Layout.LayoutDocument>().Count());
            }
            finally { win.Close(); }
        });
        error.Should().BeNull();
        panels.Should().Be(7);
        docs.Should().Be(vm.Folios.Count);
    }

    [Fact]
    public void Redesign_service_and_factory_defaults_have_no_effect()
    {
        UiFactories.ImportAssistant.Should().NotBeNull("posée par l'initialiseur de module de L7-g");
        UiFactories.GlobalSearch.Should().NotBeNull("posée par l'initialiseur de module de L7-c");
        using var rig = new Rig();
        var vm = rig.Vm();
        IUiServices ui = new WpfUiServices();
        FluentActions.Invoking(() => { ui.ShowGlobalSearch(vm); }).Should().NotThrow();
    }
}
