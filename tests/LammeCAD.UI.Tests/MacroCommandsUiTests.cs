using System.Globalization;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using LammeCAD.UI;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Spec 20 § 6 : commandes <c>macro.*</c>, raccourci, panneau Macros (recherche, favoris, lecture seule), pose au clic et par glisser-déposer.</summary>
public class MacroCommandsUiTests
{
    private static readonly string[] Ids = { "macro.create", "macro.insert", "macro.edit", "macro.rename", "macro.delete", "macro.import", "macro.export" };
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null, string mode = "classic")
    {
        var vm = rig.Vm(ui, interfaceMode: mode);
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    private static void Click(FolioViewModel f, double x, double y)
    {
        f.PointerMove(new Point2(x, y), ModifierKeys.None);
        f.PointerDown(new Point2(x, y), ModifierKeys.None);
        f.PointerUp(new Point2(x, y), ModifierKeys.None);
    }

    [Fact]
    public void Commands_are_in_the_insertion_menu_with_both_languages_and_a_free_unprotected_shortcut()
    {
        using var rig = new Rig();
        var reg = Vm(rig).Registry;
        foreach (var id in Ids)
        {
            var d = reg.Find(id);
            d.Should().NotBeNull(id);
            d!.Menu.Should().Be("Insertion");
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("fr")).Should().NotBe("cmd." + id);
        }
        reg.Find("macro.insert")!.DefaultShortcut.Should().Be(MainViewModel.MacroInsertShortcut);
        ShortcutRules.TryParse(MainViewModel.MacroInsertShortcut, out var canonical).Should().BeTrue();
        reg.All.Where(c => c.Id != "macro.insert" && reg.ShortcutOf(c.Id) is { } s && ShortcutRules.TryParse(s, out var other) && other == canonical)
            .Should().BeEmpty("aucune autre commande ne porte Ctrl+Maj+M");
        ShortcutRules.TouchesProtected("macro.insert", canonical, null).Should().BeFalse();
        ShortcutRules.IsBare(canonical).Should().BeFalse();
        ShortcutRules.ToolKeys.Should().NotContainKey(canonical);
        ShortcutRules.ReservedReason(canonical, "macro.insert").Should().BeNull();
        ContextToolbarCatalog.ForFloating("select").Should().Contain("macro.create", "mini-barre de la sélection");
        RailCatalog.Find("macros")!.List.Should().Be(RailLists.Macros);
    }

    [Fact]
    public void Panel_lists_the_starters_searches_without_accents_and_keeps_favourites_first()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Macros.Items.Should().HaveCount(StarterMacros.All.Count).And.OnlyContain(i => i.IsStarter);
        vm.Macros.SearchText = "arret";
        vm.Macros.Items.Select(i => i.Name).Should().Contain(StarterMacros.EmergencyStop).And.Contain(StarterMacros.StartStop);
        vm.Macros.SearchText = "";
        vm.Macros.ToggleFavorite(StarterMacros.Supply24V);
        vm.Macros.Items[0].Name.Should().Be(StarterMacros.Supply24V);
        vm.Macros.Items[0].IsFavorite.Should().BeTrue();
        vm.UiPrefs.MacroFavorites.Should().Equal(StarterMacros.Supply24V);
        vm.Macros.FavoritesOnly = true;
        vm.Macros.Items.Should().ContainSingle();
        StaHost.Run(() => vm.Macros.Items[0].Thumbnail != null).Should().BeTrue("vignette générée");
    }

    [Fact]
    public void Insert_with_values_poses_the_macro_in_one_click_and_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.DirectStarter, new Dictionary<string, string> { ["DEPART"] = "Pompe" })).Should().BeTrue();
        f.Tool.Should().BeOfType<PasteTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps);
        Click(f, 60, 60);
        f.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoHistory.Should().HaveCount(steps + 1);
        vm.Doc.UndoName.Should().Be(MacroService.InsertionName(StarterMacros.Find(StarterMacros.DirectStarter)!));
        vm.Doc.All<Component>().Select(c => c.Tag).Should().Contain(new[] { "-Q1", "-KM1", "-M1" }, "projet neuf : gabarit -{L}{N}");
        vm.Doc.All<TerminalStrip>().Single().Tag.Should().Be("-X1");
        vm.Doc.All<Cable>().Single().Tag.Should().Be("-W1");
        vm.Doc.All<TextItem>().Select(t => t.Text).Should().Contain("Pompe");
        f.Selection.Count.Should().BeGreaterThan(0, "la sélection devient la macro posée");
        vm.Doc.Undo();
        vm.Doc.All<Component>().Should().BeEmpty();
    }

    [Fact]
    public void Insert_without_values_asks_them_in_a_form_and_cancel_poses_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight));
        f.Tool.Should().BeOfType<SelectTool>("formulaire annulé");
        ui.FormEdit = fields => FakeUi.Fill(fields, "Libellé du voyant", "Défaut");
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight));
        Click(f, 100, 60);
        vm.Doc.All<TextItem>().Select(t => t.Text).Should().Contain("Défaut");
    }

    [Fact]
    public void Insert_without_argument_opens_the_macros_space_or_window()
    {
        using var rig = new Rig();
        var classic = Vm(rig);
        int opened = 0;
        classic.MacroWindowOpener = _ => opened++;
        classic.Registry.Execute("macro.insert").Should().BeTrue();
        opened.Should().Be(1);
        var epure = Vm(rig, mode: "epure");
        epure.Registry.Execute("macro.insert").Should().BeTrue();
        epure.Chrome.OpenSpaceId.Should().Be("macros");
    }

    [Fact]
    public void Drag_and_drop_of_a_macro_poses_it_at_the_drop_point()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        f.BeginMacroDrag("inconnue").Should().BeFalse();
        f.BeginMacroDrag(StarterMacros.EmergencyStop).Should().BeTrue();
        f.IsDraggingSymbol.Should().BeTrue();
        f.DragSymbol(new Point2(80, 80), ModifierKeys.None);
        f.DropSymbol(new Point2(80, 80), ModifierKeys.None).Should().BeTrue();
        f.Tool.Should().BeOfType<SelectTool>();
        vm.Doc.UndoHistory.Should().ContainSingle();
        vm.Doc.All<SymbolInstance>().Should().Contain(s => s.SymbolKey == "iec.ctrl.estop" && s.Position == new Point2(80, 100));
        MacroPanelData(StarterMacros.EmergencyStop).GetData(DragFormats.MacroName).Should().Be(StarterMacros.EmergencyStop);
    }

    [Fact]
    public void Macros_space_of_the_rail_shows_the_panel_with_its_tiles()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = Vm(rig, mode: "epure");
            var win = ThemeHotSwitchTests.Show(vm, 1366, 768);
            try
            {
                vm.Registry.Execute("window.space.toggle", "macros").Should().BeTrue();
                ThemeHotSwitchTests.Flush();
                win.Flyout.MacroPanelInstance.Should().NotBeNull();
                win.Flyout.TileButtons.Should().HaveCount(2);
                win.Flyout.MacroPanelInstance!.MacroList.Items.Count.Should().Be(StarterMacros.All.Count);
                win.Rail.SpaceButtons.Should().HaveCount(RailCatalog.Spaces.Count);
            }
            finally { win.Close(); }
            return 0;
        });
    }

    private static System.Windows.DataObject MacroPanelData(string name) => StaHost.Run(() => LammeCAD.UI.Panels.MacroPanel.DragData(name));

    [Fact]
    public void Create_edit_rename_export_import_and_delete_a_user_macro_while_starters_stay_read_only()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight, new Dictionary<string, string>()));
        Click(f, 50, 50);
        f.Selection.Set(vm.Doc.All<FolioEntity>().Select(e => e.Id));
        int rev = vm.Doc.Revision;

        vm.Registry.Execute("macro.create", new MacroCreateArgs("Mon voyant", "Signalisation", "copie")).Should().BeTrue();
        vm.Doc.Revision.Should().Be(rev, "créer une macro ne modifie pas le projet");
        Directory.GetFiles(Path.Combine(rig.Root, "macros"), "*.vmacro").Should().ContainSingle();
        vm.Macros.Items.Should().Contain(i => i.Name == "Mon voyant" && !i.IsStarter);

        vm.Registry.Execute("macro.edit", new MacroEditArgs("Mon voyant", Category: "Voyants", RenumberTags: false));
        vm.MacroStore.Load("Mon voyant").Value!.Header.Should().Match<LammeCAD.Domain.Macros.MacroHeader>(h => h.Category == "Voyants" && !h.RenumberTags);
        vm.Registry.Execute("macro.rename", new MacroFileArgs("Mon voyant", "Voyant vert"));
        vm.MacroStore.List().Select(h => h.Name).Should().Equal("Voyant vert");
        var file = Path.Combine(rig.Root, "voyant.vmacro");
        vm.Registry.Execute("macro.export", new MacroFileArgs("Voyant vert", file));
        File.Exists(file).Should().BeTrue();
        vm.Registry.Execute("macro.delete", new MacroFileArgs("Voyant vert", Confirmed: true));
        vm.MacroStore.List().Should().BeEmpty();
        vm.Registry.Execute("macro.import", new MacroFileArgs(Target: file));
        vm.MacroStore.List().Select(h => h.Name).Should().Equal("Voyant vert");

        var ui = (FakeUi)vm.Ui;
        vm.Registry.Execute("macro.delete", new MacroFileArgs(StarterMacros.Supply24V, Confirmed: true));
        ui.Messages.Should().Contain(m => m.Contains("lecture seule"));
        vm.Macros.Items.Should().Contain(i => i.Name == StarterMacros.Supply24V);
        vm.Registry.Execute("macro.export", new MacroFileArgs(StarterMacros.Supply24V, Path.Combine(rig.Root, "alim.vmacro")));
        File.Exists(Path.Combine(rig.Root, "alim.vmacro")).Should().BeTrue("une macro de départ s'exporte");
    }

    [Fact]
    public void New_projects_get_the_iec_template_and_opened_projects_keep_theirs()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Doc.Info!.Settings[TagSettings.TemplateKey].Should().Be(TagSettings.NewProjectTemplate);
        var old = LammeCAD.Application.Documents.ProjectDocument.CreateNew("ancien");
        var path = rig.Project("ancien.vcad");
        LammeCAD.Infrastructure.Persistence.ProjectStore.Save(old, path);
        vm.Registry.Execute("file.open", path).Should().BeTrue();
        vm.Doc.Info!.Settings.ContainsKey(TagSettings.TemplateKey).Should().BeFalse("projet existant inchangé");
    }
}
