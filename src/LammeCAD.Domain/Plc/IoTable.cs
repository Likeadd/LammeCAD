using System.Globalization;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

/// <summary>Ligne de table d'E/S. <see cref="Location"/> : emplacement du symbole de la voie ; <see cref="DeviceLocation"/> : de l'appareil raccordé.</summary>
public sealed record IoRow(
    EntityId Point, EntityId Plc, EntityId Module, string PlcTag, string ModuleTag, IoType Type, int Channel,
    string Address, string Signal, string Comment, string Device, string Location, string DeviceLocation)
{
    /// <summary>Cellules dans l'ordre de <see cref="IoTable.Columns"/>.</summary>
    public ValueList<string> Cells() => ValueList.Of(PlcTag, ModuleTag, Address, Type.ToString(), Channel.ToString(CultureInfo.InvariantCulture),
        Signal, Comment, Device, Location, DeviceLocation);
}

/// <summary>Table d'E/S neutre, prête pour un export tableur/CSV (spec phase 5 § Table d'E/S).</summary>
public sealed class IoTable
{
    public static readonly ValueList<string> Columns =
        ValueList.Of("Automate", "Carte", "Adresse", "Type", "Canal", "Signal", "Commentaire", "Appareil", "Emplacement", "Emplacement appareil");

    private IoTable(List<IoRow> rows) => Rows = rows.AsReadOnly();

    public IReadOnlyList<IoRow> Rows { get; }

    public static IoTable Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(potentials);
        var all = Snapshot.Index(entities);
        var devices = DeviceModel.Build(all.Values, catalog);
        var points = all.Values.OfType<IoPoint>().GroupBy(p => p.ModuleId).ToDictionary(g => g.Key, g => g.ToList());
        var targets = new Dictionary<EntityId, LinkTarget>();
        foreach (var list in points.Values)
            foreach (var p in list)
                if (p.Symbol is { } link && Links.Resolve(link, all, catalog, out _) is { } t) targets[p.Id] = t;
        var linkedSymbols = targets.Values.Select(t => t.Symbol.Id).ToHashSet();

        var xfmt = CrossRefFormats.Of(all.Values);
        var flabels = LammeCAD.Domain.Dossier.FolioNumbering.LabelsOf(all.Values);
        string Loc(SymbolInstance s) => CrossRefText.Location(FolioGrid.Locate(all.GetValueOrDefault(s.FolioId) as Folio, s.FolioId, s.Position), xfmt, flabels);

        var rows = new List<IoRow>();
        foreach (var plc in all.Values.OfType<PlcDevice>().OrderBy(d => d.Tag, StringComparer.Ordinal).ThenBy(d => d.Id.Value))
            foreach (var m in PlcAddressing.ModulesOf(all, plc.Id))
                foreach (var p in (points.GetValueOrDefault(m.Id) ?? new()).OrderBy(p => p.Type).ThenBy(p => p.Channel).ThenBy(p => p.Id.Value))
                {
                    string device = "", location = "", deviceLocation = "";
                    if (targets.TryGetValue(p.Id, out var t))
                    {
                        location = Loc(t.Symbol);
                        var found = new SortedDictionary<string, SymbolInstance>(StringComparer.Ordinal);
                        foreach (var pin in t.Pins)
                            foreach (var n in potentials.OfPin(t.Symbol.Id, pin)?.Members ?? default)
                                if (!n.IsWire && !linkedSymbols.Contains(n.Entity) && devices.DeviceOf(n.Entity) is { Tag.Length: > 0 } d
                                    && all.GetValueOrDefault(n.Entity) is SymbolInstance s
                                    && (!found.TryGetValue(d.Tag, out var prev) || s.Id.Value.CompareTo(prev.Id.Value) < 0))
                                    found[d.Tag] = s;
                        device = string.Join(", ", found.Keys);
                        if (found.Count > 0) deviceLocation = Loc(found.First().Value);
                    }
                    rows.Add(new IoRow(p.Id, plc.Id, m.Id, plc.Tag, PlcAddressing.ModuleLabel(m), p.Type, p.Channel, p.Address, p.Signal, p.Comment, device, location, deviceLocation));
                }
        return new IoTable(rows);
    }
}

/// <summary>Folios d'E/S d'un automate, dessinés en primitives (ADR-0006 § 12). Régénération idempotente (calque <see cref="LayerOf"/>).</summary>
public static class PlcIoFolioGenerator
{
    public static string LayerOf(EntityId plc) => $"gen.plc.{plc}";

    /// <summary><paramref name="table"/> : table d'E/S du même instantané (<see cref="IoTable.Build"/>).</summary>
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId plcId, IoTable table, GeneratedFolioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        var all = Snapshot.Index(entities);
        var b = new PageBuilder(plcId, LayerOf(plcId), FolioKind.Plc, options ?? new GeneratedFolioOptions());
        b.TitlesLike(t => t.StartsWith("Automate ", StringComparison.Ordinal) && t.Contains(" — E/S ", StringComparison.Ordinal));
        if (all.GetValueOrDefault(plcId) is not PlcDevice plc) return b.Diff(all);
        var lines = new List<(IoRow? Header, IoRow Row)>();
        EntityId? module = null;
        foreach (var r in table.Rows.Where(r => r.Plc == plcId))
        {
            if (r.Module != module) lines.Add((r, r));
            lines.Add((null, r));
            module = r.Module;
        }
        if (lines.Count == 0) return b.Diff(all);

        int perPage = b.Options.RowsPerPage, pages = b.Options.PagesFor(lines.Count);
        double w = b.UsableWidth, x0 = b.X0, h = b.Options.RowHeight;
        double X(double f) => x0 + (f * w);
        var heads = new[] { ("Adresse", 0.0), ("Type", 0.12), ("Signal", 0.18), ("Commentaire", 0.40), ("Appareil", 0.70), ("Emplacement", 0.85) };
        var folioOf = new EntityId[pages];
        for (int p = 0; p < pages; p++)
        {
            var f = folioOf[p] = b.NewPage($"{plc.Tag} E/S {p + 1}/{pages}", $"Automate {plc.Tag} — E/S {p + 1}/{pages}");
            b.Text(f, "h", "title", x0 + 2, FolioFrame.InnerMargin + 8, $"Automate {plc.Tag}  {plc.Family}".TrimEnd(), 5);
            for (int c = 0; c < heads.Length; c++) b.Text(f, "h", $"c{c}", X(heads[c].Item2) + 1, FolioFrame.InnerMargin + 22, heads[c].Item1);
            b.Shape(f, "h", "rule", ShapeKind.Line, 0, false, new Point2(x0, FolioFrame.InnerMargin + 26), new Point2(x0 + w, FolioFrame.InnerMargin + 26));
        }
        for (int i = 0; i < lines.Count; i++)
        {
            var f = folioOf[i / perPage];
            double y = b.RowY(i % perPage), ym = y + (h / 2);
            var slot = $"r{i % perPage}";
            var (head, r) = lines[i];
            if (head != null)
            {
                var m = all.GetValueOrDefault(head.Module) as IoModule;
                b.Text(f, slot, "module", x0 + 1, ym, $"Carte {head.ModuleTag}  {m?.Designation}".TrimEnd(), 3);
                continue;
            }
            b.Shape(f, slot, "box", ShapeKind.Rect, 0, false, new Point2(X(0), y + 0.5), new Point2(X(0.10), y + h - 0.5));
            b.Text(f, slot, "addr", X(0.05), ym, r.Address.Length > 0 ? r.Address : "?", 2.5, TextAnchor.Center);
            b.Text(f, slot, "type", X(0.12) + 1, ym, string.Create(CultureInfo.InvariantCulture, $"{r.Type}{r.Channel}"));
            b.Text(f, slot, "signal", X(0.18) + 1, ym, r.Signal);
            b.Text(f, slot, "comment", X(0.40) + 1, ym, r.Comment);
            b.Text(f, slot, "device", X(0.70) + 1, ym, r.Device.Length > 0 ? $"→ {r.Device}" : "");
            b.Text(f, slot, "loc", X(0.85) + 1, ym, r.DeviceLocation.Length > 0 ? r.DeviceLocation : r.Location);
        }
        return b.Diff(all);
    }
}
