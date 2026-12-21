using LammeCAD.Application.Appearance;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Localization;
using LammeCAD.Rendering;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P11/L3 : thèmes (contraste WCAG, réglage, résolution « système »), accessibilité (noms d'automatisation). Rendu du chrome WPF : non vérifié à l'écran.</summary>
public class ThemeTests
{
    private static double Lum(SKColor c)
    {
        static double L(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return (0.2126 * L(c.Red)) + (0.7152 * L(c.Green)) + (0.0722 * L(c.Blue));
    }

    internal static double Ratio(SKColor a, SKColor b)
    {
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static SKColor Sk(Color c) => new(c.R, c.G, c.B);

    public static IEnumerable<object[]> Modes() => new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.HighContrast }.Select(m => new object[] { m });

    [Theory, MemberData(nameof(Modes))]
    public void C1_Canvas_contrast_ink_4_5_and_wire_pin_grid_3(ThemeMode mode)
    {
        var t = AppThemes.For(mode);
        Ratio(t.Ink, t.Paper).Should().BeGreaterOrEqualTo(4.5, "encre/papier");
        Ratio(t.Wire, t.Paper).Should().BeGreaterOrEqualTo(3, "fils");
        Ratio(t.Pin, t.Paper).Should().BeGreaterOrEqualTo(3, "broches");
        Ratio(t.Grid, t.Paper).Should().BeGreaterOrEqualTo(3, "grille");
    }

    internal static readonly object PackLock = new();

    /// <summary>
    /// Le chargement pack://application passe par WebRequest, dont le préfixe « pack:// » n'est enregistré que par la création d'un objet Application
    /// (absent dans l'hôte de test). Cause de l'instabilité d'origine : la garde testait aussi UriParser.IsKnownScheme("pack"), que d'autres tests
    /// parallèles rendent vrai (initialisation statique de PackUriHelper) sans enregistrer le préfixe WebRequest : l'Application n'était alors pas créée
    /// et le chargement échouait (« The URI prefix is not recognized »). La garde ne porte plus que sur Application.Current, sous verrou.
    /// </summary>
    private static void EnsurePackScheme()
    {
        lock (PackLock)
            if (System.Windows.Application.Current == null) _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    }

    private static T OnSta<T>(Func<T> f)
    {
        return StaHost.Run(f);
    }

    [Theory, MemberData(nameof(Modes))]
    public void C1_Chrome_text_contrast_from_the_tokens(ThemeMode mode)
    {
        var ratios = OnSta(() =>
        {
            var d = ChromeResources.Build(AppearanceComposer.Tokens(AppearanceSettings.Default, mode));
            SKColor C(ResourceKey k) => Sk(((SolidColorBrush)d[k]).Color);
            foreach (var k in ChromeResources.SystemKeys) d.Contains(k).Should().BeTrue();
            return new[]
            {
                Ratio(C(SystemColors.MenuTextBrushKey), C(SystemColors.MenuBrushKey)),
                Ratio(C(SystemColors.ControlTextBrushKey), C(SystemColors.ControlBrushKey)),
                Ratio(C(SystemColors.WindowTextBrushKey), C(SystemColors.WindowBrushKey)),
                Ratio(C(SystemColors.HighlightTextBrushKey), C(SystemColors.HighlightBrushKey)),
                Ratio(C(SystemColors.MenuTextBrushKey), C(SystemColors.ControlLightBrushKey)),
                Ratio(C(SystemColors.GrayTextBrushKey), C(SystemColors.WindowBrushKey)),
                Ratio(C(SystemColors.GrayTextBrushKey), C(SystemColors.MenuBrushKey)),
            };
        });
        ratios.Should().OnlyContain(r => r >= 4.5);
    }

    [Theory, MemberData(nameof(Modes))]
    public void C1_Buttons_lists_and_column_headers_use_the_theme_brushes_readable(ThemeMode mode)
    {
        var (styles, ratios) = OnSta(() =>
        {
            var controls = new ResourceDictionary { Source = new Uri("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute) };
            var d = ChromeResources.Build(AppearanceComposer.Tokens(AppearanceSettings.Default, mode));
            SKColor C(ResourceKey k) => Sk(((SolidColorBrush)d[k]).Color);
            return (new[] { typeof(Button), typeof(ComboBoxItem), typeof(GridViewColumnHeader), typeof(ComboBox), typeof(MenuItem), typeof(Menu), typeof(ToolBar), typeof(System.Windows.Controls.Primitives.StatusBar), typeof(TabItem), typeof(TreeViewItem), typeof(ListViewItem), typeof(TextBox), typeof(System.Windows.Controls.Primitives.ScrollBar) }.Select(t => controls.Contains(t)).ToArray(),
                new[]
                {
                    Ratio(C(SystemColors.ControlTextBrushKey), C(SystemColors.ControlLightBrushKey)),   // texte de bouton et d'en-tête de colonne
                    Ratio(C(SystemColors.HighlightTextBrushKey), C(SystemColors.HighlightBrushKey)),     // bouton enfoncé, élément de liste survolé
                    Ratio(C(SystemColors.GrayTextBrushKey), C(SystemColors.ControlLightBrushKey)),       // bouton désactivé
                });
        });
        styles.Should().OnlyContain(b => b, "un style implicite par contrôle thématisé");
        ratios.Should().OnlyContain(r => r >= 4.5);
    }

    [Fact]
    public void High_contrast_palette_is_black_white_yellow_cyan()
    {
        var t = AppThemes.HighContrast;
        (t.Background, t.Paper, t.Ink, t.Wire, t.Accent).Should().Be((SKColors.Black, SKColors.Black, SKColors.White, SKColors.Yellow, SKColors.Cyan));
    }

    [Fact]
    public void Resolver_system_follows_high_contrast_then_app_theme()
    {
        ThemeResolver.Resolve(ThemeMode.System, new(true, true)).Should().Be(ThemeMode.HighContrast);
        ThemeResolver.Resolve(ThemeMode.System, new(false, true)).Should().Be(ThemeMode.Dark);
        ThemeResolver.Resolve(ThemeMode.System, new(false, false)).Should().Be(ThemeMode.Light);
        ThemeResolver.Resolve(ThemeMode.Dark, new(true, false)).Should().Be(ThemeMode.Dark, "un choix explicite prime");
    }

    [Fact]
    public void Settings_new_theme_roundtrip_and_legacy_boolean()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        new UiSettings { Theme = ThemeMode.HighContrast }.Save(rig.UiDir);
        File.ReadAllText(UiSettings.FilePath(rig.UiDir)).Should().Contain("HighContrast").And.NotContain("DarkTheme");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.HighContrast);

        File.WriteAllText(UiSettings.FilePath(rig.UiDir), "{ \"DarkTheme\": true }");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Dark);
        File.WriteAllText(UiSettings.FilePath(rig.UiDir), "{ \"DarkTheme\": false }");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Light);
        File.WriteAllText(UiSettings.FilePath(rig.UiDir), "{ \"DarkTheme\": true, \"Theme\": \"Light\" }");
        UiSettings.Load(rig.UiDir).Theme.Should().Be(ThemeMode.Light, "le nouveau champ prime");
    }

    [Fact]
    public void Toggle_cycles_through_the_four_choices_and_system_resolves_through_the_probe()
    {
        using var rig = new Rig();
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = new FakeUi(), AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, CrossRefDebounce = TimeSpan.Zero,
            SystemTheme = () => new SystemThemeInfo(true, false),
        });
        vm.ThemeSetting.Should().Be(ThemeMode.Light);
        vm.Registry.Execute("view.theme.toggle"); vm.Options.Theme.Should().Be(AppThemes.Dark);
        vm.Registry.Execute("view.theme.toggle"); vm.Options.Theme.Should().Be(AppThemes.HighContrast); vm.IsHighContrast.Should().BeTrue();
        vm.Registry.Execute("view.theme.toggle");
        vm.ThemeSetting.Should().Be(ThemeMode.System);
        vm.ActiveThemeMode.Should().Be(ThemeMode.HighContrast);
        vm.Options.Theme.Should().Be(AppThemes.HighContrast);
        vm.Registry.Execute("view.theme.toggle"); vm.Options.Theme.Should().Be(AppThemes.Light); vm.IsDark.Should().BeFalse();
        vm.Shutdown();
    }

    [Theory]
    [InlineData(ThemeMode.Dark, "theme-dark.png")]
    [InlineData(ThemeMode.HighContrast, "theme-highcontrast.png")]
    public void C2_Reference_images_for_the_canvas(ThemeMode mode, string name)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var f = vm.Folios[0];
        ElectricalScene.DrawCabling(vm.Doc, f.FolioId);
        while (vm.ThemeSetting != mode) vm.Registry.Execute("view.theme.toggle");
        using var bmp = new SKBitmap(640, 400);
        using (var canvas = new SKCanvas(bmp)) f.Render(canvas, 640, 400);
        using var data = SKImage.FromBitmap(bmp).Encode(SKEncodedImageFormat.Png, 100);
        // depuis la racine du dépôt : le dossier de sortie dépend de --artifacts-path
        var dir = Path.Combine(LammeCAD.TestSupport.RealSymbols.Root(), "tests", "LammeCAD.UI.Tests", "references");
        var path = Path.Combine(dir, name);
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1") { Directory.CreateDirectory(dir); File.WriteAllBytes(path, data.ToArray()); }
        File.Exists(path).Should().BeTrue("référence " + name);
        using var expected = SKBitmap.Decode(path);
        expected.Width.Should().Be(640); expected.Height.Should().Be(400);
        int diff = 0;
        for (int y = 0; y < 400; y++) for (int x = 0; x < 640; x++) if (expected.GetPixel(x, y) != bmp.GetPixel(x, y)) diff++;
        diff.Should().Be(0, "pixels différents de " + name);
        bmp.GetPixel(2, 2).Should().Be(AppThemes.For(mode).Background);
    }

    private static IEnumerable<MenuItem> Flatten(MenuItem m) => new[] { m }.Concat(m.Items.OfType<MenuItem>().SelectMany(Flatten));

    [Fact]
    public void C3_Menus_toolbar_and_generated_forms_have_non_empty_automation_names()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var fields = new[]
        {
            new FormField("Nom", () => "a", _ => { }),
            new FormField("Type", () => "b", _ => { }, new[] { "x", "y" }),
            new FormField("Note", () => "c", _ => { }),
        };
        var commandItems = OnSta(() =>
        {
            var menus = MenuBuilder.BuildMenuList(vm);
            menus.Should().NotBeEmpty();
            var all = menus.SelectMany(Flatten).ToList();
            all.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(AutomationProperties.GetName(m)));
            var buttons = MenuBuilder.BuildToolbar(vm).OfType<Button>().ToList();
            buttons.Should().NotBeEmpty().And.OnlyContain(b => !string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)));

            var w = new FormWindow("t", fields, () => null);
            w.Editors.Should().HaveCount(3);
            for (int i = 0; i < 3; i++)
            {
                AutomationProperties.GetName(w.Editors[i]).Should().Be(fields[i].Label);
                w.Editors[i].TabIndex.Should().Be(i, "ordre de tabulation = ordre des champs");
            }
            return all.Count(m => m.Command != null);
        });
        commandItems.Should().BeGreaterThan(50);
    }

    [Fact]
    public void Secret_form_field_uses_a_password_box_and_keeps_its_value_separate_from_plain_text()
    {
        OnSta(() =>
        {
            var password = "";
            var fields = new[]
            {
                new FormField("Courriel", () => "dev@example.com", _ => { }),
                new FormField("Mot de passe", () => password, v => password = v, secret: true),
            };
            var w = new FormWindow("t", fields, () => null);
            w.Editors[0].Should().BeOfType<TextBox>();
            var box = w.Editors[1].Should().BeOfType<PasswordBox>().Subject;
            AutomationProperties.GetName(box).Should().Be("Mot de passe");
            box.Password.Should().Be("");
            return 0;
        });
    }

    [Fact]
    public void Canvas_automation_name_gives_folio_and_selection_count_in_both_languages()
    {
        using (Text.Use(Text.French)) FolioCanvas.AutomationName("F1", 3).Should().Be("Folio F1 : 3 élément(s) sélectionné(s)");
        using (Text.Use(Text.English)) FolioCanvas.AutomationName("S1", 0).Should().Be("Sheet S1: 0 selected item(s)");
    }

    [Fact]
    public void Every_tool_stays_reachable_by_the_command_palette()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var ids = vm.Registry.Search("", 500).Select(d => d.Id).ToList();
        ids.Should().Contain(new[] { "draw.select", "draw.wire", "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text" });
    }
}
