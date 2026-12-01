using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Appearance;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Correctifs de la revue L6-a (M1, m2, m7, m8, m9) côté interface et ui.json.</summary>
public class AppearanceReviewFixUiTests
{
    private static string Write(Rig rig, string content)
    {
        Directory.CreateDirectory(rig.UiDir);
        var p = UiSettings.FilePath(rig.UiDir);
        File.WriteAllText(p, content);
        return p;
    }

    private static double Ratio(SKColor a, SKColor b) => Contrast.Ratio(new RgbColor(a.Red, a.Green, a.Blue), new RgbColor(b.Red, b.Green, b.Blue));

    private static void AssertDrawingVisible(Theme t)
    {
        Ratio(t.Ink, t.Paper).Should().BeGreaterOrEqualTo(1.5, "encre/papier");
        Ratio(t.Wire, t.Paper).Should().BeGreaterOrEqualTo(1.5, "fil/papier");
    }

    // ---------- M1 ----------

    [Fact]
    public void M1_black_wire_then_black_ink_in_light_then_dark_never_hides_the_drawing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.folio.color", "wire #000000");
        vm.Registry.Execute("appearance.folio.color", "ink #000000");
        AssertDrawingVisible(vm.Options.Theme);
        vm.Registry.Execute("appearance.interface.set", "dark");
        AssertDrawingVisible(vm.Options.Theme);
        vm.Registry.Execute("appearance.interface.set", "high-contrast");
        AssertDrawingVisible(vm.Options.Theme);
        ui.Messages.Should().Contain(m => m.StartsWith("warn:"), "la saisie illisible dans un autre mode est refusee et signalee");
    }

    [Fact]
    public void M1_a_color_invisible_in_another_mode_is_refused_and_names_that_mode()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.folio.color", "wire #000000");
        vm.Appearance.Should().Be(AppearanceSettings.Default);
        vm.Results.Should().Contain(m => m.Contains("wire/paper") && m.Contains("Dark"));
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeFalse();
    }

    [Fact]
    public void M1_in_high_contrast_a_color_invisible_in_the_other_modes_is_refused()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", "high-contrast");
        vm.Registry.Execute("appearance.folio.color", "ink #FFFFFF");
        vm.Appearance.Folio.Overrides.Should().BeNull("blanc sur papier clair : refuse meme si le contraste eleve l'ignore");
    }

    [Fact]
    public void M1_a_preset_folio_is_checked_on_its_own_palette_only()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.folio.set", "dark");
        vm.Registry.Execute("appearance.folio.color", "ink #FFFFFF");   // palette sombre : lisible quel que soit le mode
        vm.Appearance.Folio.Overrides!.Ink.Should().Be(new RgbColor(255, 255, 255));
    }

    [Fact]
    public void M1_a_ui_json_with_invisible_ink_and_wire_loads_with_the_palette_base()
    {
        using var rig = new Rig();
        Write(rig, "{\"AppearanceVersion\":1,\"Appearance\":{\"Folio\":{\"Overrides\":{\"Ink\":\"#FFFFFF\",\"Wire\":\"#FFFFFF\"}}}}");
        var vm = rig.Vm();
        vm.Options.Theme.Should().Be(AppThemes.Light);
    }

    // ---------- m7 ----------

    [Fact]
    public void M7_the_refusal_names_the_touched_pair_and_an_already_bad_other_role_does_not_block()
    {
        using var rig = new Rig();
        Write(rig, "{\"AppearanceVersion\":1,\"Appearance\":{\"Folio\":{\"Overrides\":{\"Ink\":\"#FFFFFF\"}}}}");
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.folio.color", "wire #FFFFFF");
        vm.Results.Should().Contain(m => m.Contains("wire/paper") && !m.Contains("ink/paper"));
        vm.Appearance.Folio.Overrides!.Wire.Should().BeNull();
        vm.Registry.Execute("appearance.folio.color", "wire #FF0000");
        vm.Appearance.Folio.Overrides!.Wire.Should().Be(new RgbColor(255, 0, 0));
    }

    [Fact]
    public void M6_a_nearly_invisible_muted_color_is_accepted_with_a_warning()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("appearance.folio.color", "muted #E0E0E0");
        vm.Appearance.Folio.Overrides!.Muted.Should().Be(new RgbColor(0xE0, 0xE0, 0xE0));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:"));
        vm.Results.Should().Contain(m => m.Contains("muted/paper"));
    }

    // ---------- m8 ----------

    [Fact]
    public void M8_a_command_without_effect_neither_writes_ui_json_nor_loses_a_future_object()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("appearance.interface.set", "light");
        vm.Registry.Execute("appearance.folio.set", "follow");
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeFalse("rien n'a change");

        var original = "{\"Theme\":\"Light\",\"AppearanceVersion\":2,\"Appearance\":{\"Zorg\":[1,2]}}";
        var path = Write(rig, original);
        var vm2 = rig.Vm();
        vm2.Registry.Execute("appearance.interface.set", "light");
        vm2.Registry.Execute("appearance.folio.set", "follow");
        File.ReadAllText(path).Should().Be(original);
        vm2.Registry.Execute("appearance.interface.set", "dark");
        File.ReadAllText(path).Should().NotContain("Zorg").And.Contain("\"AppearanceVersion\": 1");
    }

    // ---------- m9 : A1 en Monochrome contre les littéraux de la spec ----------

    [Fact]
    public void A1_monochrome_default_equals_the_literal_black_on_white_palette()
    {
        var s = AppearanceSettings.Default with { Interface = new InterfaceAppearance(ThemeMode.Monochrome) };
        var t = FolioThemeMapper.ToTheme(AppearanceComposer.Folio(s, ThemeMode.Monochrome));
        t.Background.Should().Be(new SKColor(0xE6, 0xE6, 0xE6));
        t.Paper.Should().Be(SKColors.White);
        t.Ink.Should().Be(SKColors.Black);
        t.Wire.Should().Be(SKColors.Black);
        t.Grid.Should().Be(new SKColor(0x8C, 0x8C, 0x8C));
        t.Accent.Should().Be(new SKColor(0x6E, 0x6E, 0x6E));
        t.Pin.Should().Be(SKColors.Black);
        t.Muted.Should().Be(new SKColor(0x59, 0x59, 0x59));
    }
}
