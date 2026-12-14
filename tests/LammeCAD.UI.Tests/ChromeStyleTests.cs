using System.Windows.Documents;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using AvalonDock.Themes.VS2013.Themes;
using AvalonDock.Themes.VS2013.Themes.Menu;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>
/// Gabarits plats (spec 17 § L6-e) analysés sans écran : présence de chaque style cible, états (survol, appui, focus visible, désactivé, sélection) dans chaque gabarit,
/// aucune couleur littérale, contraste des états sur les quatre thèmes, thème AvalonDock couvrant toutes les clés du paquet.
/// </summary>
[Collection("MainWindow")]
public class ChromeStyleTests
{
    private static readonly ThemeMode[] Modes = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast };

    private static InterfaceTokens Tokens(ThemeMode m, Func<InterfaceAppearance, InterfaceAppearance>? f = null) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = (f ?? (i => i))(AppearanceSettings.Default.Interface with { Mode = m }) }, m);

    private static T Sta<T>(Func<T> f) => StaHost.Run(() =>
    {
        ChromeResources.Apply(Tokens(ThemeMode.Light));
        return f();
    });

    private static Style? StyleOf(object key) => System.Windows.Application.Current.TryFindResource(key) as Style;

    /// <summary>Propriétés testées par les déclencheurs d'un style et de son gabarit (noms sans propriétaire : « IsSelectionActive »).</summary>
    private static HashSet<string> TriggerProperties(Style style)
    {
        var names = new HashSet<string>();
        void Collect(IEnumerable<TriggerBase> triggers)
        {
            foreach (var t in triggers)
                switch (t)
                {
                    case Trigger tr: names.Add(tr.Property.Name); break;
                    case MultiTrigger mt: foreach (var c in mt.Conditions) names.Add(c.Property.Name); break;
                }
        }
        for (var s = style; s != null; s = s.BasedOn)
        {
            Collect(s.Triggers);
            foreach (var setter in s.Setters.OfType<Setter>())
                if (setter.Property == Control.TemplateProperty && setter.Value is ControlTemplate ct) Collect(ct.Triggers);
        }
        return names;
    }

    private static bool HasFocusIndicator(Style style, HashSet<string> props)
    {
        bool visualStyle = false;
        for (var s = style; s != null; s = s.BasedOn)
            visualStyle |= s.Setters.OfType<Setter>().Any(x => x.Property == FrameworkElement.FocusVisualStyleProperty && x.Value is Style or DynamicResourceExtension);
        return visualStyle || props.Contains("IsKeyboardFocused") || props.Contains("IsKeyboardFocusWithin");
    }

    // Style cible -> propriétés d'état exigées dans ses déclencheurs (survol, appui, désactivé, sélection, ouverture…) ; focus = true : indicateur de focus clavier exigé.
    private static readonly (Type Target, string[] States, bool Focus)[] Required =
    {
        (typeof(Button), new[] { "IsMouseOver", "IsPressed", "IsEnabled", "IsKeyboardFocused" }, true),
        (typeof(ToggleButton), new[] { "IsMouseOver", "IsPressed", "IsChecked", "IsEnabled", "IsKeyboardFocused" }, true),
        (typeof(RepeatButton), new[] { "IsMouseOver", "IsPressed", "IsEnabled", "IsKeyboardFocused" }, true),
        (typeof(TextBox), new[] { "IsMouseOver", "IsKeyboardFocused", "IsEnabled", "IsReadOnly" }, true),
        (typeof(PasswordBox), new[] { "IsMouseOver", "IsKeyboardFocused", "IsEnabled" }, true),
        (typeof(ComboBox), new[] { "IsMouseOver", "IsKeyboardFocusWithin", "IsDropDownOpen", "IsEnabled", "IsEditable" }, true),
        (typeof(ComboBoxItem), new[] { "IsHighlighted", "IsSelected", "IsEnabled" }, true),
        (typeof(CheckBox), new[] { "IsMouseOver", "IsPressed", "IsChecked", "IsEnabled" }, true),
        (typeof(RadioButton), new[] { "IsMouseOver", "IsPressed", "IsChecked", "IsEnabled" }, true),
        (typeof(Menu), Array.Empty<string>(), false),
        (typeof(MenuItem), new[] { "IsHighlighted", "IsSubmenuOpen", "IsPressed", "IsChecked", "IsEnabled" }, false),
        (typeof(ContextMenu), Array.Empty<string>(), false),
        (typeof(ToolBar), new[] { "IsEnabled" }, false),
        (typeof(ToolBarTray), Array.Empty<string>(), false),
        (typeof(StatusBar), Array.Empty<string>(), false),
        (typeof(StatusBarItem), Array.Empty<string>(), false),
        (typeof(ToolTip), Array.Empty<string>(), false),
        (typeof(GridSplitter), new[] { "IsMouseOver", "IsDragging", "IsKeyboardFocused", "IsEnabled" }, true),
        (typeof(ListBox), new[] { "IsKeyboardFocusWithin", "IsEnabled" }, true),
        (typeof(ListBoxItem), new[] { "IsMouseOver", "IsSelected", "IsSelectionActive", "IsEnabled" }, true),
        (typeof(ListView), new[] { "IsKeyboardFocusWithin", "IsEnabled" }, true),
        (typeof(ListViewItem), new[] { "IsMouseOver", "IsSelected", "IsSelectionActive", "IsEnabled" }, true),
        (typeof(GridViewColumnHeader), new[] { "IsMouseOver", "IsPressed", "IsEnabled" }, true),
        (typeof(TreeView), new[] { "IsKeyboardFocusWithin", "IsEnabled" }, true),
        (typeof(TreeViewItem), new[] { "IsMouseOver", "IsSelected", "IsSelectionActive", "IsExpanded", "IsEnabled" }, true),
        (typeof(DataGrid), new[] { "IsKeyboardFocusWithin", "IsEnabled" }, true),
        (typeof(DataGridColumnHeader), new[] { "IsMouseOver", "IsPressed", "IsEnabled" }, true),
        (typeof(DataGridRowHeader), new[] { "IsMouseOver", "IsRowSelected" }, false),
        (typeof(DataGridRow), new[] { "IsMouseOver", "IsEnabled" }, false),
        (typeof(DataGridCell), new[] { "IsSelected", "IsSelectionActive", "IsKeyboardFocusWithin", "IsEnabled" }, true),
        (typeof(TabControl), new[] { "IsEnabled", "TabStripPlacement" }, false),
        (typeof(TabItem), new[] { "IsMouseOver", "IsSelected", "IsEnabled", "TabStripPlacement" }, true),
        (typeof(ScrollBar), new[] { "Orientation", "IsEnabled" }, false),
        (typeof(GroupBox), new[] { "IsEnabled" }, false),
        (typeof(Expander), new[] { "IsExpanded", "IsEnabled" }, false),
        (typeof(Slider), new[] { "Orientation", "IsEnabled" }, false),
        (typeof(ProgressBar), new[] { "IsIndeterminate", "IsEnabled" }, false),
    };

    public static IEnumerable<object[]> Targets() => Required.Select(r => new object[] { r.Target.Name });

    [Theory, MemberData(nameof(Targets))]
    public void Each_target_has_a_flat_style_with_its_states_and_a_visible_focus(string typeName)
    {
        var (target, states, focus) = Required.First(r => r.Target.Name == typeName);
        Sta(() =>
        {
            var style = StyleOf(target);
            style.Should().NotBeNull($"style implicite de {typeName}");
            style!.TargetType.Should().Be(target);
            var props = TriggerProperties(style);
            foreach (var state in states) props.Should().Contain(state, $"{typeName} : état {state} dessiné");
            if (focus) HasFocusIndicator(style, props).Should().BeTrue($"{typeName} : focus clavier visible");
            return 0;
        });
    }

    [Theory]
    [InlineData("Volt.CaptionButton", new[] { "IsMouseOver", "IsPressed", "IsKeyboardFocused", "IsEnabled" })]
    [InlineData("Volt.CaptionClose", new[] { "IsMouseOver", "IsPressed", "IsKeyboardFocused", "IsEnabled" })]
    [InlineData("Volt.ScrollThumbV", new[] { "IsMouseOver", "IsDragging" })]
    [InlineData("Volt.ScrollThumbH", new[] { "IsMouseOver", "IsDragging" })]
    [InlineData("Volt.ScrollRepeat", new[] { "IsPressed" })]
    [InlineData("Volt.SliderThumb", new[] { "IsMouseOver", "IsDragging", "IsKeyboardFocused", "IsEnabled" })]
    [InlineData("Volt.Expander", new[] { "IsChecked", "IsMouseOver", "IsEnabled" })]
    public void Keyed_styles_carry_their_states(string key, string[] states)
    {
        Sta(() =>
        {
            var style = StyleOf(key);
            style.Should().NotBeNull(key);
            var props = TriggerProperties(style!);
            foreach (var state in states) props.Should().Contain(state, $"{key} : état {state}");
            return 0;
        });
    }

    [Fact]
    public void Tool_bar_buttons_are_flat_and_the_pressed_token_is_consumed()
    {
        Sta(() =>
        {
            var toolButton = StyleOf(ToolBar.ButtonStyleKey);
            toolButton.Should().NotBeNull();
            toolButton!.BasedOn.Should().NotBeNull();
            StyleOf(ToolBar.ToggleButtonStyleKey).Should().NotBeNull();
            StyleOf(ToolBar.ComboBoxStyleKey).Should().NotBeNull();
            var flat = StyleOf("Volt.ToolButton");
            flat.Should().NotBeNull();
            ((SolidColorBrush)flat!.Setters.OfType<Setter>().Single(s => s.Property == Control.BackgroundProperty).Value).Color.A.Should().Be(0, "au repos : sans fond");
            return 0;
        });
        var text = ReadPack("Controls.xaml") + ReadPack("WindowChrome.xaml");
        text.Should().Contain("Volt.Pressed", "le jeton d'appui est consommé (piste de défilement, boutons de la barre de titre)");
        ReadPack("WindowChrome.xaml").Should().Contain("Volt.TitleBarText").And.Contain("Volt.TitleBarHeight").And.Contain("Volt.TitleBar");
    }

    private static string ReadPack(string file) => StaHost.Run(() =>
    {
        var info = System.Windows.Application.GetResourceStream(new Uri($"pack://application:,,,/LammeCAD;component/Themes/{file}", UriKind.Absolute));
        using var reader = new StreamReader(info.Stream);
        return reader.ReadToEnd();
    });

    [Theory]
    [InlineData("Controls.xaml")] [InlineData("WindowChrome.xaml")] [InlineData("VoltDockTheme.xaml")]
    public void Dictionaries_contain_no_literal_colour_outside_Transparent(string file)
    {
        var text = ReadPack(file);
        Regex.Matches(text, "#[0-9A-Fa-f]{3,8}\\b").Should().BeEmpty("aucune couleur littérale : uniquement les jetons");
        Regex.Matches(text, "\\b(Foreground|Background|Fill|Stroke|BorderBrush|CaretBrush|SelectionBrush|Color)=\"(?!\\{|Transparent\")[^\"]*\"")
            .Select(m => m.Value).Should().BeEmpty();
        Regex.Matches(text, "Property=\"(Foreground|Background|BorderBrush|Fill|Stroke)\"( TargetName=\"\\w+\")? Value=\"(?!\\{|Transparent\")[^\"]*\"")
            .Select(m => m.Value).Should().BeEmpty();
        text.Should().NotContain("SystemColors.");
        Regex.Matches(text, "\\{StaticResource Volt\\.(Bg|Surface|SurfaceAlt|Text|TextMuted|Border|Accent|OnAccent|Hover|Pressed|Selection|SelectionText|Focus|Disabled|Highlight|HighlightText|HoverFill|HoverText|TitleBar|TitleBarText|ErrorBg|ErrorText)\\}")
            .Should().BeEmpty("jetons de couleur toujours par DynamicResource");
    }

    [Fact]
    public void Corner_radius_is_read_from_the_token_in_every_rounded_template()
    {
        var text = ReadPack("Controls.xaml");
        Regex.Matches(text, "CornerRadius=\"(?!\\{DynamicResource Volt\\.Radius(Pill|Card|Field)?\\}|\\{TemplateBinding)[^\"]*\"").Should().BeEmpty("coins arrondis lus de Volt.Radius ou de ses dérivés");
        Regex.Matches(text, "RadiusX=\"(?!\\{DynamicResource Volt\\.Radius(Pill|Field)?Value\\})[^\"]*\"").Should().BeEmpty();
        StaHost.Run(() =>
        {
            ChromeResources.Apply(Tokens(ThemeMode.Light, i => i with { CornerRadius = 6 }));
            var app = System.Windows.Application.Current;
            app.Resources["Volt.Radius"].Should().Be(new CornerRadius(6));
            app.Resources["Volt.RadiusValue"].Should().Be(6.0);
            var button = new Button { Content = "x" };
            button.ApplyTemplate();
            var bd = (Border)button.Template.FindName("Bd", button);
            app.Resources["Volt.RadiusPill"].Should().Be(new CornerRadius(22.5), "pilule = 3,75 × le rayon");
            app.Resources["Volt.RadiusCard"].Should().Be(new CornerRadius(18));
            app.Resources["Volt.RadiusField"].Should().Be(new CornerRadius(12));
            bd.CornerRadius.Should().Be(new CornerRadius(22.5), "le bouton (pilule) lit le jeton dérivé du rayon");
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }

    [Fact]
    public void Every_template_applies_without_error_on_each_mode()
    {
        StaHost.Run(() =>
        {
            foreach (var mode in Modes)
            {
                ChromeResources.Apply(Tokens(mode));
                var controls = new FrameworkElement[]
                {
                    new Button { Content = "b" }, new ToggleButton { Content = "t", IsChecked = true }, new RepeatButton { Content = "r" }, new TextBox { Text = "t" },
                    new PasswordBox(), new ComboBox { ItemsSource = new[] { "a", "b" }, SelectedIndex = 0 }, new ComboBox { IsEditable = true, Text = "e" }, new CheckBox { Content = "c", IsChecked = null },
                    new RadioButton { Content = "r", IsChecked = true }, new ListBox { ItemsSource = new[] { "a" } }, new ListView { ItemsSource = new[] { "a" } },
                    new TreeView { Items = { new TreeViewItem { Header = "n", Items = { new TreeViewItem { Header = "c" } } } } },
                    new TabControl { Items = { new TabItem { Header = "a", Content = "x" }, new TabItem { Header = "b" } } },
                    new TabControl { TabStripPlacement = Dock.Left, Items = { new TabItem { Header = "a" } } }, new TabControl { TabStripPlacement = Dock.Bottom, Items = { new TabItem { Header = "a" } } },
                    new ScrollBar { Orientation = Orientation.Horizontal }, new ScrollBar(), new Slider(), new Slider { Orientation = Orientation.Vertical },
                    new ProgressBar { Value = 40 }, new ProgressBar { IsIndeterminate = true }, new Expander { Header = "h", Content = "c", IsExpanded = true }, new GroupBox { Header = "g", Content = "c" },
                    new StatusBar { Items = { new StatusBarItem { Content = "s" } } }, new ToolBar { Items = { new Button { Content = "x" } } }, new Menu { Items = { new MenuItem { Header = "m" } } },
                    new GridSplitter(), new DataGrid { ItemsSource = new[] { new { A = 1 } } }, new ToolTip { Content = "tip" }, new ContextMenu { Items = { new MenuItem { Header = "i" } } },
                };
                foreach (var c in controls)
                {
                    // ToolTip et ContextMenu sont des popups (hors arbre) ; le reste est posé dans une fenêtre pour que les styles implicites s'appliquent
                    var host = new Window { Content = c is ToolTip or ContextMenu ? null : c, Width = 320, Height = 220, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = 0, Top = 0 };
                    host.Show();
                    c.ApplyTemplate();
                    c.UpdateLayout();
                    (c as Control)?.Template.Should().NotBeNull($"{c.GetType().Name} sur {mode} (style {c.Style?.TargetType.Name ?? "aucun"})");
                    host.Close();
                }
            }
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }

    // ---------- contraste ≥ 3:1 des états sur les quatre thèmes (D9) ----------

    private static IEnumerable<(string Name, InterfaceTokens Tokens)> Variants()
    {
        foreach (var m in Modes) yield return (m.ToString(), Tokens(m));
        foreach (var accent in new[] { "#C04000", "#FFD700", "#00A000", "#7A00CC" })
            foreach (var m in new[] { ThemeMode.Light, ThemeMode.Dark })
                yield return ($"{m} {accent}", Tokens(m, i => i with { Accent = RgbColor.Parse(accent) }));
    }

    [Fact]
    public void State_fills_focus_and_disabled_reach_3_to_1_against_every_support_and_text_reaches_4_5()
    {
        foreach (var (name, t) in Variants())
        {
            var supports = new[] { t.Surface, t.SurfaceAlt, t.Bg };
            foreach (var support in supports)
            {
                Contrast.Ratio(t.HoverFill, support).Should().BeGreaterOrEqualTo(3, $"{name} : survol / {support}");
                Contrast.Ratio(t.Highlight, support).Should().BeGreaterOrEqualTo(3, $"{name} : appui et sélection / {support}");
                Contrast.Ratio(t.Disabled, support).Should().BeGreaterOrEqualTo(3, $"{name} : désactivé / {support}");
                Contrast.Ratio(t.Focus, support).Should().BeGreaterOrEqualTo(3, $"{name} : focus / {support}");
            }
            Contrast.Ratio(t.HoverText, t.HoverFill).Should().BeGreaterOrEqualTo(4.5, $"{name} : texte de survol");
            Contrast.Ratio(t.HighlightText, t.Highlight).Should().BeGreaterOrEqualTo(4.5, $"{name} : texte d'appui");
            Contrast.Ratio(t.OnAccent, t.Accent).Should().BeGreaterOrEqualTo(4.5, $"{name} : texte sur accent");
            Contrast.Ratio(t.TitleBarText, t.TitleBar).Should().BeGreaterOrEqualTo(4.5, $"{name} : titre");
            Contrast.Ratio(t.ErrorText, t.ErrorBg).Should().BeGreaterOrEqualTo(4.5, $"{name} : bouton Fermer survolé");
            Contrast.Ratio(t.Text, t.Pressed).Should().BeGreaterOrEqualTo(4.5, $"{name} : texte sur le jeton d'appui");
            Contrast.Ratio(t.Text, t.Bg).Should().BeGreaterOrEqualTo(4.5, $"{name} : texte");
        }
    }

    [Fact]
    public void M4_hover_is_distinguishable_from_pressed_and_selection_in_every_variant()
    {
        foreach (var (name, t) in Variants())
            Contrast.Ratio(t.HoverFill, t.Highlight).Should().BeGreaterOrEqualTo(1.3, $"{name} : survol distinct de la sélection et de l'appui");
    }

    private static RgbColor Rgb(Brush? b) => b is SolidColorBrush { Color: var c } ? new RgbColor(c.R, c.G, c.B) : throw new InvalidOperationException("pinceau uni attendu");

    [Fact]
    public void M2_disabled_checked_checkbox_radio_and_indeterminate_marks_stay_readable_in_every_mode()
    {
        StaHost.Run(() =>
        {
            foreach (var mode in Modes)
            {
                ChromeResources.Apply(Tokens(mode));
                foreach (var kind in new[] { "check", "indeterminate", "radio" })
                {
                    ToggleButton c = kind == "radio" ? new RadioButton { IsChecked = true, IsEnabled = false } : new CheckBox { IsThreeState = true, IsChecked = kind == "check" ? true : null, IsEnabled = false };
                    var host = new Window { Content = c, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = 0, Top = 0 };
                    host.Show();
                    c.ApplyTemplate();
                    c.UpdateLayout();
                    var (fillName, markName) = kind switch { "radio" => ("Ring", "Dot"), "indeterminate" => ("Box", "Dash"), _ => ("Box", "Mark") };
                    var fillBrush = c.Template.FindName(fillName, c) switch { Border b => b.Background, Shape sh => sh.Fill, _ => null };
                    var mark = (Shape)c.Template.FindName(markName, c);
                    var markBrush = mark.Fill ?? mark.Stroke;
                    mark.Visibility.Should().Be(Visibility.Visible, $"{mode} {kind}");
                    Contrast.Ratio(Rgb(markBrush), Rgb(fillBrush)).Should().BeGreaterOrEqualTo(3, $"{mode} {kind} désactivé et coché : marque / fond");
                    host.Close();
                }
            }
            return 0;
        });
    }

    [Fact]
    public void Selected_tab_pill_colours_its_header_only_never_the_page_content()
    {
        StaHost.Run(() =>
        {
            foreach (var mode in Modes)
            {
                ChromeResources.Apply(Tokens(mode));
                var body = new TextBlock { Text = "Mode" };
                var tab = new TabItem { Header = "Interface", Content = body, IsSelected = true };
                var tabs = new TabControl { Items = { tab } };
                var host = new Window { Content = tabs, Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = 0, Top = 0 };
                host.Show();
                tabs.UpdateLayout();
                var text = System.Windows.Application.Current.Resources["Volt.Text"];
                var onAccent = System.Windows.Application.Current.Resources["Volt.OnAccent"];
                tab.Foreground.Should().Be(text, $"{mode} : le contenu de l'onglet hérite de TabItem.Foreground");
                body.Foreground.Should().Be(text, $"{mode} : libellés de la page lisibles");
                var header = (ContentPresenter)tab.Template.FindName("Hd", tab);
                TextElement.GetForeground(header).Should().Be(onAccent, $"{mode} : en-tête blanc sur la pilule d'accent");
                host.Close();
            }
            return 0;
        });
    }

    // ---------- thème AvalonDock par jetons ----------

    [Fact]
    public void Dock_theme_provides_every_brush_key_of_the_package_from_the_tokens_only()
    {
        var t = Tokens(ThemeMode.Dark);
        var provided = VoltDockTheme.ProvidedKeyNames(t).ToHashSet();
        VoltDockTheme.RequiredKeyNames().Where(n => !provided.Contains(n)).Should().BeEmpty("chaque clé du paquet reçoit un pinceau de jeton");
        var colors = t.AllColors();
        foreach (var kv in VoltDockTheme.Brushes(t))
            if (kv.Value is SolidColorBrush b && b.Color.A > 0) colors.Should().Contain(new RgbColor(b.Color.R, b.Color.G, b.Color.B), kv.Key.ToString());
        StaHost.Run(() =>
        {
            ChromeResources.Apply(t);
            var app = System.Windows.Application.Current;
            ((SolidColorBrush)app.Resources[ResourceKeys.DocumentWellTabSelectedActiveBackground]).Color.Should().Be(Color.FromRgb(t.Accent.R, t.Accent.G, t.Accent.B));
            ((SolidColorBrush)app.Resources[MenuKeys.MenuBackgroundKey]).Color.Should().Be(Color.FromRgb(t.Surface.R, t.Surface.G, t.Surface.B));
            ChromeResources.Apply(Tokens(ThemeMode.Monochrome));
            ((SolidColorBrush)app.Resources[ResourceKeys.ToolWindowCaptionActiveBackground]).Color.Should().Be(Color.FromRgb(0, 0, 0), "noir et blanc : plus d'accent bleu");
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }

    [Fact]
    public void Dock_theme_pairs_have_readable_text_on_every_variant()
    {
        (string Bg, string Fg)[] pairs =
        {
            ("DocumentWellTabSelectedActiveBackground", "DocumentWellTabSelectedActiveText"), ("DocumentWellTabSelectedInactiveBackground", "DocumentWellTabSelectedInactiveText"),
            ("DocumentWellTabUnselectedBackground", "DocumentWellTabUnselectedText"), ("DocumentWellTabUnselectedHoveredBackground", "DocumentWellTabUnselectedHoveredText"),
            ("ToolWindowCaptionActiveBackground", "ToolWindowCaptionActiveText"), ("ToolWindowCaptionInactiveBackground", "ToolWindowCaptionInactiveText"),
            ("ToolWindowTabSelectedActiveBackground", "ToolWindowTabSelectedActiveText"), ("ToolWindowTabUnselectedBackground", "ToolWindowTabUnselectedText"),
            ("ToolWindowTabUnselectedHoveredBackground", "ToolWindowTabUnselectedHoveredText"), ("NavigatorWindowBackground", "NavigatorWindowForeground"),
            ("NavigatorWindowSelectedBackground", "NavigatorWindowSelectedText"), ("AutoHideTabDefaultBackground", "AutoHideTabDefaultText"),
            ("AutoHideTabHoveredBackground", "AutoHideTabHoveredText"),
            ("DocumentWellTabButtonSelectedActiveHoveredBackground", "DocumentWellTabButtonSelectedActiveHoveredGlyph"),
            ("DocumentWellTabButtonSelectedInactiveHoveredBackground", "DocumentWellTabButtonSelectedInactiveHoveredGlyph"),
            ("DocumentWellTabButtonSelectedInactivePressedBackground", "DocumentWellTabButtonSelectedInactivePressedGlyph"),
            ("ToolWindowCaptionButtonActiveHoveredBackground", "ToolWindowCaptionButtonActiveHoveredGlyph"),
            ("ToolWindowCaptionButtonInactiveHoveredBackground", "ToolWindowCaptionButtonInactiveHoveredGlyph"),
        };
        foreach (var (name, t) in Variants())
        {
            var map = VoltDockTheme.Brushes(t).Where(kv => kv.Key is ComponentResourceKey && kv.Value is SolidColorBrush).ToDictionary(kv => ((ComponentResourceKey)kv.Key).ResourceId.ToString()!, kv => ((SolidColorBrush)kv.Value).Color);
            foreach (var (bg, fg) in pairs)
                Contrast.Ratio(new RgbColor(map[bg].R, map[bg].G, map[bg].B), new RgbColor(map[fg].R, map[fg].G, map[fg].B)).Should().BeGreaterOrEqualTo(4.5, $"{name} : {fg} sur {bg}");
        }
    }

    [Fact]
    public void Dock_theme_is_assigned_once_and_adds_no_dictionary_when_the_appearance_changes()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        ThemeHotSwitchTests.OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            win.Dock.Theme.Should().BeSameAs(VoltDockTheme.Instance);
            var dockDictionaries = win.Dock.Resources.MergedDictionaries.Count;
            foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast, ThemeMode.Light })
            {
                ThemeHotSwitchTests.SetMode(vm, mode);
                win.Dock.Theme.Should().BeSameAs(VoltDockTheme.Instance);
                win.Dock.Resources.MergedDictionaries.Count.Should().Be(dockDictionaries, mode.ToString());
            }
            win.Close();
            return 0;
        });
    }
}
