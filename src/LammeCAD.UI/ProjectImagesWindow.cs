using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Ligne de la liste des images du projet.</summary>
public sealed record ProjectImageRow(ProjectImageInfo Info)
{
    public string Name => Info.Image.Name;
    public string Field => Info.Field ?? Text.Get("tbd.images.noaddress");
    public string Size => $"{Info.Image.PixelWidth} × {Info.Image.PixelHeight} px";
    public string Usage => string.Join(", ", (Info.IsLogo ? new[] { Text.Get("tbd.images.logo") } : Array.Empty<string>()).Concat(Info.UsedBy));
}

/// <summary>Fenêtre « Images du projet » : ajouter, renommer, remplacer, supprimer (si non utilisée). Fine : les actions sont les commandes <c>titleblock.image.*</c>.</summary>
public sealed class ProjectImagesWindow : Window
{
    private readonly MainViewModel _main;
    private readonly ListView _list = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 4, 6, 4) };
    private readonly EventHandler<LammeCAD.Application.Documents.DocumentChangedEventArgs> _onChanged;

    public static void Show(MainViewModel main) =>
        new ProjectImagesWindow(main) { Owner = System.Windows.Application.Current?.MainWindow }.Show();

    internal ProjectImagesWindow(MainViewModel main)
    {
        _main = main;
        Title = Text.Get("tbd.images.title");
        Width = 720; Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Volt.Surface");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        var grid = new GridView();
        foreach (var (key, member, width) in new[] { ("tbd.images.col.name", nameof(ProjectImageRow.Name), 160), ("tbd.images.col.field", nameof(ProjectImageRow.Field), 170),
                     ("tbd.images.col.size", nameof(ProjectImageRow.Size), 100), ("tbd.images.col.usage", nameof(ProjectImageRow.Usage), 220) })
            grid.Columns.Add(new GridViewColumn { Header = Text.Get(key), Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(member) });
        _list.View = grid;
        AutomationProperties.SetName(_list, Text.Get("tbd.images.title"));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6) };
        buttons.Children.Add(Btn("tbd.images.add", () => Run("titleblock.image.add", new ProjectImageArgs())));
        buttons.Children.Add(Btn("tbd.images.rename", Rename));
        buttons.Children.Add(Btn("tbd.images.replace", () => WithSelection(r => Run("titleblock.image.replace", new ProjectImageArgs(Id: r.Info.Image.Id)))));
        buttons.Children.Add(Btn("tbd.images.remove", () => WithSelection(r => Run("titleblock.image.remove", new ProjectImageArgs(Id: r.Info.Image.Id)))));
        buttons.Children.Add(Btn("tbd.close", Close));
        var root = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_status);
        root.Children.Add(_list);
        Content = root;

        _onChanged = (_, _) => Dispatcher.BeginInvoke(new Action(Reload));
        main.Doc.Changed += _onChanged;
        Closed += (_, _) => main.Doc.Changed -= _onChanged;
        Reload();
    }

    private static Button Btn(string key, Action run)
    {
        var b = new Button { Content = Text.Get(key), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2) };
        AutomationProperties.SetName(b, Text.Get(key));
        b.Click += (_, _) => run();
        return b;
    }

    private void Reload()
    {
        var rows = _main.ProjectImages.List().Select(i => new ProjectImageRow(i)).ToList();
        _list.ItemsSource = rows;
        _status.Text = Text.Format("tbd.images.count", rows.Count, LammeCAD.Application.Documents.ProjectDocument.MaxImages);
    }

    private void WithSelection(Action<ProjectImageRow> run)
    {
        if (_list.SelectedItem is ProjectImageRow r) run(r);
        else _status.Text = Text.Get("tbd.images.select");
    }

    private void Run(string command, ProjectImageArgs args)
    {
        _main.Registry.Execute(command, args);
        Reload();
    }

    private void Rename() => WithSelection(r =>
    {
        var name = _main.Ui.PromptText(Text.Get("tbd.images.rename"), Text.Get("tbd.images.rename.label"), r.Info.Image.Name);
        if (name != null) Run("titleblock.image.rename", new ProjectImageArgs(Name: name, Id: r.Info.Image.Id));
    });
}
