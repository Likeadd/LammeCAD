using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Variants;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>Ligne de la liste ; <see cref="Id"/> nul : tout le projet.</summary>
public sealed record VariantRow(string? Id, string Name, string Detail, bool IsActive);

/// <summary>Fenêtre des variantes : liste, actions et comparaison de deux nomenclatures.</summary>
public sealed class VariantsViewModel : ObservableObject
{
    private string? _selected, _compareWith;
    private string _summary = "";

    public VariantsViewModel(MainViewModel main)
    {
        Main = main;
        _selected = VariantTable.Of(main.Doc.Info).Active?.Id;
        Refresh();
    }

    public MainViewModel Main { get; }
    public IReadOnlyList<VariantRow> Rows { get; private set; } = Array.Empty<VariantRow>();
    public ObservableCollection<DiffRow> Diff { get; } = new();
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public VariantRow Selected => Rows.FirstOrDefault(r => r.Id == _selected) ?? Rows[0];
    /// <summary>Côté « avant » de la comparaison ; nul : tout le projet.</summary>
    public string? CompareWith { get => _compareWith; set { if (_compareWith != value) { _compareWith = value; Refresh(); } } }
    public bool IsReadOnly => Main.Doc.IsReadOnly;

    public event Action? Changed;

    public void Select(string? id) { _selected = id; Refresh(); }

    /// <summary>Recalcule tout : appelé après chaque modification du projet.</summary>
    public void Refresh()
    {
        var doc = Main.Doc;
        var t = VariantTable.Of(doc.Info);
        if (t.Variants.All(v => v.Id != _selected)) _selected = null;
        if (t.Variants.All(v => v.Id != _compareWith)) _compareWith = null;
        var rows = new List<VariantRow> { new(null, Text.Get("variant.all"), Text.Format("variant.detail.all", doc.Folios.Count()), t.Active == null) };
        foreach (var v in t.Variants)
        {
            int hidden = t.Members.Count(m => !m.Value.Contains(v.Id) && doc.Contains(m.Key)), folios = doc.Folios.Count(f => t.Includes(v.Id, f));
            rows.Add(new VariantRow(v.Id, v.Name, Text.Format("variant.detail", folios, hidden, t.Articles.Keys.Count(k => k.Variant == v.Id)), t.Active?.Id == v.Id));
        }
        Rows = rows;
        Compare();
        Changed?.Invoke();
    }

    private void Compare()
    {
        Diff.Clear();
        if (Rows.Count == 1) { Summary = Text.Get("variant.empty"); return; }
        if (_compareWith == _selected) { Summary = Text.Get("variant.compare.same"); return; }
        if (Main.Doc.InTransaction) return;
        var d = BomComparer.Compare(Main.ReportSvc.BuildBomOf(_compareWith), Main.ReportSvc.BuildBomOf(_selected));
        foreach (var l in d.Lines)
            Diff.Add(new DiffRow(l.Reference, Text.Get(l.Kind switch { BomChangeKind.Added => "reportvms.051", BomChangeKind.Removed => "reportvms.050", _ => "variant.compare.changed" }),
                ReportTexts.Qty(l.OldQuantity), ReportTexts.Qty(l.NewQuantity), ReportTexts.Money(l.DeltaTotal),
                string.Join(" ", l.TagsAdded.Select(x => "+" + x).Concat(l.TagsRemoved.Select(x => "-" + x)))));
        Summary = d.IsEmpty ? Text.Get("variant.compare.none")
            : Text.Format("variant.compare.summary", d.Lines.Count, ReportTexts.Money(d.OldTotal), ReportTexts.Money(d.NewTotal), ReportTexts.Money(d.DeltaTotal));
    }

    public void Create(bool copy)
    {
        var source = copy ? Selected : null;
        var suggestion = source != null ? Text.Format("variant.copy.name", source.Name) : Text.Format("variant.new.name", Rows.Count);
        if (Main.Ui.PromptText(Text.Get(copy ? "variant.copy" : "variant.new"), Text.Get("variant.name"), suggestion) is not { } name) return;
        _selected = Main.Variants.Create(name, source?.Id).Id;
        Refresh();
    }

    public void Rename()
    {
        if (Selected.Id is not { } id || Main.Ui.PromptText(Text.Get("variant.rename"), Text.Get("variant.name"), Selected.Name) is not { } name) return;
        Main.Variants.Rename(id, name);
        Refresh();
    }

    public void Delete()
    {
        if (Selected.Id is not { } id || !Main.Ui.AskYesNo(Text.Format("variant.ask.delete", Selected.Name), warning: true)) return;
        Main.Variants.Delete(id);
        Refresh();
    }

    public void Activate(string? id) { Main.ActivateVariant(id); _selected = id; Refresh(); }

    public void Export() => Main.ExportTable("comparaison-variantes", new ExportSheet("Comparaison",
        new[] { "reportwindows.024", "reportwindows.046", "reportwindows.045", "reportwindows.044", "reportwindows.043", "reportwindows.042" }.Select(k => Text.Get(k)).ToList(),
        Diff.Select(r => (IReadOnlyList<string>)new[] { r.Reference, r.Kind, r.OldQuantity, r.NewQuantity, r.DeltaTotal, r.Tags }).ToList()));
}
