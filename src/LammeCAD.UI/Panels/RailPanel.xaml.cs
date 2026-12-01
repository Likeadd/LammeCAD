using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>
/// Rail d'espaces de travail (spec 19 § 2). Un clic ouvre le panneau volant de l'espace, un re-clic sur l'espace actif le ferme : tout passe par la commande
/// <c>window.space.toggle</c> du registre. Reçoit le ViewModel par <c>DataContext</c>.
/// </summary>
public partial class RailPanel : UserControl
{
    private MainViewModel? _vm;
    private readonly List<ToggleButton> _buttons = new();

    public RailPanel()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, Text.Get("chrome.rail.name"));
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Loaded += (_, _) => Bind(DataContext as MainViewModel);
        Unloaded += (_, _) => Bind(null);
    }

    /// <summary>Un bouton par espace, dans l'ordre du catalogue.</summary>
    internal IReadOnlyList<ToggleButton> SpaceButtons => _buttons;

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null) { _vm.Chrome.PropertyChanged -= OnChromeChanged; _vm.MenusChanged -= Build; }
        _vm = vm;
        if (_vm == null) return;
        _vm.Chrome.PropertyChanged += OnChromeChanged;
        _vm.MenusChanged += Build;
        Build();
    }

    private void OnChromeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChromeViewModel.OpenSpaceId)) Sync();
        else if (e.PropertyName == nameof(ChromeViewModel.ShowRailLabels)) ApplyLabels();
    }

    private void Build()
    {
        if (_vm == null) return;
        var vm = _vm;
        var icons = MenuBuilder.LoadIcons();
        Buttons.Children.Clear();
        _buttons.Clear();
        foreach (var space in vm.Chrome.Spaces)
        {
            var label = Text.Get(space.LabelKey);
            var title = Text.Get(space.TitleKey);
            var button = new ToggleButton
            {
                Tag = label, ToolTip = title, Content = icons[MenuBuilder.IconKey("rail." + space.Id)] is Geometry g
                    ? MenuBuilder.IconSized(MenuBuilder.IconVisual(icons, "rail." + space.Id, g, typeof(ButtonBase)), 20, 1.8) : new TextBlock { Text = label },
                IsChecked = vm.Chrome.OpenSpaceId == space.Id,
            };
            button.Style = (Style)Resources["RailButton"];
            AutomationProperties.SetName(button, title);
            var id = space.Id;
            button.Click += (_, _) =>
            {
                vm.Registry.Execute("window.space.toggle", id);
                Sync();
            };
            _buttons.Add(button);
            Buttons.Children.Add(button);
        }
        ApplyLabels();
    }

    /// <summary>Libellés courts sous les icônes (option Affichage › Interface) : le nom reste dans l'infobulle et le nom d'automatisation.</summary>
    private void ApplyLabels()
    {
        if (_vm == null) return;
        for (int i = 0; i < _buttons.Count; i++) _buttons[i].Tag = _vm.Chrome.ShowRailLabels ? Text.Get(_vm.Chrome.Spaces[i].LabelKey) : "";
    }

    private void Sync()
    {
        if (_vm == null) return;
        for (int i = 0; i < _buttons.Count; i++) _buttons[i].IsChecked = _vm.Chrome.OpenSpaceId == _vm.Chrome.Spaces[i].Id;
    }
}
