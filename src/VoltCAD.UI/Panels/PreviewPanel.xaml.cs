using System.Windows;
using System.Windows.Controls;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI.Panels;

/// <summary>Aperçu du symbole sélectionné dans la bibliothèque. Reçoit le ViewModel par <c>DataContext</c>.</summary>
public partial class PreviewPanel : UserControl
{
    private MainViewModel? _bound;

    public PreviewPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Bind(e.NewValue as MainViewModel);
        UpdateEmpty();
    }

    private void Bind(MainViewModel? vm)
    {
        if (vm == null || ReferenceEquals(vm, _bound)) return;
        _bound = vm;
        Preview.Bind(vm);
        vm.Library.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryViewModel.SelectedKey)) UpdateEmpty(); };
        UpdateEmpty();
    }

    private void UpdateEmpty() => PreviewEmpty.Visibility = Preview.HasSymbol ? Visibility.Collapsed : Visibility.Visible;
}
