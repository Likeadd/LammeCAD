using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Mise en route des débutants : préférence d'ouverture, étapes lues dans le projet, zones entourées, fenêtre d'aide.</summary>
[Collection("MainWindow")]
public class GettingStartedUiTests
{
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d!.FullName;
    }

    private static string FrenchHelp => Path.Combine(Root(), "docs", "user", "fr");

    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static IEnumerable<T> All<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    /// <summary>Planche PNG jointe aux résultats du run quand <c>LAMMECAD_SHOTS</c> donne un dossier ; sans effet sinon.</summary>
    internal static void Shot(FrameworkElement root, string name)
    {
        if (Environment.GetEnvironmentVariable("LAMMECAD_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        bmp.Render(root);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
        using var f = File.Create(Path.Combine(dir, name + ".png"));
        png.Save(f);
    }

    [Fact]
    public void Panel_opens_at_startup_until_the_user_opts_out()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.GettingStarted.ShowAtStartup.Should().BeTrue("un débutant n'a encore rien choisi");
        vm.GettingStarted.OpenAtStartup();
        vm.GettingStarted.IsOpen.Should().BeTrue();

        vm.Registry.Execute("help.gettingstarted.toggle").Should().BeTrue();
        vm.GettingStarted.IsOpen.Should().BeFalse();
        vm.GettingStarted.OpenAtStartup();
        vm.GettingStarted.IsOpen.Should().BeTrue("fermer n'est pas désactiver");

        vm.GettingStarted.IsOpen = false;
        vm.GettingStarted.ShowAtStartup = false;
        vm.GettingStarted.OpenAtStartup();
        vm.GettingStarted.IsOpen.Should().BeFalse();
        vm.UiPrefs.PrefBool(PrefKeys.GettingStarted, true).Should().BeFalse("le choix est enregistré");
        vm.Registry.Execute("help.gettingstarted.toggle");
        vm.GettingStarted.IsOpen.Should().BeTrue("le menu Aide le montre toujours");
    }

    [Fact]
    public void Steps_follow_the_project_and_come_back_when_undone()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var gs = vm.GettingStarted;
        gs.IsOpen = true;
        gs.Steps.Single(s => s.IsCurrent).Item.Key.Should().Be("gs.step.symbol", "le folio du projet existe déjà");

        vm.AddSymbol(vm.ActiveFolio!.FolioId, 100, 80);
        vm.AddSymbol(vm.ActiveFolio!.FolioId, 100, 140);
        gs.Steps[1].IsDone.Should().BeTrue();
        gs.Steps.Count(s => s.IsCurrent).Should().Be(1);

        while (vm.Doc.All<SymbolInstance>().Any()) vm.Doc.Undo();
        gs.Steps[1].IsDone.Should().BeFalse();
        gs.Steps[1].IsCurrent.Should().BeTrue();

        // commande indisponible : un message, jamais un bouton muet
        int messages = ui.Messages.Count;
        gs.Run(new GettingStartedItem("gs.auto.sim", "commande.absente"));
        ui.Messages.Should().HaveCount(messages + 1);
        gs.OpenSettings("draw");
        ui.SettingsSection.Should().Be("draw");
    }

    [Fact]
    public void Every_button_of_the_panel_targets_a_known_command_or_section()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var item in GettingStarted.Steps.Concat(GettingStarted.Automations)) vm.Registry.Find(item.CommandId).Should().NotBeNull(item.CommandId);
        var sections = new SettingsViewModel(vm).Sections.Select(s => s.Id).ToList();
        sections.Should().Contain(GettingStarted.Settings);
    }

    [Fact]
    public void Panel_pushes_the_drawing_and_frames_the_areas_of_the_window() => StaHost.Run(() =>
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(ElectricalScene.Catalog());
        var win = ThemeHotSwitchTests.Show(vm, 1366, 768);
        try
        {
            vm.Registry.Execute("view.interface.set", "epure");   // la disposition est appliquée par la fenêtre
            ThemeHotSwitchTests.Flush();
            double before = win.DockFrame.ActualWidth;
            vm.GettingStarted.IsOpen = true;
            ThemeHotSwitchTests.Flush();
            var panel = win.GettingStartedContent!;
            win.DockFrame.ActualWidth.Should().BeLessThan(before - 300, "le panneau pousse la zone de dessin au lieu de la recouvrir");
            Shot((FrameworkElement)win.Content, "mise-en-route-dessiner");

            foreach (var zone in GettingStarted.Zones)
            {
                win.FrameZone(zone).Should().BeTrue(zone);
                win.IsZoneFramed.Should().BeTrue(zone);
            }
            win.FrameZone(null).Should().BeTrue();   // le premier onglet est déjà choisi : il ne retirerait pas le cadre
            for (int tab = 0; tab < panel.Tabs.Items.Count; tab++)
            {
                panel.Tabs.SelectedIndex = tab;
                win.IsZoneFramed.Should().BeFalse("changer d'onglet retire le cadre");
                ThemeHotSwitchTests.Flush();
                All<Button>(panel).Should().OnlyContain(b => System.Windows.Automation.AutomationProperties.GetName(b).Length > 0 || b.Content is string);
                if (tab == 1) Click(All<Button>(panel).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == Text.Get("gs.zone.dock")));
                ThemeHotSwitchTests.Flush();
                Shot((FrameworkElement)VisualTreeHelper.GetChild(win, 0), "mise-en-route-onglet-" + (tab + 1));
            }

            panel.HideAtStartup.IsChecked = true;
            panel.HideAtStartup.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            vm.GettingStarted.ShowAtStartup.Should().BeFalse();
            vm.GettingStarted.IsOpen = false;
            ThemeHotSwitchTests.Flush();
            win.GettingStartedContent.Should().BeNull();
            win.DockFrame.ActualWidth.Should().BeApproximately(before, 1);
        }
        finally { win.Close(); }
        return 0;
    });

    [Fact]
    public void Help_window_opens_pages_follows_links_and_searches() => StaHost.Run(() =>
    {
        ChromeResources.Apply(new Rig().Vm().Tokens);
        var opened = new List<string>();
        var w = new HelpWindow(FrenchHelp, opened.Add) { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        w.Show();
        try
        {
            w.Pages.Items.Count.Should().Be(Directory.GetFiles(FrenchHelp, "*.md").Length);
            w.Open("premiers-pas.md").Should().BeTrue();
            ThemeHotSwitchTests.Flush();
            new TextRange(w.Document!.ContentStart, w.Document.ContentEnd).Text.Should().Contain("Ne plus afficher à l'ouverture").And.NotContain("**");
            Shot((FrameworkElement)VisualTreeHelper.GetChild(w, 0), "aide-premiers-pas");

            w.Follow("dessin-rapide.md#ancre");
            w.CurrentPage.Should().Be("dessin-rapide.md");
            w.Follow("..\\..\\secret.txt");
            w.Follow("file:///c:/windows/system32/calc.exe");
            w.CurrentPage.Should().Be("dessin-rapide.md");
            opened.Should().BeEmpty("ni fichier local ni chemin hors de l'aide");
            w.Follow("https://example.org/");
            opened.Should().Equal("https://example.org/");

            w.Search.Text = "bobine contact";
            w.Pages.Items.Count.Should().BeInRange(1, 15);
            w.Search.Text = "motintrouvablexyz";
            w.Pages.Items.Count.Should().Be(0);
            foreach (var page in Directory.GetFiles(FrenchHelp, "*.md")) w.Open(Path.GetFileName(page)).Should().BeTrue(page);
        }
        finally { w.Close(); }
        return 0;
    });
}
