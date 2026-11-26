using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VoltCAD.Domain.Layers;

namespace VoltCAD.UI.ViewModels;

/// <summary>Ligne du panneau des calques : les cases « visible » et « verrouillé » écrivent chacune UNE transaction (annulable).</summary>
public sealed class LayerRow : ObservableObject
{
    private readonly LayersViewModel _owner;
    private bool _visible, _locked, _modified;

    internal LayerRow(LayersViewModel owner, LayerState s, bool isCurrent)
    {
        _owner = owner;
        Name = s.Name; _visible = s.Visible; _locked = s.Locked;
        Color = s.Color; Count = s.Count; IsCurrent = isCurrent;
    }

    public string Name { get; }
    public int Count { get; }
    public bool IsCurrent { get; }
    public uint? Color { get; }
    public string ColorText => Color is { } c ? $"#{c & 0xFFFFFFu:X6}" : "";
    public string Marker => IsCurrent ? "►" : "";

    /// <summary>Définition modifiée depuis le dernier enregistrement (posé par l'explorateur).</summary>
    public bool IsModified
    {
        get => _modified;
        internal set { if (SetProperty(ref _modified, value)) OnPropertyChanged(nameof(ModifiedMarker)); }
    }
    public string ModifiedMarker => IsModified ? "●" : "";

    public bool IsVisible
    {
        get => _visible;
        set { if (_visible == value) return; _visible = value; OnPropertyChanged(); _owner.Toggle(Name, visible: value); }
    }

    public bool IsLocked
    {
        get => _locked;
        set { if (_locked == value) return; _locked = value; OnPropertyChanged(); _owner.Toggle(Name, locked: value); }
    }
}

/// <summary>Panneau « Calques » (spec P14 L4-e, <c>ContentId = layers</c>) : état du document, jamais source de vérité.</summary>
public sealed class LayersViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private LayerRow? _selected;
    private bool _rebuilding;

    public LayersViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<LayerRow> Rows { get; } = new();

    /// <summary>Calque sélectionné dans la grille (cible de renommer / supprimer).</summary>
    public LayerRow? Selected { get => _selected; set => SetProperty(ref _selected, value); }

    public void Rebuild()
    {
        var table = LayerTable.Build(_main.Doc.Entities);
        var fresh = table.All.Select(s => (s, cur: string.Equals(s.Name, table.Current, StringComparison.OrdinalIgnoreCase))).ToList();
        bool same = fresh.Count == Rows.Count;
        for (int i = 0; same && i < fresh.Count; i++)
        {
            var r = Rows[i]; var (s, cur) = fresh[i];
            same = r.Name == s.Name && r.IsVisible == s.Visible && r.IsLocked == s.Locked && r.Color == s.Color && r.Count == s.Count && r.IsCurrent == cur;
        }
        if (same) return;
        var keep = Selected?.Name;
        _rebuilding = true;
        try
        {
            Rows.Clear();
            foreach (var (s, cur) in fresh) Rows.Add(new LayerRow(this, s, cur));
            Selected = keep == null ? null : Rows.FirstOrDefault(r => string.Equals(r.Name, keep, StringComparison.OrdinalIgnoreCase));
        }
        finally { _rebuilding = false; }
    }

    internal void Toggle(string name, bool? visible = null, bool? locked = null)
    {
        if (_rebuilding) return;
        _main.ToggleLayer(name, visible, locked);
    }
}
