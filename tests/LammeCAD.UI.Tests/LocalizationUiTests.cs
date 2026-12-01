using LammeCAD.Application.Appearance;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P11/L2 : commandes, clés d'interface, choix de langue. Les fenêtres construites en code ne sont pas instanciées (non vérifiées à l'écran).</summary>
public class LocalizationUiTests
{
    private static readonly Regex FrenchAccents = new("[àâäçéèêëîïôöùûüÿœÀÂÇÉÈÊËÎÏÔÙÛÜŒ]");

    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("racine de la solution introuvable");
    }

    [Fact]
    public void B2_Every_registered_command_has_a_title_key_in_both_languages_and_menus_are_translated()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var d in vm.Registry.All)
        {
            Text.Has("cmd." + d.Id, Text.French).Should().BeTrue($"cmd.{d.Id} (fr)");
            Text.Has("cmd." + d.Id, Text.English).Should().BeTrue($"cmd.{d.Id} (en)");
            Text.Has(Text.MenuKey(d.Menu), Text.English).Should().BeTrue($"{Text.MenuKey(d.Menu)} (en)");
            vm.Registry.Title(d.Id, Text.French).Should().Be(d.Title, $"{d.Id} : le titre français du registre = la ressource neutre");
        }
    }

    [Fact]
    public void B3_No_french_text_in_english_commands_menus_and_resource_values()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        using var _ = Text.Use(Text.English);
        foreach (var d in vm.Registry.All)
        {
            FrenchAccents.IsMatch(vm.Registry.Title(d.Id)).Should().BeFalse($"titre en de {d.Id}");
            FrenchAccents.IsMatch(vm.Registry.MenuTitle(d.Menu)).Should().BeFalse($"menu en de {d.Id}");
        }
        var rm = new ResourceManager("LammeCAD.Application.Localization.Strings", typeof(Text).Assembly);
        foreach (System.Collections.DictionaryEntry e in rm.GetResourceSet(Text.English, true, false)!)
            FrenchAccents.IsMatch((string)e.Value!).Should().BeFalse($"valeur en de {e.Key}");
    }

    [Fact]
    public void B3_String_properties_of_the_main_view_model_follow_the_language()
    {
        using var rig = new Rig();
        MainViewModel vm;
        using (Text.Use(Text.English)) vm = rig.Vm();
        using var _ = Text.Use(Text.English);
        var props = typeof(MainViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(string) && p.GetIndexParameters().Length == 0);
        foreach (var p in props)
        {
            var v = (string?)p.GetValue(vm) ?? "";
            FrenchAccents.IsMatch(v).Should().BeFalse($"{p.Name} = « {v} »");
        }
        vm.ActiveFolio?.ToolName.Should().NotBeNull();
    }

    [Fact]
    public void Every_resource_key_used_in_sources_and_xaml_exists_in_both_languages()
    {
        var src = Path.Combine(SolutionRoot(), "src", "LammeCAD.UI");
        var used = new HashSet<string>();
        foreach (var f in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"\b(?:Text|L10n)\.(?:Get|Format)\(""([^""]+)""\s*[,)]"))
                used.Add(m.Groups[1].Value);
        foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(src, "MainWindow.xaml")), @"\{local:T ([^}]+)\}"))
            used.Add(m.Groups[1].Value);
        used.Count.Should().BeGreaterThan(300);
        used.Where(k => !Text.Has(k, Text.French) || !Text.Has(k, Text.English)).Should().BeEmpty();
    }

    [Fact]
    public void B4_Language_round_trips_and_unknown_values_fall_back_to_french()
    {
        using var rig = new Rig();
        var s = new UiSettings { Language = "en" };
        s.Save(rig.UiDir);
        UiSettings.Load(rig.UiDir).Language.Should().Be("en");
        UiSettings.Load(rig.UiDir).EffectiveLanguage().Should().Be("en");

        new UiSettings { Language = "klingon" }.EffectiveLanguage(CultureInfo.GetCultureInfo("en-US")).Should().Be("fr");
        new UiSettings { Language = "EN" }.EffectiveLanguage().Should().Be("en");
    }

    [Fact]
    public void B4_Default_language_follows_the_system_culture()
    {
        new UiSettings().EffectiveLanguage(CultureInfo.GetCultureInfo("en-US")).Should().Be("en");
        new UiSettings().EffectiveLanguage(CultureInfo.GetCultureInfo("fr-FR")).Should().Be("fr");
        new UiSettings().EffectiveLanguage(CultureInfo.GetCultureInfo("de-DE")).Should().Be("fr");
    }

    [Fact]
    public void B4_Legacy_ui_json_without_language_still_loads()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(UiSettings.FilePath(rig.UiDir), "{ \"DarkTheme\": true }");
        var s = UiSettings.Load(rig.UiDir);
        s.Theme.Should().Be(ThemeMode.Dark);
        s.Language.Should().BeNull();
    }

    [Fact]
    public void Language_command_persists_the_choice_without_changing_the_running_language()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var before = Text.Current;
        vm.Registry.Execute("env.language.set", "en").Should().BeTrue();
        Text.Current.Should().Be(before);
        UiSettings.Load(rig.UiDir).Language.Should().Be("en");
        vm.Results.Last().Should().Contain("en");
    }

    [Fact]
    public void Language_command_rejects_unknown_values_and_can_prompt()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "de" };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("env.language.set", "klingon");
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeFalse();
        vm.Registry.Execute("env.language.set");   // saisie « de » : refusée
        File.Exists(UiSettings.FilePath(rig.UiDir)).Should().BeFalse();
        ui.Prompt = "en";
        vm.Registry.Execute("env.language.set");
        UiSettings.Load(rig.UiDir).Language.Should().Be("en");
    }
}
