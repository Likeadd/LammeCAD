using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P16/L6-d : modèle de la fenêtre « Apparence » sans écran : brouillon = aperçu, Annuler exact, refus de contraste, thèmes par les commandes, aucun ChangeSet.</summary>
public class AppearanceViewModelTests
{
    private static readonly string[] Fonts = { "Segoe UI", "Consolas", "Arial" };

    private static (Rig Rig, FakeUi Ui, MainViewModel Vm, AppearanceViewModel Dlg) Open()
    {
        var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        return (rig, ui, vm, new AppearanceViewModel(vm, Fonts));
    }

    private static bool UiJsonExists(Rig rig) => File.Exists(UiSettings.FilePath(rig.UiDir));

    // ---------- commande et raccourci ----------

    [Fact]
    public void Open_command_asks_the_ui_for_the_window_and_its_shortcut_is_free()
    {
        using var rig = new Rig();
        var ui = new FakeUi(); var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.open").Should().BeTrue();
        ui.AppearanceWindows.Should().Be(1);
        vm.Registry.Find("appearance.open")!.Menu.Should().Be("Affichage");
        var shortcut = vm.Registry.ShortcutOf("appearance.open");
        shortcut.Should().Be("Ctrl+Shift+OemComma");
        vm.Registry.All.Count(d => CommandRegistryNormalize(vm.Registry.ShortcutOf(d.Id)) == CommandRegistryNormalize(shortcut)).Should().Be(1, "aucun conflit de raccourci");
        vm.Registry.Title("appearance.open").Should().Be(Text.Get("cmd.appearance.open"));
    }

    private static string? CommandRegistryNormalize(string? s) => LammeCAD.Application.Commands.CommandRegistry.Normalize(s);

    // ---------- état, aperçu, annulation exacte ----------

    [Fact]
    public void Starts_on_the_current_appearance()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.Snapshot.Should().Be(vm.Appearance);
            dlg.Draft.Should().Be(vm.Appearance);
            dlg.CanOk.Should().BeTrue();
            dlg.Committed.Should().BeFalse();
            dlg.ThemeNames.Should().Contain(new[] { "Clair", "Sombre" });
        }
    }

    [Fact]
    public void Every_edit_previews_immediately_without_writing_ui_json()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            int notified = 0; vm.ThemeChanged += () => notified++;
            dlg.Mode = ThemeMode.Dark;
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            vm.IsDark.Should().BeTrue();
            notified.Should().BeGreaterThan(0, "la fenêtre principale est notifiée");
            dlg.TrySetAccent("#C04000").Should().BeTrue();
            dlg.FontSize = 14; dlg.Scale = 1.25; dlg.CornerRadius = 4; dlg.Density = Density.Compact; dlg.Icons = IconStyle.Bold;
            var i = vm.Appearance.Interface;
            (i.Accent, i.FontSize, i.Scale, i.CornerRadius, i.Density, i.Icons).Should().Be((new RgbColor(0xC0, 0x40, 0x00), 14.0, 1.25, 4.0, Density.Compact, IconStyle.Bold));
            vm.Tokens.Accent.Should().Be(new RgbColor(0xC0, 0x40, 0x00));
            UiJsonExists(rig).Should().BeFalse("l'aperçu n'enregistre rien");
        }
    }

    [Fact]
    public void Folio_palette_change_reaches_the_render_theme_and_the_preview()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var before = vm.Options.Theme;
            dlg.SetFolioSource("mono-white-on-black").Should().BeTrue();
            dlg.FolioTheme.Should().NotBe(before);
            dlg.FolioTheme.Should().BeSameAs(vm.Options.Theme);
            dlg.FolioSourceId.Should().Be("mono-white-on-black");
        }
    }

    [Fact]
    public void Cancel_restores_exactly_the_previous_state_and_writes_nothing()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            vm.Registry.Execute("folio.add");
            var theme = vm.Options.Theme; var mode = vm.ActiveThemeMode; var rev = vm.Doc.Revision; var undo = vm.Doc.UndoName; var dirty = vm.Doc.IsDirty;
            var snapshot = vm.Appearance;
            dlg.Mode = ThemeMode.HighContrast;
            dlg.TrySetAccent("#C04000"); dlg.FontFamily = "Consolas"; dlg.Scale = 1.5;
            dlg.SetFolioSource("mono-white-on-black"); dlg.TrySetRoleColor(FolioRole.Wire, "#FFAA00");
            vm.Appearance.Should().NotBe(snapshot);
            dlg.Cancel();
            vm.Appearance.Should().Be(snapshot);
            vm.ActiveThemeMode.Should().Be(mode);
            vm.Options.Theme.Should().Be(theme);
            vm.Tokens.Should().Be(AppearanceComposer.Tokens(snapshot, mode));
            vm.Doc.Revision.Should().Be(rev); vm.Doc.UndoName.Should().Be(undo); vm.Doc.IsDirty.Should().Be(dirty);
            UiJsonExists(rig).Should().BeFalse();
            dlg.IsClosed.Should().BeTrue();
        }
    }

    [Fact]
    public void Cancel_restores_a_customised_starting_point_not_the_default()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", "dark");
        vm.Registry.Execute("appearance.folio.color", "wire #FF8800");
        var start = vm.Appearance;
        var json = File.ReadAllText(UiSettings.FilePath(rig.UiDir));
        var dlg = new AppearanceViewModel(vm, Fonts);
        dlg.Reset(); dlg.Mode = ThemeMode.Monochrome;
        dlg.Cancel();
        vm.Appearance.Should().Be(start);
        File.ReadAllText(UiSettings.FilePath(rig.UiDir)).Should().Be(json);
    }

    [Fact]
    public void Edits_after_cancel_are_ignored_and_cancel_is_idempotent()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var snapshot = vm.Appearance;
            dlg.Cancel(); dlg.Cancel();
            dlg.Mode = ThemeMode.Dark;
            vm.Appearance.Should().Be(snapshot);
            dlg.Ok().Should().BeFalse();
        }
    }

    [Fact]
    public void Ok_saves_ui_json_and_the_next_start_reads_it_back()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.Mode = ThemeMode.Dark; dlg.TrySetAccent("#2D7FF9"); dlg.Scale = 1.2; dlg.TrySetRoleColor(FolioRole.Wire, "#5A86FF");
            var draft = dlg.Draft;
            dlg.Ok().Should().BeTrue();
            dlg.Committed.Should().BeTrue();
            UiJsonExists(rig).Should().BeTrue();
            UiSettings.Load(rig.UiDir).Appearance.Should().Be(draft);
            dlg.Cancel();
            vm.Appearance.Should().Be(draft, "Annuler après OK ne défait rien");
        }
    }

    [Fact]
    public void Ok_without_change_does_not_rewrite_ui_json()
    {
        var (rig, _, _, dlg) = Open();
        using (rig)
        {
            dlg.Ok().Should().BeTrue();
            UiJsonExists(rig).Should().BeFalse();
        }
    }

    [Fact]
    public void A4_the_window_writes_no_changeset_and_ctrl_z_does_not_undo_it()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            vm.Registry.Execute("folio.add");
            var rev = vm.Doc.Revision; var undo = vm.Doc.UndoName; var dirty = vm.Doc.IsDirty;
            dlg.Mode = ThemeMode.Dark; dlg.TrySetAccent("#C04000"); dlg.SetFolioSource("dark"); dlg.Ok();
            vm.Doc.Revision.Should().Be(rev); vm.Doc.UndoName.Should().Be(undo); vm.Doc.IsDirty.Should().Be(dirty); vm.Doc.CanRedo.Should().BeFalse();
            vm.Registry.Execute("edit.undo");
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
        }
    }

    // ---------- refus et signalements ----------

    [Theory]
    [InlineData("#FFFFFF")]    // accent = fond clair
    [InlineData("#F5F5F5")]
    public void Accent_below_1_5_to_1_against_the_background_is_refused_with_a_message(string color)
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var before = vm.Appearance;
            dlg.TrySetAccent(color).Should().BeFalse();
            dlg.MessageIsError.Should().BeTrue();
            dlg.Message.Should().Contain("Accent");
            vm.Appearance.Should().Be(before);
        }
    }

    [Fact]
    public void Weak_but_visible_accent_is_accepted_with_a_warning()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.TrySetAccent("#B0B0B0").Should().BeTrue();   // 2,2:1 sur blanc : visible, sous 3:1
            dlg.Message.Should().NotBeNull();
            dlg.MessageIsError.Should().BeFalse();
            vm.Appearance.Interface.Accent.Should().Be(new RgbColor(0xB0, 0xB0, 0xB0));
        }
    }

    [Theory]
    [InlineData("red")] [InlineData("#12345")] [InlineData("#GG0000")] [InlineData("url(x)")] [InlineData("#12345678")]
    public void Malformed_colours_are_reported_without_exception_and_change_nothing(string text)
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var before = vm.Appearance;
            dlg.TrySetAccent(text).Should().BeFalse();
            dlg.TrySetRoleColor(FolioRole.Wire, text).Should().BeFalse();
            dlg.MessageIsError.Should().BeTrue();
            dlg.Message.Should().Contain(text);
            vm.Appearance.Should().Be(before);
        }
    }

    [Fact]
    public void Accent_default_clears_the_custom_accent()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.TrySetAccent("#C04000"); dlg.AccentText.Should().Be("#C04000");
            dlg.TrySetAccent("default").Should().BeTrue();
            dlg.AccentText.Should().BeNull();
            vm.Appearance.Interface.Accent.Should().BeNull();
        }
    }

    [Fact]
    public void Invisible_folio_colour_is_refused_visible_but_weak_is_accepted_with_warning()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var before = vm.Appearance;
            dlg.TrySetRoleColor(FolioRole.Ink, "#FFFFFF").Should().BeFalse("encre blanche sur papier blanc : dessin invisible");
            dlg.MessageIsError.Should().BeTrue();
            dlg.Message.Should().Contain("ink/paper");
            vm.Appearance.Should().Be(before);
            dlg.TrySetRoleColor(FolioRole.Ink, "#FF0000").Should().BeTrue();   // 4:1 : sous 4,5:1, accepté
            dlg.MessageIsError.Should().BeFalse();
            dlg.Message.Should().NotBeNull();
            dlg.Roles.Single(r => r.Role == FolioRole.Ink).Overridden.Should().BeTrue();
            dlg.TrySetRoleColor(FolioRole.Ink, "default").Should().BeTrue();
            dlg.Roles.Single(r => r.Role == FolioRole.Ink).Overridden.Should().BeFalse();
            vm.Appearance.Folio.Overrides.Should().BeNull();
        }
    }

    [Fact]
    public void Roles_report_effective_colours_and_contrast_with_paper()
    {
        var (rig, _, _, dlg) = Open();
        using (rig)
        {
            var roles = dlg.Roles;
            roles.Select(r => r.Role).Should().Equal(Enum.GetValues<FolioRole>());
            roles.Single(r => r.Role == FolioRole.Ink).Hex.Should().Be("#000000");
            roles.Single(r => r.Role == FolioRole.Ink).Ratio.Should().BeApproximately(21, 0.01);
            roles.Single(r => r.Role == FolioRole.Paper).Ratio.Should().BeNull();
            roles.Should().OnlyContain(r => r.Label.Length > 0);
        }
    }

    [Fact]
    public void Contrast_indicators_follow_the_preview()
    {
        var (rig, _, _, dlg) = Open();
        using (rig)
        {
            dlg.TextContrast.Should().BeGreaterThan(4.5);
            dlg.TextContrastText.Should().Contain(":1");
            dlg.Mode = ThemeMode.Dark;
            dlg.AccentContrast.Should().BeGreaterThan(3);
            dlg.AccentContrastText.Should().Contain(Text.Get("appearance.contrast.accent"));
        }
    }

    [Fact]
    public void Out_of_range_numbers_are_refused_and_steps_are_snapped()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.FontSize = 99; vm.Appearance.Interface.FontSize.Should().Be(13); dlg.MessageIsError.Should().BeTrue();
            dlg.Scale = 0.1; vm.Appearance.Interface.Scale.Should().Be(1.0);
            dlg.CornerRadius = -1; vm.Appearance.Interface.CornerRadius.Should().Be(4);
            dlg.FontSize = double.NaN; vm.Appearance.Interface.FontSize.Should().Be(13);
            dlg.FontSize = 12.3; vm.Appearance.Interface.FontSize.Should().Be(12.5);
            dlg.Scale = 1.22; vm.Appearance.Interface.Scale.Should().Be(1.2);
        }
    }

    [Fact]
    public void Font_is_validated_and_a_missing_font_is_kept_with_a_warning()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.FontFamily = "Consolas";
            vm.Appearance.Interface.FontFamily.Should().Be("Consolas");
            dlg.Message.Should().BeNull();
            dlg.FontFamily = "Police Inconnue";
            vm.Appearance.Interface.FontFamily.Should().Be("Police Inconnue");
            dlg.MessageIsError.Should().BeFalse();
            dlg.Message.Should().Contain("Police Inconnue");
            dlg.FontFamily = "..\\..\\x";
            vm.Appearance.Interface.FontFamily.Should().Be("Police Inconnue", "un nom de chemin est refusé");
            dlg.MessageIsError.Should().BeTrue();
            dlg.FontFamily = "  ";
            vm.Appearance.Interface.FontFamily.Should().BeNull("vide = police système");
        }
    }

    [Fact]
    public void Unknown_folio_source_is_refused()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            dlg.SetFolioSource("inconnue").Should().BeFalse();
            dlg.MessageIsError.Should().BeTrue();
            dlg.SetFolioSource("dark"); dlg.TrySetRoleColor(FolioRole.Wire, "#FFAA00");
            dlg.SetFolioSource("follow").Should().BeTrue();
            vm.Appearance.Folio.Should().Be(new FolioAppearance(), "choisir la source efface les surcharges");
        }
    }

    [Fact]
    public void Ok_is_blocked_while_the_drawing_would_be_invisible()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            vm.PreviewAppearance(vm.Appearance with { Folio = new FolioAppearance(FolioSource.Preset, "light", new FolioOverrides(Ink: new RgbColor(0xFF, 0xFF, 0xFF), Paper: new RgbColor(0xFF, 0xFF, 0xFF))) });
            dlg.CanOk.Should().BeFalse();
            dlg.BlockReason.Should().Contain("ink/paper");
            dlg.Ok().Should().BeFalse();
            dlg.MessageIsError.Should().BeTrue();
            dlg.Message.Should().Contain("ink/paper");
            dlg.Committed.Should().BeFalse();
            UiJsonExists(rig).Should().BeFalse();
        }
    }

    // ---------- réinitialisation ----------

    [Fact]
    public void Reset_asks_confirmation_then_restores_defaults_in_the_draft_only()
    {
        var (rig, ui, vm, dlg) = Open();
        using (rig)
        {
            dlg.Mode = ThemeMode.Dark; dlg.TrySetAccent("#C04000");
            ui.YesNo = false;
            dlg.Reset().Should().BeFalse();
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            ui.YesNo = true;
            dlg.Reset().Should().BeTrue();
            vm.Appearance.Should().Be(AppearanceSettings.Default);
            UiJsonExists(rig).Should().BeFalse("réinitialiser n'écrit qu'à OK");
            dlg.Cancel();
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Light);
        }
    }

    // ---------- thèmes ----------

    private const string Atelier = """{"format":"lammecad-theme/1","name":"Atelier","interface":{"mode":"Dark","accent":"#2D7FF9","scale":1.25},"folio":{"source":"Preset","presetId":"mono-white-on-black"}}""";

    [Fact]
    public void Applying_a_theme_previews_it_and_cancel_undoes_it()
    {
        var (rig, _, vm, dlg) = Open();
        using (rig)
        {
            var snapshot = vm.Appearance;
            dlg.ApplyTheme("Sombre").Should().BeTrue();
            vm.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
            UiJsonExists(rig).Should().BeFalse();
            dlg.ApplyTheme("Introuvable").Should().BeFalse();
            dlg.MessageIsError.Should().BeTrue();
            dlg.Cancel();
            vm.Appearance.Should().Be(snapshot);
        }
    }

    [Fact]
    public void Theme_save_import_export_delete_go_through_the_commands()
    {
        var (rig, ui, vm, dlg) = Open();
        using (rig)
        {
            dlg.Mode = ThemeMode.Dark; dlg.TrySetAccent("#C04000");
            var draft = dlg.Draft;
            dlg.SaveThemeAs("Mon thème").Should().BeTrue();
            dlg.ThemeNames.Should().Contain("Mon thème");
            vm.Themes.Find("Mon thème")!.ToAppearance().Should().Be(draft, "le thème enregistré est le brouillon");
            vm.Appearance.Should().Be(draft);

            var src = Path.Combine(rig.Root, "atelier.vctheme");
            File.WriteAllText(src, Atelier);
            ui.OpenFile = src;
            dlg.ImportTheme().Should().BeTrue();
            dlg.ThemeNames.Should().Contain("Atelier");

            var dest = Path.Combine(rig.Root, "export.vctheme");
            ui.SaveFile = dest;
            dlg.ExportTheme("Atelier").Should().BeTrue();
            File.Exists(dest).Should().BeTrue();

            ui.YesNo = true;
            dlg.DeleteTheme("Atelier").Should().BeTrue();
            dlg.ThemeNames.Should().NotContain("Atelier");
            vm.Appearance.Should().Be(draft, "gérer les thèmes ne change pas le brouillon");
        }
    }

    [Fact]
    public void A_refused_import_changes_neither_the_draft_nor_the_themes_folder()
    {
        var (rig, ui, vm, dlg) = Open();
        using (rig)
        {
            var before = vm.Appearance; var names = dlg.ThemeNames.ToArray();
            var bad = Path.Combine(rig.Root, "bad.vctheme");
            File.WriteAllText(bad, """{"format":"lammecad-theme/1","name":"X","interface":{"accent":"url(x)"}}""");
            ui.OpenFile = bad;
            dlg.ImportTheme();
            dlg.ThemeNames.Should().Equal(names);
            vm.Appearance.Should().Be(before);
            ui.Messages.Should().Contain(m => m.StartsWith("warn:"));
        }
    }

    [Fact]
    public void Builtin_themes_cannot_be_deleted_from_the_window()
    {
        var (rig, ui, _, dlg) = Open();
        using (rig)
        {
            dlg.DeleteTheme("Clair");
            dlg.ThemeNames.Should().Contain("Clair");
            ui.Messages.Should().Contain(m => m.StartsWith("warn:"));
        }
    }

    // ---------- clés de localisation ----------

    [Fact]
    public void Window_keys_exist_in_french_and_english()
    {
        foreach (var culture in new[] { "fr", "en" })
        {
            var c = System.Globalization.CultureInfo.GetCultureInfo(culture);
            foreach (var key in new[]
            {
                "cmd.appearance.open", "appearance.title", "appearance.tab.interface", "appearance.tab.folio", "appearance.tab.themes", "appearance.mode", "appearance.density.compact",
                "appearance.density.normal", "appearance.density.comfortable", "appearance.icons.thin", "appearance.icons.regular", "appearance.icons.bold", "appearance.font",
                "appearance.font.system", "appearance.size", "appearance.scale", "appearance.corners", "appearance.accent", "appearance.accent.custom", "appearance.preview",
                "appearance.default", "appearance.contrast.ok", "appearance.contrast.text", "appearance.contrast.accent", "appearance.accent.refused", "appearance.ok.blocked",
            })
                Text.Get(key, c).Should().NotBe(key, $"{key} ({culture})");
        }
        foreach (var mode in AppearanceViewModel.Modes) Text.Get("appearance.mode." + AppearanceViewModel.ModeId(mode)).Should().NotStartWith("appearance.");
        AppearanceViewModel.AccentPresets.Should().HaveCount(8).And.OnlyHaveUniqueItems();
    }
}
