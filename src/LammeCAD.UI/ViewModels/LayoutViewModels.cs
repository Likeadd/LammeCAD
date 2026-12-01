using LammeCAD.Application.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;

namespace LammeCAD.UI.ViewModels;

/// <summary>Paramètres des commandes F-12 (le paramètre nul ouvre la saisie ; un paramètre explicite sert aux tests et aux scripts).</summary>
public sealed record NewEnclosureArgs(Enclosure Template);
/// <summary>Paramètre de <c>layout.view.place</c> : armoire, faces à afficher (nul : celles sans vue sur le folio actif) et échelle facultative.</summary>
public sealed record NewViewArgs(EntityId Enclosure, IReadOnlyList<LayoutFace>? Faces = null, int? Scale = null, int Sheet = 1);
public sealed record NewLayoutItemArgs(Dimensions Size, string? Article = null, string Label = "");
public sealed record MountArgs(EntityId Item, EntityId Rail);
public sealed record NewDimensionArgs(EntityId Enclosure, LayoutFace Face, Point2 Start, Point2 End, double Offset = 10, int Sheet = 1);
public sealed record ExportLayoutArgs(string Path, EntityId? Enclosure = null);

/// <summary>
/// Brouillon d'armoire (formulaire, dimensions en mm). Aucune dimension par défaut : le formulaire est pré-rempli avec la dernière armoire
/// saisie, jamais avec une valeur inventée ; une dimension vide est refusée. Les seuils (écart, marge) sont saisis, sans valeur normative.
/// </summary>
public sealed class EnclosureDraft
{
    public string Location = "", Description = "", Width = "", Height = "", Depth = "", PlateWidth = "", PlateHeight = "", UsableDepth = "0", Article = "", MinGap = "0", EdgeMargin = "0", Plates = "1", Doors = "1";

    public static EnclosureDraft From(Enclosure? e) => e == null ? new EnclosureDraft() : new EnclosureDraft
    {
        Location = e.Location, Description = e.Description, Width = FormParse.Num(e.Width), Height = FormParse.Num(e.Height), Depth = FormParse.Num(e.Depth),
        PlateWidth = FormParse.Num(e.PlateWidth), PlateHeight = FormParse.Num(e.PlateHeight), UsableDepth = FormParse.Num(e.UsableDepth), Article = e.ArticleRef ?? "",
        MinGap = FormParse.Num(e.Rules.MinGap), EdgeMargin = FormParse.Num(e.Rules.EdgeMargin),
        Plates = e.Plates.ToString(System.Globalization.CultureInfo.InvariantCulture), Doors = e.Doors.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(Text.Get("layoutvms.037"), () => Location, v => Location = v),
        new FormField(Text.Get("layoutvms.036"), () => Description, v => Description = v),
        new FormField(Text.Get("layoutvms.035"), () => Width, v => Width = v),
        new FormField(Text.Get("layoutvms.034"), () => Height, v => Height = v),
        new FormField(Text.Get("layoutvms.033"), () => Depth, v => Depth = v),
        new FormField(Text.Get("layoutvms.032"), () => PlateWidth, v => PlateWidth = v),
        new FormField(Text.Get("layoutvms.031"), () => PlateHeight, v => PlateHeight = v),
        new FormField(Text.Get("layoutvms.030"), () => UsableDepth, v => UsableDepth = v),
        new FormField(Text.Get("layoutvms.029"), () => Article, v => Article = v),
        new FormField(Text.Get("layoutvms.028"), () => MinGap, v => MinGap = v),
        new FormField(Text.Get("layoutvms.027"), () => EdgeMargin, v => EdgeMargin = v),
        new FormField(Text.Get("lp24.f.plates"), () => Plates, v => Plates = v),
        new FormField(Text.Get("lp24.f.doors"), () => Doors, v => Doors = v),
    };

    private static int Count(string name, string text)
    {
        var v = FormParse.Number(name, text);
        return v == Math.Floor(v) && v >= 1 && v <= Enclosure.MaxSheets ? (int)v : throw new ArgumentException(Text.Format("lp24.count.invalid", name, Enclosure.MaxSheets));
    }

    /// <summary>Armoire modifiée ; saisie invalide ou armoire incohérente → <see cref="ArgumentException"/> en français.</summary>
    public Enclosure Apply(Enclosure @base)
    {
        var e = @base with
        {
            Location = Location.Trim(), Description = Description, Width = FormParse.Number(Text.Get("outputwindows.013"), Width), Height = FormParse.Number(Text.Get("outputwindows.012"), Height),
            Depth = FormParse.Number(Text.Get("layoutvms.014"), Depth), PlateWidth = FormParse.Number(Text.Get("layoutvms.026"), PlateWidth), PlateHeight = FormParse.Number(Text.Get("layoutvms.025"), PlateHeight),
            UsableDepth = FormParse.Number(Text.Get("layoutvms.024"), UsableDepth), ArticleRef = string.IsNullOrWhiteSpace(Article) ? null : Article.Trim(),
            Rules = new LayoutRules(FormParse.Number(Text.Get("layoutvms.023"), MinGap), FormParse.Number(Text.Get("layoutvms.022"), EdgeMargin)),
            Plates = Count(Text.Get("lp24.f.plates"), Plates), Doors = Count(Text.Get("lp24.f.doors"), Doors),
        };
        if (e.Error() is { } err) throw new ArgumentException(Text.Get("layoutvms.021") + err);
        return e;
    }
}

/// <summary>Brouillon d'un rail, d'une goulotte ou d'un accessoire : longueur, hauteur et profondeur (mm) saisies, article et libellé facultatifs.</summary>
public sealed class OwnItemDraft
{
    public string Length = "", Height = "", Depth = "", Article = "", Label = "";

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(Text.Get("layoutvms.020"), () => Length, v => Length = v), new FormField(Text.Get("layoutvms.019"), () => Height, v => Height = v),
        new FormField(Text.Get("layoutvms.018"), () => Depth, v => Depth = v), new FormField(Text.Get("layoutvms.017"), () => Article, v => Article = v),
        new FormField(Text.Get("layoutvms.016"), () => Label, v => Label = v),
    };

    public NewLayoutItemArgs Apply()
    {
        var size = new Dimensions(FormParse.Number(Text.Get("layoutvms.015"), Length), FormParse.Number(Text.Get("outputwindows.012"), Height), FormParse.Number(Text.Get("layoutvms.014"), Depth));
        foreach (var (v, n) in new[] { (size.Width, Text.Get("layoutvms.015")), (size.Height, Text.Get("outputwindows.012")), (size.Depth, Text.Get("layoutvms.014")) })
            if (!(v > 0 && v <= 100_000)) throw new ArgumentException(Text.Format("layoutvms.013", n));
        return new NewLayoutItemArgs(size, string.IsNullOrWhiteSpace(Article) ? null : Article.Trim(), Label.Trim());
    }
}

/// <summary>Brouillon de cote : deux points de face (mm) et décalage ; la valeur affichée est recalculée par le dessin.</summary>
public sealed class DimensionDraft
{
    public string X1 = "", Y1 = "", X2 = "", Y2 = "", Offset = "10";

    public IReadOnlyList<FormField> Fields => new[]
    {
        new FormField(Text.Get("layoutvms.012"), () => X1, v => X1 = v), new FormField(Text.Get("layoutvms.011"), () => Y1, v => Y1 = v),
        new FormField(Text.Get("layoutvms.010"), () => X2, v => X2 = v), new FormField(Text.Get("layoutvms.009"), () => Y2, v => Y2 = v),
        new FormField(Text.Get("layoutvms.008"), () => Offset, v => Offset = v),
    };

    public (Point2 Start, Point2 End, double Offset) Apply() =>
        (new Point2(FormParse.Number(Text.Get("layoutvms.007"), X1), FormParse.Number(Text.Get("layoutvms.006"), Y1)), new Point2(FormParse.Number(Text.Get("layoutvms.005"), X2), FormParse.Number(Text.Get("layoutvms.004"), Y2)),
            FormParse.Number(Text.Get("layoutvms.003"), Offset));
}

public sealed record EnclosureRow(EntityId Id, string Text);

/// <summary>Ligne de la liste « À placer » : objet existant qui n'est dans aucune armoire.</summary>
public sealed record PlaceRow(LayoutPlaceable Item, string Text);

/// <summary>Ligne de la liste d'implantation (cellules texte au format français).</summary>
public sealed record LayoutGridRow(LayoutRow Row)
{
    public IReadOnlyList<string> Cells => Row.Cells();
}

public sealed record LayoutIssueRow(LayoutIssueKind Kind, string KindText, string Subject, string Detail, EntityId Target);

/// <summary>
/// Panneau d'implantation : armoires, liste « À placer », liste d'implantation et anomalies. Les contrôles sont géométriques sur des seuils
/// saisis : le bandeau <see cref="Disclaimer"/> est affiché en permanence (aucune conformité normative).
/// </summary>
public sealed class LayoutPanelViewModel : ObservableObject
{
    private readonly MainViewModel _vm;
    private string _status = "";
    private EntityId? _selectedEnclosure;
    private PlaceRow? _selectedPlaceable;

    public LayoutPanelViewModel(MainViewModel vm) { _vm = vm; }

    public string Disclaimer => Text.Get("x.disclaimer.layout");
    public IReadOnlyList<string> Columns => LayoutTable.Columns;
    public ObservableCollection<EnclosureRow> Enclosures { get; } = new();
    public ObservableCollection<PlaceRow> ToPlace { get; } = new();
    public ObservableCollection<LayoutGridRow> Rows { get; } = new();
    public ObservableCollection<LayoutIssueRow> Issues { get; } = new();

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public EntityId? SelectedEnclosure { get => _selectedEnclosure; set => SetProperty(ref _selectedEnclosure, value); }
    public PlaceRow? SelectedPlaceable { get => _selectedPlaceable; set => SetProperty(ref _selectedPlaceable, value); }

    private static string Location(Enclosure e) => LayoutTextOf(e.Location) is { Length: > 0 } l ? "+" + l : Text.Get("layoutvms.002");
    private static string LayoutTextOf(string s) => (s ?? "").Trim().TrimStart('+').Trim();

    /// <summary>Recalcule les listes à partir de l'état courant (jamais d'écriture dans le document).</summary>
    public void Refresh()
    {
        var svc = _vm.LayoutSvc;
        var selected = _selectedEnclosure;
        Enclosures.Clear();
        foreach (var e in svc.Enclosures.OrderBy(e => LayoutTextOf(e.Location), StringComparer.Ordinal).ThenBy(e => e.Id.Value))
            Enclosures.Add(new EnclosureRow(e.Id, $"{Location(e)} — {FormParse.Num(e.Width)} × {FormParse.Num(e.Height)} × {FormParse.Num(e.Depth)} mm"));
        if (selected is { } s && Enclosures.All(r => r.Id != s)) SelectedEnclosure = null;

        ToPlace.Clear();
        foreach (var p in svc.ToPlace)
            ToPlace.Add(new PlaceRow(p, $"{(p.Tag.Length > 0 ? p.Tag : "(sans repère)")} — {LayoutTable.KindLabel(p.Kind)}{(p.Location.Length > 0 ? " — +" + p.Location : "")}{(p.ArticleText.Length == 0 ? " — " + Text.Get("lp.row.noarticle") : "")}"));
        SelectedPlaceable = null;

        var table = SelectedEnclosure is { } sel ? svc.TableFor(sel) : svc.Table;
        Rows.Clear();
        foreach (var r in table.Rows) Rows.Add(new LayoutGridRow(r));
        var names = table.Rows.ToDictionary(r => r.Item, r => $"{r.Kind} {r.Tag}".Trim());

        Issues.Clear();
        var report = SelectedEnclosure is { } se ? svc.ReportFor(se) : svc.Report;
        foreach (var i in report.Issues)
            Issues.Add(new LayoutIssueRow(i.Kind, LayoutTable.Label(i), SubjectText(i.Subject, names), i.Detail, i.Subject));
        Status = Text.Format("layoutvms.001", svc.Enclosures.Count, table.Rows.Count, ToPlace.Count, Issues.Count, Text.Get("x.disclaimer.layout"))
            + (svc.Orphans.Count > 0 ? " " + Text.Format("lp.status.orphans", svc.Orphans.Count) : "");
    }

    private string SubjectText(EntityId id, IReadOnlyDictionary<EntityId, string> names)
    {
        if (names.TryGetValue(id, out var n)) return n;
        if (_vm.Doc.Get(id) is Enclosure e) return Location(e);
        return _vm.LayoutSvc.Context.Placeables.FirstOrDefault(p => p.DeviceId == id) is { } p ? p.Tag : _vm.SubjectName(id);
    }
}
