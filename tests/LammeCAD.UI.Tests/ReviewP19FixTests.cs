using System.Windows.Controls;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.UI.Tests.Redesign;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Corrections de la revue P19 (docs/reviews/review-p19.md) côté interface : répétition, chemins importés, en-tête d'import, éditeur, Échap du panneau volant.</summary>
[Collection("MainWindow")]
public class ReviewP19FixTests
{
    /// <summary>I6 : « Répéter » ne rejoue que des outils de dessin / d'insertion et la duplication.</summary>
    [Theory]
    [InlineData("draw.wire", true)]
    [InlineData("draw.line", true)]
    [InlineData("symbol.insert", true)]
    [InlineData("symbol.last", true)]
    [InlineData("symbol.recent.3", true)]
    [InlineData("edit.duplicate", true)]
    [InlineData("draw.select", false)]
    [InlineData("catalog.delete", false)]
    [InlineData("catalog.duplicate", false)]
    [InlineData("catalog.starter", false)]
    [InlineData("tag.auto", false)]
    [InlineData("folio.delete", false)]
    [InlineData("folio.renumber", false)]
    [InlineData("layer.delete", false)]
    [InlineData("edit.delete", false)]
    [InlineData("file.save", false)]
    [InlineData("settings.open", false)]
    [InlineData("library.update", false)]
    public void Only_drawing_and_insertion_commands_are_repeatable(string id, bool repeatable) =>
        MainViewModel.IsRepeatable(id).Should().Be(repeatable);

    [Fact]
    public void Enter_after_a_global_command_repeats_the_last_drawing_tool_not_the_global_command()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("draw.wire").Should().BeTrue();
        vm.ActiveFolio!.ExitTool();
        vm.Registry.Execute("tag.auto").Should().BeTrue();
        vm.Registry.Execute("folio.renumber").Should().BeTrue();
        vm.LastRepeatableCommand.Should().Be("draw.wire");
        vm.HandleKey("Enter", KeyFocus.Canvas).Should().BeTrue();
        vm.ActiveFolio.Tool.Should().BeOfType<WireTool>();
    }

    /// <summary>I7 : un dossier par défaut importé n'est jamais un chemin réseau, un périphérique ni un chemin relatif au lecteur.</summary>
    [Theory]
    [InlineData(@"C:\Projets", true)]
    [InlineData(@"d:/plans", true)]
    [InlineData(@"\\hote\partage", false)]
    [InlineData(@"//hote/partage", false)]
    [InlineData(@"\\.\PhysicalDrive0", false)]
    [InlineData(@"\\?\C:\Projets", false)]
    [InlineData(@"\\?\UNC\hote\partage", false)]
    [InlineData(@"C:dossier", false)]
    [InlineData(@"\dossier", false)]
    [InlineData(@"C:\a:flux", false)]
    [InlineData(@"dossier", false)]
    [InlineData("", false)]
    public void Default_directory_must_be_a_local_absolute_path(string path, bool ok)
    {
        LocalPaths.IsLocalAbsolute(path).Should().Be(ok);
        using var rig = new Rig();
        var settings = new SettingsViewModel(rig.Vm());
        if (path.Length > 0) settings.Set("files.defaultdir", path).Should().Be(ok);
    }

    [Fact]
    public void An_imported_network_directory_is_refused_and_a_stored_one_is_never_probed()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var settings = new SettingsViewModel(vm);
        var r = settings.Import("{\"format\":\"lammecad-settings\",\"version\":1,\"settings\":{\"files.defaultdir\":\"\\\\\\\\attaquant\\\\partage\",\"draw.ortho\":true}}");
        r.Error.Should().BeNull();
        r.Invalid.Should().Equal("files.defaultdir");
        r.Applied.Should().Be(1);
        // valeur déjà enregistrée (fichier modifié à la main) : écartée sans accès réseau
        vm.StorePreference(PrefKeys.DefaultDir, @"\\attaquant\partage");
        vm.ApplyDefaultDirectory();
        ui.DefaultDirectory.Should().BeNull();
    }

    /// <summary>M6 : l'en-tête d'un fichier de paramètres, s'il est présent, doit être celui d'un export LammeCAD version 1.</summary>
    [Theory]
    [InlineData("{\"format\":\"autre\",\"settings\":{\"draw.ortho\":true}}", false)]
    [InlineData("{\"format\":\"lammecad-settings\",\"version\":2,\"settings\":{\"draw.ortho\":true}}", false)]
    [InlineData("{\"format\":\"lammecad-settings\",\"version\":\"1\",\"settings\":{\"draw.ortho\":true}}", false)]
    [InlineData("{\"format\":7,\"settings\":{\"draw.ortho\":true}}", false)]
    [InlineData("{\"format\":\"lammecad-settings\",\"version\":1,\"settings\":{\"draw.ortho\":true}}", true)]
    [InlineData("{\"settings\":{\"draw.ortho\":true}}", true)]
    public void Settings_import_checks_the_format_and_version(string json, bool accepted)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var r = new SettingsViewModel(vm).Import(json);
        (r.Error == null).Should().Be(accepted);
        vm.OrthoMode.Should().Be(accepted);
    }

    /// <summary>I4 : dans l'éditeur, un raccourci universel ne change qu'après confirmation explicite ; le bilan d'import liste refus et conflits.</summary>
    [Fact]
    public void The_editor_asks_before_touching_a_universal_shortcut_and_the_import_report_lists_refusals()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ed = new ShortcutEditorViewModel(vm.Registry);
        ed.Capture("edit.delete", "Ctrl+C").Should().BeFalse();
        ed.Pending.Should().NotBeNull();
        ed.Pending!.Protected.Should().BeTrue();
        vm.Registry.CommandFor("Ctrl+C").Should().Be("edit.copy");
        ed.CancelPending();
        vm.Registry.CommandFor("Ctrl+C").Should().Be("edit.copy");
        ed.Clear("edit.copy");
        ed.Pending!.Protected.Should().BeTrue();
        vm.Registry.ShortcutOf("edit.copy").Should().Be("Ctrl+C");
        ed.ConfirmReplace().Should().BeTrue();
        vm.Registry.ShortcutOf("edit.copy").Should().BeNull("confirmé");
        vm.Registry.ResetShortcuts();

        ed.Import("{\"edit.copy\":42,\"edit.delete\":\"Ctrl+C\",\"draw.text\":\"W\"}").Should().BeTrue();
        ed.Status.Should().Contain("edit.copy").And.Contain("edit.delete").And.Contain("draw.text");
        vm.Registry.CommandFor("Ctrl+C").Should().Be("edit.copy");
        vm.Registry.CommandFor("W").Should().Be("draw.wire");
    }

    /// <summary>Échap dans un champ de recherche non vide du panneau volant efface le texte ; un second Échap ferme le panneau.</summary>
    [Fact]
    public void Escape_in_a_filled_flyout_search_clears_it_then_closes_the_flyout()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(interfaceMode: "epure");
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                vm.Chrome.Open("symbols").Should().BeTrue();
                ThemeHotSwitchTests.Flush();
                var box = UserJourneyTests.Descendants<TextBox>(win.Flyout).First(t => t.IsVisible && !t.IsReadOnly);
                box.Focus();
                box.Text = "lampe";
                Keys.Press(win, "Escape", box).Handled.Should().BeTrue();
                ThemeHotSwitchTests.Flush();
                box.Text.Should().BeEmpty();
                vm.Chrome.IsFlyoutOpen.Should().BeTrue("le premier Échap efface seulement");
                Keys.Press(win, "Escape", box).Handled.Should().BeTrue();
                ThemeHotSwitchTests.Flush();
                vm.Chrome.IsFlyoutOpen.Should().BeFalse();
                return 0;
            }
            finally { win.Close(); }
        });
    }
}
