using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI.Panels;

/// <summary>Aperçu et fiche du symbole sélectionné dans la bibliothèque. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class PreviewPanel : UserControl
{
    private MainViewModel? _bound;

    public PreviewPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        Update();
    }

    private void Bind(MainViewModel? vm)
    {
        if (vm == null || ReferenceEquals(vm, _bound)) return;
        _bound = vm;
        Preview.Bind(vm);
        vm.Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LibraryViewModel.SelectedKey) or nameof(LibraryViewModel.SelectedIsFavorite) or nameof(LibraryViewModel.Details)) Update();
        };
        Update();
    }

    private void Update()
    {
        PreviewEmpty.Visibility = Preview.HasSymbol ? Visibility.Collapsed : Visibility.Visible;
        Card.Visibility = _bound?.Library.Details != null ? Visibility.Visible : Visibility.Collapsed;
        bool favorite = _bound?.Library.SelectedIsFavorite == true;
        // étoile pleine ou vide : l'état ne tient pas à la couleur
        FavoriteButton.Content = favorite ? "★" : "☆";
        var label = Text.Get(favorite ? "library.favorite.remove" : "library.favorite.add");
        FavoriteButton.ToolTip = label;
        AutomationProperties.SetName(FavoriteButton, label);
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (_bound?.Library.SelectedKey is { } key) _bound.Library.ToggleFavorite(key);
    }
}
