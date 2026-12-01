using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Revue P18 L7-h : échec d'une disposition, panneau en onglet non sélectionné, nom réservé, <c>ContentId</c> en double.</summary>
[Collection("MainWindow")]
public class ReviewL7hTests
{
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

    private static LayoutAnchorable[] Anchorables(MainWindow win, string id) =>
        win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Where(a => a.ContentId == id).ToArray();

    private static object[] Folios(MainWindow win) => win.Dock.Layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).ToArray();

    [Theory]
    [InlineData("<LayoutRoot><RootPanel Orientation=\"Diagonal\"/></LayoutRoot>")]
    [InlineData("<LayoutRoot><RootPanel Orientation=\"Horizontal\"><LayoutAnchorablePane DockWidth=\"abc\"><LayoutAnchorable ContentId=\"explorer\"/></LayoutAnchorablePane></RootPanel></LayoutRoot>")]
    public void A_layout_refused_by_the_docking_library_keeps_every_folio_tab_and_panel(string xml)
    {
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            Run(vm, "folio.add");
            WorkspaceStore.CheckXml(xml).Should().BeNull("le contrôle préalable laisse passer ce fichier");
            var folios = Folios(win);
            folios.Should().HaveCount(2);

            win.ApplyLayout(xml).Should().NotBeNullOrEmpty();
            ThemeHotSwitchTests.Flush();

            Folios(win).Should().BeEquivalentTo(folios);
            Anchorables(win, "explorer").Should().ContainSingle();
            win.Dock.ActiveContent.Should().BeSameAs(vm.ActiveFolio);
        });
    }

    [Fact]
    public void The_panel_command_activates_a_background_tab_instead_of_hiding_it()
    {
        using var rig = new Rig();
        InWindow(rig, new FakeUi { YesNoCancel = false }, (vm, win) =>
        {
            LayoutAnchorable Layers() => Anchorables(win, "layers").Single();
            Anchorables(win, "history").Single().IsSelected = true;
            ThemeHotSwitchTests.Flush();
            Layers().IsSelected.Should().BeFalse("Calques partage le volet de l'Historique");

            Run(vm, "window.panel.layers");
            win.IsPanelShown("layers").Should().BeTrue();
            Layers().IsSelected.Should().BeTrue();
            win.IsPanelShown("history").Should().BeTrue();

            Run(vm, "window.panel.layers");   // au premier plan : la commande masque
            win.IsPanelShown("layers").Should().BeFalse();
        });
    }

    [Fact]
    public void Saving_under_a_reserved_name_warns_without_error_or_question_and_an_old_file_is_reported_on_load()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        InWindow(rig, ui, (vm, win) =>
        {
            var refused = "warn: " + Text.Get("layouts.name.preset");
            ui.Messages.Clear();
            Run(vm, "window.workspace.save", "Schematic");
            ui.Messages.Should().Equal(refused);
            vm.Workspaces.List().Should().BeEmpty();

            // fichier d'une version antérieure : enregistré sous un autre nom puis renommé
            Run(vm, "window.workspace.save", "ancien");
            var file = Directory.GetFiles(rig.Root, "ancien.layout.xml", SearchOption.AllDirectories).Single();
            File.Move(file, Path.Combine(Path.GetDirectoryName(file)!, "schematic.layout.xml"));

            int questions = ui.Questions;
            ui.Messages.Clear();
            Run(vm, "window.workspace.save", "schematic");
            ui.Messages.Should().Equal(refused);
            ui.Questions.Should().Be(questions, "aucune confirmation d'écrasement pour un nom refusé");

            ui.Messages.Clear();
            Run(vm, "window.workspace.load", "schematic");
            ui.Messages.Should().Equal("warn: " + Text.Format("layouts.name.legacy", "schematic"));
        });
    }

    private static string WithSecondExplorer(string xml)
    {
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var other = doc.Descendants().First(e => (string?)e.Attribute("ContentId") == "properties");
        other.Parent!.Add(new System.Xml.Linq.XElement(doc.Descendants().First(e => (string?)e.Attribute("ContentId") == "explorer")));
        return doc.ToString();
    }

    [Fact]
    public void A_duplicated_content_id_in_the_last_layout_does_not_crash_startup()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(new FakeUi { YesNoCancel = false });
            var first = ThemeHotSwitchTests.Show(vm);
            string xml;
            try { xml = WithSecondExplorer(first.CaptureLayout()); }
            finally { first.Close(); }
            vm.Workspaces.SaveLast(xml);

            var again = rig.Vm(new FakeUi { YesNoCancel = false });
            var win = ThemeHotSwitchTests.Show(again);
            try
            {
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                Anchorables(win, "explorer").Should().ContainSingle();
                Anchorables(win, "properties").Should().ContainSingle();
            }
            finally { win.Close(); }
            return 0;
        });
    }
}
