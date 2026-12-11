using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Apparence des folios : palette, couleurs une à une et cartouche du projet, en une étape d'annulation.</summary>
public class FolioAppearanceUiTests
{
    private static MainViewModel Vm(Rig rig, FakeUi ui) => new(new MainViewModelOptions
    {
        SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
        Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
        CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
    });

    [Fact]
    public void Palette_colors_and_title_block_are_applied_and_undone_in_one_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        try
        {
            var before = vm.Doc.Info!.Settings;
            var colors = new Dictionary<string, string> { ["theme.accent"] = "#123456", ["theme.grid"] = "défaut", ["theme.label"] = DrawingThemes.FormatColor(DrawingThemes.Find("orange")!.Label) };
            vm.Registry.Execute("folio.appearance", new FolioAppearanceArgs("orange", "full", colors)).Should().BeTrue();

            var s = vm.Doc.Info!.Settings;
            s[DrawingThemes.PresetKey].Should().Be("orange");
            s["theme.accent"].Should().Be("#123456");
            s.ContainsKey("theme.grid").Should().BeFalse();
            s.ContainsKey("theme.label").Should().BeFalse("une couleur égale à celle de la palette n'est pas une surcharge");
            s[TitleBlocks.SettingTemplate].Should().Be("full");
            DrawingThemes.Of(vm.Doc.Info).Accent.Should().Be(0xFF123456u);

            vm.Registry.Execute("edit.undo").Should().BeTrue();
            vm.Doc.Info!.Settings.Should().BeEquivalentTo(before);
        }
        finally { vm.Shutdown(); }
    }

    [Fact]
    public void A_new_project_uses_the_minimal_title_block_and_the_green_palette()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi());
        try
        {
            vm.Registry.Execute("file.new").Should().BeTrue();
            DrawingThemes.Of(vm.Doc.Info).Should().Be(DrawingThemes.Green);
            TitleBlocks.Resolve(vm.Doc.Info).Should().Be(TitleBlocks.Minimal);
        }
        finally { vm.Shutdown(); }
    }

    [Fact]
    public void Invalid_color_or_palette_changes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        try
        {
            var before = vm.Doc.Info!.Settings;
            vm.Registry.Execute("folio.appearance", new FolioAppearanceArgs("bleu", null, new Dictionary<string, string> { ["theme.accent"] = "bleu ciel" }));
            vm.Registry.Execute("folio.appearance", new FolioAppearanceArgs("inconnue"));
            vm.Registry.Execute("folio.appearance", new FolioAppearanceArgs("bleu", "pas-un-cartouche"));
            vm.Doc.Info!.Settings.Should().BeEquivalentTo(before);
        }
        finally { vm.Shutdown(); }
    }
}
