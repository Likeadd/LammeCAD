using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de la liste des révisions.</summary>
public sealed class RevisionRow
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public RevisionRow(RevisionInfo info) => Info = info;

    public RevisionInfo Info { get; }
    public Guid Id => Info.Id;
    public string Name => Info.Name;
    public string Note => Info.Note;
    public string CreatedText => Info.Corrupted && Info.CreatedUtc == default ? "" : Info.CreatedUtc.ToLocalTime().ToString("g", Fr);
    public string CountText => Info.EntityCount.ToString(Fr);
    public string StateText => Info.Corrupted ? Text.Format("revisionvms.005", Info.CorruptionReason) : "";
}

/// <summary>Ligne de la liste des différences (comparaison de révisions).</summary>
public sealed class EntityDiffRow
{
    public EntityDiffRow(EntityDiff diff, string designation, string folio)
    {
        Diff = diff;
        Designation = designation;
        FolioText = folio;
    }

    public EntityDiff Diff { get; }
    public EntityId Id => Diff.Id;
    public string KindText => Diff.Kind switch { DiffKind.Added => Text.Get("revisionvms.004"), DiffKind.Removed => Text.Get("revisionvms.003"), _ => Text.Get("revisionvms.002") };
    public string TypeText => Diff.EntityType;
    public string Designation { get; }
    public string FolioText { get; }
    public string PropertiesText => string.Join(", ", Diff.ChangedProperties);
    public bool Generated => Diff.Generated;
}

/// <summary>
/// Révisions (F-14) : liste, comparaison (listes filtrables, contenu généré replié par défaut), restauration avec aperçu.
/// Une révision n'est pas annulable ; sa restauration l'est, en une étape.
/// </summary>
public sealed class RevisionsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _summary = "";
    private string _filter = "";
    private bool _hideGenerated = true;
    private IReadOnlyList<EntityDiffRow> _all = Array.Empty<EntityDiffRow>();
    private Guid? _selected;

    public RevisionsViewModel(MainViewModel main) => _main = main;

    public ObservableCollection<RevisionRow> Rows { get; } = new();
    public ObservableCollection<EntityDiffRow> DiffRows { get; } = new();

    public string DiffSummary { get => _summary; private set => SetProperty(ref _summary, value); }
    public string FilterText { get => _filter; set { if (SetProperty(ref _filter, value)) ApplyFilter(); } }
    public bool HideGenerated { get => _hideGenerated; set { if (SetProperty(ref _hideGenerated, value)) ApplyFilter(); } }

    /// <summary>Révision choisie dans la liste (cible des commandes sans paramètre).</summary>
    public Guid? SelectedId { get => _selected; set => SetProperty(ref _selected, value); }

    public void Refresh()
    {
        Rows.Clear();
        foreach (var e in _main.Revisions.Entries) Rows.Add(new RevisionRow(e.Info));
        if (_selected is { } id && Rows.All(r => r.Id != id)) SelectedId = null;
        OnPropertyChanged(nameof(Rows));
    }

    /// <summary>Compare deux révisions (ou une révision et l'état courant si <paramref name="to"/> est nul).</summary>
    public void Compare(Guid from, Guid? to)
    {
        var diff = _main.RevisionSvc.Compare(from, to);
        var before = _main.Revisions.Find(from)!.Content.Load();
        var after = to is { } t ? _main.Revisions.Find(t)!.Content.Load() : _main.Doc.Entities.ToList();
        var bd = new EntityDescriber(before);
        var ad = new EntityDescriber(after);
        _all = diff.Entries.Select(e =>
        {
            var d = e.Kind == DiffKind.Removed ? bd : ad;
            return new EntityDiffRow(e, d.Contains(e.Id) ? d.Describe(e.Id) : e.Id.ToString(), d.FolioNumber(e.Id) is { } n ? Text.Format("mvm-commands.033", n) : "");
        }).ToList();
        DiffSummary = Text.Format("revisionvms.001", diff.Count(DiffKind.Added), diff.Count(DiffKind.Removed), diff.Count(DiffKind.Modified));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        DiffRows.Clear();
        var words = _filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var r in _all)
        {
            if (_hideGenerated && r.Generated) continue;
            var hay = $"{r.KindText} {r.TypeText} {r.Designation} {r.FolioText} {r.PropertiesText}";
            if (words.All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase))) DiffRows.Add(r);
        }
    }

    /// <summary>Double-clic : « Aller à » l'entité <b>courante</b> ; absente de l'état courant : message.</summary>
    public bool NavigateTo(EntityDiffRow row) => _main.GoToEntity(row.Id);
}
