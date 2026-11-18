using System.Windows;
using System.Windows.Controls;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>
/// Extensions déclaratives : état, diagnostics, approbation par empreinte. VoltCAD ne charge aucune DLL ni aucun script d'extension :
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
        Title = "Extensions";
        Width = 920; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var plugins = vm.Plugins;

        _list.ItemsSource = plugins.Rows;
        GridKit.Columns(_list, ("Identifiant", nameof(PluginRow.Id)), ("Nom", nameof(PluginRow.Name)), ("Version", nameof(PluginRow.Version)),
            ("Contenu", nameof(PluginRow.ContentText)), ("État", nameof(PluginRow.StateText)));

        var diagnostics = new ListBox { ItemsSource = plugins.Diagnostics, MaxHeight = 150 };
        var orphans = new ListBox { ItemsSource = plugins.OrphanApprovals, MaxHeight = 70, ToolTip = "Accords dont le dossier a disparu : « Oublier » les retire." };
        var bar = new WrapPanel
        {
            Children =
            {
                GridKit.Btn("Actualiser", () => plugins.Reload()),
                GridKit.Btn("Approuver…", Approve),
                GridKit.Btn("Retirer l'accord", () => { if (Current() is { } r) plugins.Revoke(r.Id); }),
                GridKit.Btn("Oublier l'accord orphelin", () => { if (orphans.SelectedItem is string id) plugins.Revoke(id); }),
            },
        };
        var info = new TextBlock
        {
            Text = $"Dossier des extensions : {vm.PluginsDirectory}\nAucun code d'extension (DLL, script, exécutable) n'est chargé : ces fichiers sont ignorés et signalés.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4, 6, 4),
        };
        var panel = new DockPanel();
        DockPanel.SetDock(info, Dock.Top); DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(diagnostics, Dock.Bottom); DockPanel.SetDock(orphans, Dock.Bottom);
        panel.Children.Add(info); panel.Children.Add(bar); panel.Children.Add(diagnostics); panel.Children.Add(orphans); panel.Children.Add(_list);
        Content = panel;
    }

    private PluginRow? Current() => _list.SelectedItem as PluginRow;

    private void Approve()
    {
        if (Current() is not { } r) return;
        if (!r.CanApprove) { _vm.Ui.Info("Cette extension est déjà approuvée ou invalide."); return; }
        var msg = r.ApprovedHash == null
            ? $"Approuver l'extension « {r.Name} » ?\nEmpreinte : {r.Hash}"
            : $"L'extension « {r.Name} » a été modifiée depuis votre accord.\nAncienne empreinte : {r.ApprovedHash}\nNouvelle empreinte : {r.Hash}\nApprouver le nouveau contenu ?";
        if (_vm.Ui.AskYesNo(msg, warning: true)) _vm.Plugins.Approve(r.Id);
    }
}
