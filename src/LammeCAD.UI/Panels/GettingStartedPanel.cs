using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Panneau « Mise en route » : premier schéma (étapes cochées d'après le projet), zones de l'écran, automatismes et réglages. Il se place à droite de la
/// zone de dessin et la pousse. Couleurs = jetons <c>Volt.*</c>.
/// </summary>
internal sealed class GettingStartedPanel : UserControl
{
    internal const double PanelWidth = 320;

    private static readonly string[] TabKeys = { "gs.tab.draw", "gs.tab.screen", "gs.tab.auto", "gs.tab.settings" };

    private readonly GettingStartedViewModel _vm;
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly TextBlock _zoneHidden = Muted("gs.zone.hidden");

    internal ListBox Tabs { get; } = new();
    internal CheckBox HideAtStartup { get; } = new();

    /// <summary>Zone à entourer (nulle : aucune) ; rend faux si elle n'est pas affichée.</summary>
    internal Func<string?, bool>? ShowZone { get; set; }

    internal GettingStartedPanel(GettingStartedViewModel vm)
    {
        _vm = vm;
        Resources.MergedDictionaries.Add(LammeCAD.UI.Visuals.Styles());
        Width = PanelWidth;
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");
        AutomationProperties.SetName(this, Text.Get("gs.title"));

        var close = new Button { Style = (Style)Resources["Modern.Flat"], Content = LammeCAD.UI.Visuals.Icon("window.close", 14), Padding = new Thickness(7), ToolTip = Text.Get("gs.close") };
        AutomationProperties.SetName(close, Text.Get("gs.close"));
        close.Click += (_, _) => _vm.IsOpen = false;
        var head = new DockPanel { Margin = new Thickness(16, 12, 8, 8) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var title = LammeCAD.UI.Visuals.Title(Text.Get("gs.title"), 18);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);

        Tabs.BorderThickness = new Thickness(0);
        Tabs.Background = System.Windows.Media.Brushes.Transparent;
        Tabs.Margin = new Thickness(10, 0, 10, 8);
        Tabs.ItemContainerStyle = (Style)Resources["Modern.NavItem"];
        Tabs.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel)));
        ScrollViewer.SetHorizontalScrollBarVisibility(Tabs, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(Tabs, Text.Get("gs.title"));
        foreach (var key in TabKeys) Tabs.Items.Add(new ListBoxItem { Content = Text.Get(key), Padding = new Thickness(8, 6, 8, 6) });
        Tabs.SelectionChanged += (_, _) => ShowTab();

        var guide = new Button { Style = (Style)Resources["Modern.Outline"], Content = Text.Get("gs.guide"), HorizontalAlignment = HorizontalAlignment.Stretch };
        guide.Click += (_, _) => _vm.OpenGuide();
        HideAtStartup.Content = new TextBlock { Text = Text.Get("gs.startup.hide"), TextWrapping = TextWrapping.Wrap };
        HideAtStartup.Margin = new Thickness(2, 12, 0, 0);
        HideAtStartup.IsChecked = !_vm.ShowAtStartup;
        HideAtStartup.Click += (_, _) => _vm.ShowAtStartup = HideAtStartup.IsChecked != true;
        AutomationProperties.SetName(HideAtStartup, Text.Get("gs.startup.hide"));
        var foot = new StackPanel { Margin = new Thickness(16, 10, 16, 14), Children = { guide, HideAtStartup } };

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(Tabs, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(Tabs);
        root.Children.Add(foot);
        root.Children.Add(_scroll);
        var card = new Border { Child = root, CornerRadius = new CornerRadius(12) };
        card.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        Content = card;

        Tabs.SelectedIndex = 0;
        // un seul abonnement tant que le panneau est affiché : il est créé à l'ouverture et jeté à la fermeture
        _vm.PropertyChanged += OnChanged;
    }

    /// <summary>Fin de vie du panneau (fermeture) : plus d'abonnement ni de zone entourée.</summary>
    internal void Release()
    {
        _vm.PropertyChanged -= OnChanged;
        ShowZone?.Invoke(null);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GettingStartedViewModel.ProgressText) && Tabs.SelectedIndex == 0) ShowTab();
        if (e.PropertyName == nameof(GettingStartedViewModel.ShowAtStartup)) HideAtStartup.IsChecked = !_vm.ShowAtStartup;
    }

    private void ShowTab()
    {
        ShowZone?.Invoke(null);
        _scroll.Content = Tabs.SelectedIndex switch { 1 => ScreenTab(), 2 => AutoTab(), 3 => SettingsTab(), _ => DrawTab() };
    }

    private static StackPanel Page(string introKey)
    {
        var intro = Muted(introKey);
        intro.Margin = new Thickness(0, 0, 0, 12);
        return new StackPanel { Margin = new Thickness(16, 4, 16, 8), Children = { intro } };
    }

    private static TextBlock Muted(string key) => LammeCAD.UI.Visuals.Muted(Text.Get(key), wrap: true);

    private static TextBlock Strong(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };

    private Button Action(string label, string style, string name, Action run)
    {
        var b = new Button { Style = (Style)Resources[style], Content = label, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => run();
        return b;
    }

    // ---------- premier schéma ----------

    private StackPanel DrawTab()
    {
        var page = Page("gs.draw.intro");
        for (int i = 0; i < _vm.Steps.Count; i++)
        {
            var step = _vm.Steps[i];
            var text = new StackPanel { Margin = new Thickness(12, 2, 0, 0) };
            text.Children.Add(Strong(step.Title));
            // seule l'étape en cours est détaillée : une chose à la fois
            if (step.IsCurrent)
            {
                var body = new TextBlock { Text = step.Body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
                text.Children.Add(body);
                text.Children.Add(Action(step.ActionLabel, "Modern.Primary", step.ActionLabel, () => _vm.Run(step.Item)));
            }
            var mark = Mark(step, i + 1);
            DockPanel.SetDock(mark, Dock.Left);
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { mark, text } };
            AutomationProperties.SetName(row, $"{i + 1}. {step.Title} ({Text.Get(step.IsDone ? "gs.step.state.done" : "gs.step.state.todo")})");
            page.Children.Add(row);
        }
        var progress = Strong(_vm.ProgressText);
        progress.Margin = new Thickness(0, 4, 0, 10);
        AutomationProperties.SetLiveSetting(progress, AutomationLiveSetting.Polite);
        page.Children.Add(progress);
        if (_vm.IsFinished) page.Children.Add(Action(Text.Get("gs.tab.auto"), "Modern.Primary", Text.Get("gs.tab.auto"), () => Tabs.SelectedIndex = 2));
        return page;
    }

    /// <summary>Pastille d'une étape : numéro, ou coche une fois faite.</summary>
    private static Border Mark(GettingStartedStep step, int number)
    {
        var mark = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Top };
        mark.SetResourceReference(Border.BorderBrushProperty, step.IsDone || step.IsCurrent ? "Volt.Accent" : "Volt.BorderStrong");
        if (step.IsDone)
        {
            mark.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
            var tick = new System.Windows.Shapes.Polyline { Points = { new Point(0, 4.5), new Point(4, 8.5), new Point(11, 0.5) }, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            tick.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.OnAccent");
            mark.Child = tick;
        }
        else mark.Child = new TextBlock { Text = number.ToString(Text.Current), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        return mark;
    }

    // ---------- écran, automatismes, réglages ----------

    private StackPanel ScreenTab()
    {
        var page = Page("gs.screen.intro");
        foreach (var zone in GettingStarted.Zones)
        {
            var key = "gs.zone." + zone;
            var row = new Button
            {
                Style = (Style)Resources["Modern.Row"], HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(-10, 0, -10, 2),
                Content = new StackPanel { Children = { Strong(Text.Get(key)), Muted(key + ".text") } },
            };
            AutomationProperties.SetName(row, Text.Get(key));
            AutomationProperties.SetHelpText(row, Text.Get(key + ".text"));
            row.Click += (_, _) => _zoneHidden.Visibility = ShowZone?.Invoke(zone) == false ? Visibility.Visible : Visibility.Collapsed;
            page.Children.Add(row);
        }
        (_zoneHidden.Parent as Panel)?.Children.Remove(_zoneHidden);
        _zoneHidden.Visibility = Visibility.Collapsed;
        page.Children.Add(_zoneHidden);
        return page;
    }

    private StackPanel AutoTab()
    {
        var page = Page("gs.auto.intro");
        foreach (var item in GettingStarted.Automations)
            page.Children.Add(Row(item.Key, Text.Get("gs.auto.run"), Text.Format("gs.auto.run.name", Text.Get(item.Key)), () => _vm.Run(item)));
        page.Children.Add(Muted("gs.auto.warning"));
        return page;
    }

    private StackPanel SettingsTab()
    {
        var page = Page("gs.settings.intro");
        foreach (var section in GettingStarted.Settings)
        {
            var key = "gs.settings." + section;
            page.Children.Add(Row(key, Text.Get("gs.settings.open"), Text.Format("gs.settings.open.name", Text.Get(key)), () => _vm.OpenSettings(section)));
        }
        return page;
    }

    private DockPanel Row(string key, string label, string name, Action run)
    {
        var button = Action(label, "Modern.Outline", name, run);
        button.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 14), Children = { button, new StackPanel { Children = { Strong(Text.Get(key)), Muted(key + ".text") } } } };
    }
}
