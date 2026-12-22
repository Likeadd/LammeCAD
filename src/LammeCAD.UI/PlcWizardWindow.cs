using LammeCAD.Application.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LammeCAD.Application.Plc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;

namespace LammeCAD.UI;

/// <summary>Assistant d'E/S d'automate, pas à pas (automate, cartes, plage d'adresses, format, aperçu) ; la logique est dans <see cref="PlcIoWizard"/>.</summary>
public sealed class PlcWizardWindow : Window
{
    private readonly PlcIoWizard _w;
    private readonly ContentControl _body = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _back = new() { Content = Text.Get("plcwizardwindow.019"), MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _next = new() { Content = Text.Get("plcwizardwindow.018"), MinWidth = 90, Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
    private readonly Button _apply = new() { Content = Text.Get("importwindow.038"), MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBox _tag = new(), _in = new(), _out = new(), _count = new() { Text = "1", Width = 50 };
    private readonly ComboBox _family = new(), _plc = new(), _card = new(), _format = new();
    private readonly ListBox _cards = new() { Height = 150 };

    public PlcWizardWindow(PlcIoWizard wizard)
    {
        _w = wizard;
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorInk");
        Title = Text.Get("plcwizardwindow.017");
        Width = 520; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _back.Click += (_, _) => { Read(); _w.Back(); Render(); };
        _next.Click += (_, _) => { Read(); if (!_w.Next()) { _error.Text = _w.Error ?? ""; return; } Render(); };
        _apply.Click += (_, _) => { Read(); if (_w.CanApply) DialogResult = true; else _error.Text = Text.Get("plcwizardwindow.016"); };
        var cancel = new Button { Content = Text.Get("dialogs.009"), IsCancel = true, MinWidth = 90 };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { _back, _next, _apply, cancel } };
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(_title, Dock.Top);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(_error, Dock.Bottom);
        dock.Children.Add(_title);
        dock.Children.Add(bar);
        dock.Children.Add(_error);
        dock.Children.Add(_body);
        Content = dock;
        _family.DisplayMemberPath = nameof(PlcTemplateFile.Family);
        _family.ItemsSource = _w.Families;
        _plc.DisplayMemberPath = nameof(PlcDevice.Tag);
        _plc.ItemsSource = new object?[] { null }.Concat(_w.ExistingPlcs).ToList();
        _plc.SelectedIndex = 0;
        _card.DisplayMemberPath = nameof(PlcModuleTemplate.Name);
        _format.ItemsSource = PlcIoWizard.FormatPresets.Select(p => p.Name).ToList();
        Render();
    }

    private static StackPanel Col(params UIElement[] items)
    {
        var p = new StackPanel();
        for (int i = 0; i < items.Length; i++)
        {
            // un libellé suivi de son champ : le libellé en est le nom accessible
            if (i > 0 && items[i - 1] is TextBlock label && items[i] is Control field and not Button)
                System.Windows.Automation.AutomationProperties.SetLabeledBy(field, label);
            p.Children.Add(items[i]);
        }
        return p;
    }

    private static TextBlock Lbl(string t) => new() { Text = t, Margin = new Thickness(0, 6, 0, 2) };

    /// <summary>Recopie les champs de l'étape affichée dans l'assistant.</summary>
    private void Read()
    {
        switch (_w.Step)
        {
            case WizardStep.Plc:
                _w.PlcTag = _tag.Text;
                if (_family.SelectedItem is PlcTemplateFile f) _w.Template = f;
                _w.ExistingPlc = _plc.SelectedItem is PlcDevice d ? d.Id : null;
                break;
            case WizardStep.Range:
                _w.InputStart = int.TryParse(_in.Text, out var i) ? i : -1;
                _w.OutputStart = int.TryParse(_out.Text, out var o) ? o : -1;
                break;
            case WizardStep.Format:
                if (_format.SelectedIndex >= 0) _w.Format = PlcIoWizard.FormatPresets[_format.SelectedIndex].Format;
                break;
        }
    }

    private void Render()
    {
        _error.Text = "";
        _back.IsEnabled = _w.Step != WizardStep.Plc;
        _next.IsEnabled = _w.Step != WizardStep.Preview;
        _apply.IsEnabled = _w.Step == WizardStep.Preview;
        switch (_w.Step)
        {
            case WizardStep.Plc:
                _title.Text = Text.Get("plcwizardwindow.015");
                _tag.Text = _w.PlcTag;
                _family.SelectedItem = _w.Template;
                _body.Content = Col(Lbl(Text.Get("plcwizardwindow.014")), _plc, Lbl(Text.Get("plcwizardwindow.013")), _tag, Lbl(Text.Get("plcwizardwindow.012")), _family);
                break;
            case WizardStep.Cards:
                _title.Text = Text.Get("plcwizardwindow.011");
                _card.ItemsSource = _w.Template?.Modules.ToList();
                if (_card.SelectedIndex < 0 && _card.Items.Count > 0) _card.SelectedIndex = 0;
                var add = new Button { Content = Text.Get("plcwizardwindow.010"), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1) };
                add.Click += (_, _) =>
                {
                    if (_card.SelectedItem is PlcModuleTemplate m && int.TryParse(_count.Text, out var n)) { _w.Cards.Add(new WizardCard(m, n)); FillCards(); }
                };
                var del = new Button { Content = Text.Get("plcwizardwindow.009"), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left };
                del.Click += (_, _) => { if (_cards.SelectedIndex >= 0) { _w.Cards.RemoveAt(_cards.SelectedIndex); FillCards(); } };
                var row = new DockPanel();
                DockPanel.SetDock(add, Dock.Right);
                DockPanel.SetDock(_count, Dock.Right);
                row.Children.Add(add);
                row.Children.Add(GridKit.Named(_count, Text.Get("plcwizard.count")));
                row.Children.Add(GridKit.Named(_card, Text.Get("plcwizardwindow.008")));
                _body.Content = Col(Lbl(Text.Get("plcwizardwindow.008")), row, Lbl(Text.Get("plcwizardwindow.007")), _cards, del);
                FillCards();
                break;
            case WizardStep.Range:
                _title.Text = Text.Get("plcwizardwindow.006");
                _in.Text = _w.InputStart.ToString();
                _out.Text = _w.OutputStart.ToString();
                _body.Content = Col(Lbl(Text.Get("plcwizardwindow.005")), _in, Lbl(Text.Get("plcwizardwindow.004")), _out);
                break;
            case WizardStep.Format:
                _title.Text = Text.Get("plcwizardwindow.003");
                _format.SelectedIndex = Math.Max(0, PlcIoWizard.FormatPresets.ToList().FindIndex(p => p.Format == _w.Format));
                _body.Content = Col(Lbl(Text.Get("plcwizardwindow.002")), _format);
                break;
            default:
                _title.Text = Text.Get("plcwizardwindow.001");
                _body.Content = GridKit.Named(new ListBox { ItemsSource = _w.Preview().Select(r => $"{r.Module}   {r.Type} {r.Channel}   {r.Address}").ToList() }, _title.Text);
                break;
        }
    }

    private void FillCards() => _cards.ItemsSource = _w.Cards.Select(c => $"{c.Count} × {c.Template.Name}").ToList();
}
