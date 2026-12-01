using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 9 (L7-h) : préréglages de disposition, commandes d'affichage des panneaux, dispositions de l'utilisateur.</summary>
[Collection("MainWindow")]
public class PresetTests
{
    private static readonly string[] Panels = { "explorer", "history", "layers", "results", "properties", "library", "preview" };

    private static void InWindow(Rig rig, FakeUi ui, Action<MainViewModel, MainWindow> body) => StaHost.Run(() =>
    {
        var vm = rig.Vm(ui);
        var win = ThemeHotSwitchTests.Show(vm);
        try { body(vm, win); return 0; }
        finally { win.Close(); }
    });

    private static void Run(MainViewModel vm, string id, object? p = null)
    {
        vm.Registry.Execute(id, p).Should().BeTrue("commande " + id);
        ThemeHotSwitchTests.Flush();
    }

    private static string[] Shown(MainWindow win) => Panels.Where(win.IsPanelShown).ToArray();

    private static LayoutAnchorable[] Anchorables(MainWindow win, string id) =>
        win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Where(a => a.ContentId == id).ToArray();

    [Fact]
    public void Preset_catalog_has_six_embedded_valid_layouts_with_translated_titles()
    {
        LayoutPresets.All.Select(p => p.Id).Should().Equal("epure", "classic", "schematic", "layout", "verification", "wiring");
        LayoutPresets.PanelIds.Should().BeEquivalentTo(Panels);
        foreach (var preset in LayoutPresets.All)
        {
            var xml = LayoutPresets.Xml(preset.Id);
            WorkspaceStore.CheckXml(xml).Should().BeNull(preset.Id);
            foreach (var panel in Panels) xml.Should().Contain($"ContentId=\"{panel}\"", preset.Id + " : chaque panneau a un emplacement");
            Text.Has(preset.TitleKey, Text.French).Should().BeTrue(preset.Id);
        }
        LayoutPresets.All.Select(p => Text.Get(p.TitleKey)).Should().OnlyHaveUniqueItems();
        FluentActions.Invoking(() => LayoutPresets.Xml("inconnu")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Preset_names_are_reserved_and_never_overwritten_while_user_layouts_still_work()
    {
        using var rig = new Rig();
        var store = new WorkspaceStore(Path.Combine(rig.Root, "workspaces"));
        foreach (var name in new[] { "schematic", "Layout", "VERIFICATION", "wiring", "Epure", "CLASSIC" })
            FluentActions.Invoking(() => store.Save(name, LayoutPresets.Xml("schematic"))).Should().Throw<ArgumentException>(name);
        store.List().Should().BeEmpty();
        store.Save("Mon câblage", LayoutPresets.Xml("wiring"));
        store.List().Should().Equal("Mon câblage");
    }

    [Fact]
    public void Every_panel_has_a_translated_command_in_the_window_menu()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in Panels.Select(p => "window.panel." + p).Append("window.workspace.preset"))
        {
            var def = vm.Registry.Find(id);
            def.Should().NotBeNull(id);
            def!.Menu.Should().Be("Fenêtre");
            def.DefaultShortcut.Should().BeNull(id);
            Text.Has("cmd." + id, Text.French).Should().BeTrue(id);
        }
    }

    [Fact]
    public void Commands_without_a_window_warn_instead_of_failing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("window.panel.library").Should().BeTrue();
        vm.Registry.Execute("window.workspace.preset", "wiring").Should().BeTrue();
        ui.Messages.Should().HaveCount(2).And.OnlyContain(m => m.StartsWith("warn:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("schematic", new[] { "explorer", "properties", "library", "preview" })]
    [InlineData("layout", new[] { "explorer", "properties", "library" })]
    [InlineData("verification", new[] { "explorer", "results", "properties" })]
    [InlineData("wiring", new[] { "explorer", "results", "properties" })]
    public void Preset_shows_its_panels_and_views_keeps_folios_and_leaves_the_document_alone(string id, string[] visible)
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        InWindow(rig, ui, (vm, win) =>
        {
            Run(vm, "folio.add");
            var preset = LayoutPresets.Find(id)!;
            int steps = vm.Doc.UndoHistory.Count;
            Run(vm, "window.workspace.preset", id);
            Shown(win).Should().BeEquivalentTo(visible, id);
            foreach (var panel in Panels)
            {
                var a = Anchorables(win, panel).Should().ContainSingle(panel).Which;
                a.Content.Should().NotBeNull(panel);
                a.Title.Should().NotBeNullOrWhiteSpace(panel + " : titre");
                a.CanHide.Should().BeTrue(panel);
                a.CanClose.Should().BeFalse(panel);
            }
            win.Dock.Layout.Descendents().OfType<LayoutDocument>().Should().HaveCount(2, "les folios restent ouverts");
            vm.Doc.UndoHistory.Count.Should().Be(steps);
            if (preset.ExplorerView is { } view) win.ExplorerTabs.SelectedIndex.Should().Be((int)view);
            if (preset.DiagnosticsTab is { } tab) win.ResultsTabs.SelectedIndex.Should().Be(tab);
            ui.LayoutWindows.Should().Be(id == "layout" ? 1 : 0);
            // « diagnostic replié » : bord inférieur, rouvert par la commande
            if (id == "schematic")
            {
                Anchorables(win, "results").Single().IsAutoHidden.Should().BeTrue();
                Run(vm, "window.panel.results");
                win.IsPanelShown("results").Should().BeTrue();
            }
            // tout panneau absent du préréglage reste disponible
            foreach (var panel in Panels.Where(p => !win.IsPanelShown(p)).ToArray())
            {
                Run(vm, "window.panel." + panel);
                win.IsPanelShown(panel).Should().BeTrue(id + " : " + panel);
            }
        });
    }

    [Fact]
    public void Preset_without_parameter_asks_which_one_and_an_unknown_id_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        InWindow(rig, ui, (vm, win) =>
        {
            var before = Shown(win);
            Run(vm, "window.workspace.preset", "inconnu");
            Shown(win).Should().Equal(before);
            ui.FormEdit = fields => fields.Single().Text = Text.Get("layouts.preset.wiring");
            Run(vm, "window.workspace.preset");
            win.ResultsTabs.SelectedIndex.Should().Be(3);
            ui.FormEdit = null;   // annulé
            Run(vm, "window.workspace.preset");
        });
    }

    [Fact]
    public void Panels_still_answer_after_a_layout_was_loaded()
    {
        // défaut : après le chargement d'une disposition, les commandes visaient les anciens objets du XAML (sans effet)
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        InWindow(rig, ui, (vm, win) =>
        {
            win.ApplyLayout(win.CaptureLayout()).Should().BeNull();
            ThemeHotSwitchTests.Flush();
            Anchorables(win, "layers").Single().IsSelected = true;   // au premier plan : la commande masque
            bool layers = win.IsPanelShown("layers");
            Run(vm, "view.layers.panel");
            win.IsPanelShown("layers").Should().Be(!layers, "le panneau des calques réagit encore");
            Run(vm, "window.panel.library");
            win.IsPanelShown("library").Should().BeFalse();
            Run(vm, "symbol.insert");   // sans symbole : montre la bibliothèque
            win.IsPanelShown("library").Should().BeTrue("la bibliothèque demandée réapparaît");
        });
    }

    [Fact]
    public void A_verification_search_result_opens_the_verification_tab_not_the_journal()
    {
        // défaut trouvé : l'index 5 est le Journal, l'onglet « Vérification » est le 4
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            win.ResultsTabs.SelectedIndex = 0;
            vm.ShowVerificationResults();
            ((TabItem)win.ResultsTabs.SelectedItem).Should().Match<TabItem>(t => System.Windows.Automation.AutomationProperties.GetName(t) == Text.Get("reportwindows.006"));
        });
    }

    [Fact]
    public void A_requested_diagnostic_tab_shows_a_hidden_diagnostics_panel()
    {
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            Run(vm, "window.panel.results");
            win.IsPanelShown("results").Should().BeFalse();
            Run(vm, "check.project");
            win.IsPanelShown("results").Should().BeTrue();
        });
    }

    [Fact]
    public void A_panel_omitted_by_a_saved_layout_can_be_shown_again_and_titles_follow_the_current_language()
    {
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            var title = Anchorables(win, "history").Single().Title;
            var doc = System.Xml.Linq.XDocument.Parse(win.CaptureLayout());
            doc.Descendants().Where(e => (string?)e.Attribute("ContentId") == "history").ToList().ForEach(e => e.Remove());
            foreach (var e in doc.Descendants().Where(e => e.Attribute("ContentId") != null))
            {
                e.SetAttributeValue("Title", "ancien titre");
                e.SetAttributeValue("CanHide", "False");   // disposition d'une version précédente
            }
            win.ApplyLayout(doc.ToString()).Should().BeNull();
            ThemeHotSwitchTests.Flush();
            Anchorables(win, "history").Should().BeEmpty();
            Anchorables(win, "explorer").Single().Title.Should().NotBe("ancien titre");
            Anchorables(win, "explorer").Single().CanHide.Should().BeTrue();
            Run(vm, "window.panel.history");
            win.IsPanelShown("history").Should().BeTrue();
            var back = Anchorables(win, "history").Single();
            back.Title.Should().Be(title);
            back.Content.Should().BeSameAs(win.HistoryList is { } list ? Parent<Panels.HistoryPanel>(list) : null);
        });
    }

    private static T? Parent<T>(DependencyObject d) where T : DependencyObject
    {
        for (var c = d; c != null; c = LogicalTreeHelper.GetParent(c) ?? VisualTreeHelper.GetParent(c))
            if (c is T t) return t;
        return null;
    }

    [Fact]
    public void A_user_layout_saved_with_a_hidden_panel_restores_it_hidden()
    {
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            Run(vm, "window.panel.preview");
            Run(vm, "window.workspace.save", "sans aperçu");
            Run(vm, "window.workspace.reset");
            win.IsPanelShown("preview").Should().Be(true);
            Run(vm, "window.workspace.load", "sans aperçu");
            win.IsPanelShown("preview").Should().BeFalse();
            Run(vm, "window.panel.preview");
            win.IsPanelShown("preview").Should().BeTrue();
        });
    }
}
