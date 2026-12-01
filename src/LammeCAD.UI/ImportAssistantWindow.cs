using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Exchange;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Assistant d'import (non modal) : fichier, format et version, options, aperçu, rapport de conversion, validation. « Créer » n'est actif qu'après validation,
/// sans erreur et après prise de connaissance des pertes. La logique est dans <see cref="ImportAssistantViewModel"/>.
/// </summary>
public sealed class ImportAssistantWindow : Window
{
    private static readonly ExchangeKind[] Kinds = { ExchangeKind.Components, ExchangeKind.Terminals, ExchangeKind.Cables };

    [ModuleInitializer]
    internal static void Register() => UiFactories.ImportAssistant = (vm, owner) => new ImportAssistantWindow(vm) { Owner = owner }.Show();

    public ImportAssistantWindow(MainViewModel vm)
    {
        ViewModel = new ImportAssistantViewModel(vm);
        DataContext = ViewModel;
        Title = Text.Get("exchange.w.title");
        Width = 960; Height = 680; MinWidth = 640; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");

        var path = new TextBox { IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center };
        path.SetBinding(TextBox.TextProperty, new Binding(nameof(ViewModel.FilePath)) { Mode = BindingMode.OneWay });
        AutomationProperties.SetName(path, Text.Get("exchange.w.file"));
        var browse = Button("exchange.w.browse", () =>
        {
            if (vm.Ui.PickOpenFile(Text.Get("exchange.w.filter"), Text.Get("exchange.w.title")) is { } f) ViewModel.SelectFile(f);
        });
        var file = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(browse, Dock.Right);
        file.Children.Add(browse);
        file.Children.Add(path);

        // options : destination (dessin, tableur) ; nature et profil de colonnes (tableur)
        var target = Combo("exchange.w.target", nameof(ViewModel.CanChooseTarget), UIElement.IsEnabledProperty);
        foreach (var t in Enum.GetValues<ImportTarget>()) target.Items.Add(Text.Get("exchange.target." + t));
        target.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, new Binding(nameof(ViewModel.Target)) { Converter = new IndexConverter<ImportTarget>(Enum.GetValues<ImportTarget>()) });
        var kind = Combo("exchange.w.kind", nameof(ViewModel.IsTable), UIElement.IsEnabledProperty);
        foreach (var k in Kinds) kind.Items.Add(Text.Get("exchange.kind." + k));
        kind.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedIndexProperty, new Binding(nameof(ViewModel.Kind)) { Converter = new IndexConverter<ExchangeKind>(Kinds) });
        var profile = Combo("exchange.w.profile", nameof(ViewModel.IsTable), UIElement.IsEnabledProperty);
        profile.IsEditable = false;
        profile.DropDownOpened += (_, _) => profile.ItemsSource = ViewModel.Profiles.Prepend("").ToList();
        profile.SelectionChanged += (_, _) => ViewModel.Profile = profile.SelectedItem as string;
        var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (key, box) in new[] { ("exchange.w.target", target), ("exchange.w.kind", kind), ("exchange.w.profile", profile) })
        {
            options.Children.Add(new TextBlock { Text = Text.Get(key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 4) });
            options.Children.Add(box);
        }

        var grid = GridKit.Grid();
        grid.EnableRowVirtualization = true;
        grid.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ViewModel.Rows)));
        AutomationProperties.SetName(grid, Text.Get("exchange.w.report"));
        GridKit.Columns(grid, (Text.Get("exchange.col.outcome"), nameof(ReportRow.Outcome)), (Text.Get("exchange.col.kind"), nameof(ReportRow.Kind)),
            (Text.Get("exchange.col.source"), nameof(ReportRow.SourceId)), (Text.Get("exchange.col.message"), nameof(ReportRow.Message)));

        AcknowledgeBox = new CheckBox { Content = Text.Get("exchange.w.ack"), Margin = new Thickness(0, 6, 0, 6) };
        AcknowledgeBox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(ViewModel.Acknowledged)));
        AcknowledgeBox.SetBinding(IsEnabledProperty, new Binding(nameof(ViewModel.HasLosses)));

        var preview = Bound(Button("exchange.w.preview", () => _ = ViewModel.PreviewAsync()), nameof(ViewModel.CanPreview));
        var cancel = Bound(Button("exchange.w.cancel", () => ViewModel.Cancel()), nameof(ViewModel.IsBusy));
        var save = Bound(Button("exchange.w.save", () =>
        {
            if (vm.Ui.PickSaveFile(Text.Get("exchange.w.csvfilter"), Text.Get("exchange.w.save"), ".csv", "rapport-conversion") is { } f) ViewModel.SaveReport(f);
        }), nameof(ViewModel.HasReport));
        var validate = Bound(Button("exchange.w.validate", () => ViewModel.Validate()), nameof(ViewModel.CanValidate));
        CreateButton = Bound(Button("exchange.w.create", () => ViewModel.Create()), nameof(ViewModel.CanCreate));
        CloseButton = Button("exchange.w.close", Close);
        var bar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in new[] { preview, cancel, save, validate, CreateButton, CloseButton }) bar.Children.Add(b);

        var head = new StackPanel { Children = { file, Line(nameof(ViewModel.FormatText)), Line(nameof(ViewModel.MessageText)), options, Line(nameof(ViewModel.SummaryText)) } };
        var foot = new StackPanel { Children = { AcknowledgeBox, Line(nameof(ViewModel.StatusText)), bar } };
        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(foot);
        root.Children.Add(grid);
        Content = root;
        ViewModel.Created += Close;
        Closed += (_, _) => ViewModel.Dispose();
    }

    internal ImportAssistantViewModel ViewModel { get; }
    internal Button CreateButton { get; }
    internal Button CloseButton { get; }
    internal CheckBox AcknowledgeBox { get; }

    private static Button Button(string key, Action run)
    {
        var b = new Button { Content = Text.Get(key), MinWidth = 90, Margin = new Thickness(4), Padding = new Thickness(8, 2, 8, 2) };
        b.Click += (_, _) => run();
        return b;
    }

    private static Button Bound(Button b, string enabled)
    {
        b.SetBinding(IsEnabledProperty, new Binding(enabled) { Mode = BindingMode.OneWay });
        return b;
    }

    private static ComboBox Combo(string key, string enabled, DependencyProperty property)
    {
        var c = new ComboBox { Width = 190, Margin = new Thickness(0, 0, 12, 4) };
        c.SetBinding(property, new Binding(enabled) { Mode = BindingMode.OneWay });
        AutomationProperties.SetName(c, Text.Get(key));
        return c;
    }

    private static TextBlock Line(string property)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        t.SetBinding(TextBlock.TextProperty, new Binding(property) { Mode = BindingMode.OneWay });
        return t;
    }

    /// <summary>Valeur ↔ rang dans la liste affichée.</summary>
    private sealed class IndexConverter<T>(IReadOnlyList<T> values) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => values.ToList().IndexOf((T)value);
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value is int i && i >= 0 && i < values.Count ? values[i]! : Binding.DoNothing;
    }
}
