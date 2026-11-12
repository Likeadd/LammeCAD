using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VoltCAD.Application.Plc;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Plc;

namespace VoltCAD.UI;

/// <summary>Assistant d'E/S d'automate, pas à pas (automate, cartes, plage d'adresses, format, aperçu) ; la logique est dans <see cref="PlcIoWizard"/>.</summary>
public sealed class PlcWizardWindow : Window
{
    private readonly PlcIoWizard _w;
    private readonly ContentControl _body = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _back = new() { Content = "< Précédent", MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _next = new() { Content = "Suivant >", MinWidth = 90, Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
    private readonly Button _apply = new() { Content = "Appliquer", MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
    private readonly TextBox _tag = new(), _in = new(), _out = new(), _count = new() { Text = "1", Width = 50 };
    private readonly ComboBox _family = new(), _plc = new(), _card = new(), _format = new();
    private readonly ListBox _cards = new() { Height = 150 };

    public PlcWizardWindow(PlcIoWizard wizard)
    {
        _w = wizard;
        Title = "Assistant d'entrées/sorties d'automate";
        Width = 520; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _back.Click += (_, _) => { Read(); _w.Back(); Render(); };
        _next.Click += (_, _) => { Read(); if (!_w.Next()) { _error.Text = _w.Error ?? ""; return; } Render(); };
        _apply.Click += (_, _) => { Read(); if (_w.CanApply) DialogResult = true; else _error.Text = "assistant incomplet"; };
        var cancel = new Button { Content = "Annuler", IsCancel = true, MinWidth = 90 };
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
        foreach (var x in items) p.Children.Add(x);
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
                _title.Text = "1/5 — Automate";
                _tag.Text = _w.PlcTag;
                _family.SelectedItem = _w.Template;
                _body.Content = Col(Lbl("Automate existant (ou nouveau) :"), _plc, Lbl("Repère du nouvel automate :"), _tag, Lbl("Famille :"), _family);
                break;
            case WizardStep.Cards:
                _title.Text = "2/5 — Cartes d'entrées/sorties";
                _card.ItemsSource = _w.Template?.Modules.ToList();
                if (_card.SelectedIndex < 0 && _card.Items.Count > 0) _card.SelectedIndex = 0;
                var add = new Button { Content = "Ajouter", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1) };
                add.Click += (_, _) =>
                {
                    if (_card.SelectedItem is PlcModuleTemplate m && int.TryParse(_count.Text, out var n)) { _w.Cards.Add(new WizardCard(m, n)); FillCards(); }
                };
                var del = new Button { Content = "Retirer la sélection", Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 1, 8, 1), HorizontalAlignment = HorizontalAlignment.Left };
                del.Click += (_, _) => { if (_cards.SelectedIndex >= 0) { _w.Cards.RemoveAt(_cards.SelectedIndex); FillCards(); } };
                var row = new DockPanel();
                DockPanel.SetDock(add, Dock.Right);
                DockPanel.SetDock(_count, Dock.Right);
                row.Children.Add(add);
                row.Children.Add(_count);
                row.Children.Add(_card);
                _body.Content = Col(Lbl("Modèle de carte et nombre d'exemplaires :"), row, Lbl("Cartes de l'automate :"), _cards, del);
                FillCards();
                break;
            case WizardStep.Range:
                _title.Text = "3/5 — Plage d'adresses (premier octet)";
                _in.Text = _w.InputStart.ToString();
                _out.Text = _w.OutputStart.ToString();
                _body.Content = Col(Lbl("Zone d'entrée :"), _in, Lbl("Zone de sortie :"), _out);
                break;
            case WizardStep.Format:
                _title.Text = "4/5 — Format d'adresse";
                _format.SelectedIndex = Math.Max(0, PlcIoWizard.FormatPresets.ToList().FindIndex(p => p.Format == _w.Format));
                _body.Content = Col(Lbl("Notation des adresses :"), _format);
                break;
            default:
                _title.Text = "5/5 — Aperçu";
                _body.Content = new ListBox { ItemsSource = _w.Preview().Select(r => $"{r.Module}   {r.Type} {r.Channel}   {r.Address}").ToList() };
                break;
        }
    }

    private void FillCards() => _cards.ItemsSource = _w.Cards.Select(c => $"{c.Count} × {c.Template.Name}").ToList();
}
