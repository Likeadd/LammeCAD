using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Extensions déclaratives : état, diagnostics, approbation par empreinte. LammeCAD ne charge aucune DLL ni aucun script d'extension :
/// une extension ne fournit que des règles de vérification et des exports tabulaires, et seulement après accord explicite.
/// Une extension modifiée depuis son approbation est désactivée ; l'ancienne et la nouvelle empreinte sont affichées avant un nouvel accord.
/// </summary>
public sealed class PluginWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DataGrid _list = GridKit.Grid();

    public PluginWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = Text.Get("pluginwindow.014");
        Width = 920; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var plugins = vm.Plugins;

        _list.ItemsSource = plugins.Rows;
        GridKit.Columns(_list, (Text.Get("pluginwindow.013"), nameof(PluginRow.Id)), (Text.Get("pluginwindow.012"), nameof(PluginRow.Name)), (Text.Get("pluginwindow.011"), nameof(PluginRow.Version)),
            (Text.Get("pluginwindow.010"), nameof(PluginRow.ContentText)), (Text.Get("pluginwindow.009"), nameof(PluginRow.StateText)));

        GridKit.Named(_list, Text.Get("pluginwindow.014"));
        var diagnostics = GridKit.Named(new ListBox { ItemsSource = plugins.Diagnostics, MaxHeight = 150 }, Text.Get("plugins.diagnostics"));
        var orphans = GridKit.Named(new ListBox { ItemsSource = plugins.OrphanApprovals, MaxHeight = 70, ToolTip = Text.Get("pluginwindow.008") }, Text.Get("pluginwindow.008"));
        var bar = new WrapPanel
        {
            Children =
            {
                GridKit.Btn(Text.Get("outputwindows.004"), () => plugins.Reload()),
                GridKit.Btn(Text.Get("pluginwindow.007"), Approve),
                GridKit.Btn(Text.Get("pluginwindow.006"), () => { if (Current() is { } r) plugins.Revoke(r.Id); }),
                GridKit.Btn(Text.Get("pluginwindow.005"), () => { if (orphans.SelectedItem is string id) plugins.Revoke(id); }),
            },
        };
        var info = new TextBlock
        {
            Text = Text.Format("pluginwindow.004", vm.PluginsDirectory),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4, 6, 4),
        };
        var panel = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(info, Dock.Top); DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(diagnostics, Dock.Bottom); DockPanel.SetDock(orphans, Dock.Bottom);
        panel.Children.Add(info); panel.Children.Add(bar); panel.Children.Add(diagnostics); panel.Children.Add(orphans); panel.Children.Add(_list);
        Content = panel;
    }

    private PluginRow? Current() => _list.SelectedItem as PluginRow;

    private void Approve()
    {
        if (Current() is not { } r) return;
        if (!r.CanApprove) { _vm.Ui.Info(Text.Get("pluginwindow.003")); return; }
        var msg = r.ApprovedHash == null
            ? Text.Format("pluginwindow.002", r.Name, r.Hash)
            : Text.Format("pluginwindow.001", r.Name, r.ApprovedHash, r.Hash);
        if (_vm.Ui.AskYesNo(msg, warning: true)) _vm.Plugins.Approve(r.Id);
    }
}
