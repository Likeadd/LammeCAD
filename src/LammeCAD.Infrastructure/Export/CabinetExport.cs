using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Exports d'armoire (P26) : liste de perçage de porte et estimation thermique, en <see cref="ExportTable"/> prête pour <see cref="LayoutExport.WriteCsv"/>,
/// <see cref="LayoutExport.WriteExcel"/> et <see cref="LayoutExport.WritePdf"/> (plan de perçage en page 1). Les bandeaux
/// (source et avertissement) sont obligatoires dans chaque format. Cellules en texte, neutralisées contre l'injection de formules par <see cref="ReportExport"/>.
/// </summary>
public static class CabinetExport
{
    public const string DrillingTitle = "Perçage de porte";
    public const string ThermalTitle = "Estimation thermique simplifiée";

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Location(IReadOnlyDictionary<EntityId, string> locations, EntityId id) => locations.TryGetValue(id, out var l) ? l : "";

    public static string DrillingStatusText(DrillingStatus s) => s switch
    {
        DrillingStatus.Known => "Connue",
        DrillingStatus.Missing => "Absente",
        DrillingStatus.Unreadable => "Illisible",
        _ => "Centre indéterminé",
    };

    public static ExportTable Drilling(DrillingReport report, IReadOnlyDictionary<EntityId, string> locations)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(locations);
        // colonnes P26 inchangées en tête ; rotation, découpe dans les axes de la porte et dimensions de la porte ajoutées à la fin (lot A), puis position de la porte
        // dans l'armoire et centre de découpe dans l'armoire (lot G)
        var headers = new[] { "Armoire", "Porte", "Repère", "Article", "Centre X (mm)", "Centre Y (mm)", "Forme", "Découpe (mm)", "État", "Détail", "Rotation (°)", "Découpe posée (mm)", "Dimensions porte (mm)",
            "Position porte (mm)", "Centre dans l'armoire (mm)" };
        var rows = report.Rows.Select(r => new ExportRow(new[]
        {
            new ExportCell(Location(locations, r.Enclosure)), new ExportCell(r.Door.ToString(CultureInfo.InvariantCulture)), new ExportCell(r.Tag), new ExportCell(r.Article),
            new ExportCell(N(r.Center.X)), new ExportCell(N(r.Center.Y)),
            new ExportCell(r.Shape == null ? "" : r.Shape == CutoutShape.Round ? "Ronde" : "Rectangulaire"), new ExportCell(r.CutoutText),
            new ExportCell(DrillingStatusText(r.Status) + (r.OutsideDoor ? " (dépasse de la porte)" : "")), new ExportCell(r.Detail),
            new ExportCell(r.RotationDegrees.ToString(CultureInfo.InvariantCulture)), new ExportCell(r.PlacedText),
            new ExportCell(r.DoorWidth > 0 ? N(r.DoorWidth) + " × " + N(r.DoorHeight) : ""),
            new ExportCell(N(r.DoorPosition.X) + " ; " + N(r.DoorPosition.Y)),
            new ExportCell(r.Status == DrillingStatus.Known ? N(r.EnclosureCenter.X) + " ; " + N(r.EnclosureCenter.Y) : ""),
        }, ExportRowKind.Data, Error: false, Warning: r.Status != DrillingStatus.Known || r.OutsideDoor)).ToList();
        var banners = new List<string> { "Source : " + DoorDrilling.Source };
        if (report.Unknown > 0) banners.Add($"{report.Unknown} appareil(s) sans découpe connue : aucune valeur par défaut, à compléter dans l'article (caractéristique « Perçage » ou « Découpe »).");
        if (report.Outside > 0) banners.Add($"{report.Outside} découpe(s) dépassant de la porte : position ou dimensions de porte à vérifier.");
        banners.Add(LayoutReport.Disclaimer);
        return new ExportTable(DrillingTitle, headers, rows, Banners: banners);
    }

    public static ExportTable Thermal(ThermalReport report, IReadOnlyDictionary<EntityId, string> locations)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(locations);
        var headers = new[] { "Armoire", "Repère", "Article", "Puissance dissipée (W)", "Articles sans valeur", "Détail" };
        var rows = new List<ExportRow>();
        foreach (var r in report.Rows)
            rows.Add(new ExportRow(new[]
            {
                new ExportCell(Location(locations, r.Enclosure)), new ExportCell(r.Tag), new ExportCell(r.Article), new ExportCell(N(r.Power)),
                new ExportCell(r.MissingArticles.ToString(CultureInfo.InvariantCulture)), new ExportCell(r.Detail),
            }, ExportRowKind.Data, Error: false, Warning: !r.Complete));
        foreach (var s in report.Summaries)
        {
            string rise = s.Rise is { } dt ? (s.LowerBound ? "≥ " : "") + N(Math.Round(dt, 1)) + " K" : "non estimé";
            rows.Add(new ExportRow(new[]
            {
                new ExportCell(s.Location), new ExportCell("Total" + (s.LowerBound ? " (borne inférieure)" : "")), new ExportCell(""),
                new ExportCell(N(s.Power)), new ExportCell(s.Unknown.ToString(CultureInfo.InvariantCulture)),
                new ExportCell($"Échauffement estimé : {rise}" + (s.Area is { } a ? $" ; surface d'échange {N(Math.Round(a, 2))} m² ; k = {N(s.K ?? 0)} W/(m²·K)" : "") + (s.Note.Length > 0 ? " ; " + s.Note : "")
                    + (s.Cooling is { } c ? (!c.Needed ? $" ; convection naturelle suffisante pour {N(s.MaxInside ?? 0)} °C"
                        : $" ; climatiseur ≥ {N(Math.Ceiling(c.Power))} W" + (c.Airflow is { } v ? $" ou ventilateur ≥ {N(Math.Ceiling(v))} m³/h" : " (ventilation impossible : ambiante trop chaude)")
                          + $" pour {N(s.MaxInside ?? 0)} °C à {N(s.Ambient ?? 0)} °C ambiants") : "")),
            }, ExportRowKind.Total, Warning: s.LowerBound));
        }
        return new ExportTable(ThermalTitle, headers, rows, Banners: new[] { ThermalReport.Disclaimer, "Source : " + ThermalEstimate.Source, "Refroidissement : " + ThermalEstimate.CoolingSource });
    }
}
