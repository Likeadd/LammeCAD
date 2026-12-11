using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

/// <summary>
/// Ligne de la carte d'adresses : une carte dans une zone (entrée ou sortie). Les cartes sans voie dans la zone n'ont pas de ligne.
/// <c>Issues</c> : noms des anomalies de la carte dans la zone, séparés par « ; » (ordre ordinal).
/// </summary>
public sealed record AddressMapRow(string PlcTag, string ModuleLabel, int Rack, int Slot, IoZone Zone, int FirstByte, int LastByte,
    int DigitalUsed, int DigitalFree, int AnalogUsed, int AnalogFree, string FirstAddress, string LastAddress, string Issues)
{
    /// <summary>Cellules dans l'ordre de <see cref="PlcAddressMap.Columns"/>.</summary>
    public ValueList<string> Cells() => ValueList.Of(PlcTag, ModuleLabel, Rack.ToString(CultureInfo.InvariantCulture), Slot.ToString(CultureInfo.InvariantCulture),
        Zone == IoZone.Input ? "Entrée" : "Sortie", FirstByte.ToString(CultureInfo.InvariantCulture), LastByte.ToString(CultureInfo.InvariantCulture),
        DigitalUsed.ToString(CultureInfo.InvariantCulture), DigitalFree.ToString(CultureInfo.InvariantCulture),
        AnalogUsed.ToString(CultureInfo.InvariantCulture), AnalogFree.ToString(CultureInfo.InvariantCulture), FirstAddress, LastAddress, Issues);
}

/// <summary>
/// Carte d'adresses des automates (spec P13 § 6). Les plages viennent de <see cref="PlcAddressing.Ranges"/> (même routine que le plan d'adressage).
/// Recouvrements et collisions sont signalés, jamais corrigés (ADR-0006 § 8). Rapport à la demande, indépendant de l'ordre des entités.
/// </summary>
public sealed class PlcAddressMap
{
    public static readonly ValueList<string> Columns = ValueList.Of("Automate", "Carte", "Rack", "Emplacement", "Zone", "Premier octet", "Dernier octet",
        "TOR utilisées", "TOR libres", "Analogiques utilisées", "Analogiques libres", "Première adresse", "Dernière adresse", "Anomalies");

    private PlcAddressMap(List<AddressMapRow> rows, IReadOnlyList<PlcIssue> issues)
    {
        Rows = rows.AsReadOnly();
        Issues = issues;
    }

    public IReadOnlyList<AddressMapRow> Rows { get; }
    public IReadOnlyList<PlcIssue> Issues { get; }

    public static PlcAddressMap Build(IReadOnlyList<Entity> all, ISymbolCatalog? catalog)
    {
        ArgumentNullException.ThrowIfNull(all);
        var index = Snapshot.Index(all);
        var issues = PlcAddressing.Check(all, catalog);
        var ranges = PlcAddressing.Ranges(all, catalog);
        var pointsByModule = all.OfType<IoPoint>().GroupBy(p => p.ModuleId).ToDictionary(g => g.Key, g => g.ToList());
        var rows = new List<AddressMapRow>();
        foreach (var r in ranges)
        {
            if (r.LastByte < r.FirstByte) continue;
            var plc = (PlcDevice)index[r.Plc];
            var m = (IoModule)index[r.Module];
            var pts = pointsByModule.GetValueOrDefault(m.Id) ?? new();
            bool input = r.Zone == IoZone.Input;
            var digital = input ? IoType.DI : IoType.DO;
            var analog = input ? IoType.AI : IoType.AO;
            long Cap(IoType t) => m.Blocks.Count > 0
                ? m.Blocks.Where(b => b.Type == t).Sum(b => (long)b.Count)
                : pts.Where(p => p.Type == t && p.Channel <= PlcAddressing.MaxChannel).Select(p => (long)p.Channel + 1).DefaultIfEmpty(0).Max();
            long dCap = Cap(digital), aCap = Cap(analog);
            int dUsed = pts.Count(p => p.Type == digital && p.Symbol != null), aUsed = pts.Count(p => p.Type == analog && p.Symbol != null);
            var (first, last) = Bounds(plc.Addressing, m, r, digital, analog, dCap, aCap);
            var kinds = new SortedSet<string>(StringComparer.Ordinal);
            var ids = pts.Where(p => p.Type == digital || p.Type == analog).Select(p => p.Id).ToHashSet();
            if (plc.Addressing?.IsPositional != true && ranges.Any(o => o.Module != r.Module && o.Plc == r.Plc && o.Zone == r.Zone && o.LastByte >= o.FirstByte && o.FirstByte <= r.LastByte && r.FirstByte <= o.LastByte))
                kinds.Add(PlcIssueKind.ModuleOverlap.ToString());   // les deux cartes d'un recouvrement sont marquées (le contrôle ne cite que la seconde)
            foreach (var i in issues)
            {
                bool mine = i.Kind switch
                {
                    PlcIssueKind.DuplicateAddress or PlcIssueKind.Unaddressed or PlcIssueKind.ChannelOutOfRange or PlcIssueKind.DuplicateChannel => ids.Contains(i.Subject),
                    _ => false,
                };
                if (mine) kinds.Add(i.Kind.ToString());
            }
            rows.Add(new AddressMapRow(plc.Tag.Trim(), PlcAddressing.ModuleLabel(m), m.Rack, m.Slot, r.Zone, r.FirstByte, r.LastByte,
                dUsed, (int)Math.Max(0, Math.Min(int.MaxValue, dCap - dUsed)), aUsed, (int)Math.Max(0, Math.Min(int.MaxValue, aCap - aUsed)),
                first, last, string.Join(";", kinds)));
        }
        return new PlcAddressMap(rows, issues);
    }

    /// <summary>Première et dernière adresse de la carte dans la zone ; vides si le format de l'automate est invalide.</summary>
    private static (string First, string Last) Bounds(PlcAddressFormat? f, IoModule m, ModuleRange r, IoType digital, IoType analog, long dCap, long aCap)
    {
        if (f == null || f.Error() != null) return ("", "");
        if (f.IsPositional)
        {
            if (Math.Max(dCap, aCap) <= 0) return ("", "");
            var types = m.Blocks.Where(b => b.Count > 0 && PlcAddressFormat.IsInput(b.Type) == PlcAddressFormat.IsInput(digital)).Select(b => b.Type).Distinct().ToList();
            if (types.Count == 0) types.Add(dCap >= aCap ? digital : analog);
            var ends = types.SelectMany(t => new[]
            {
                PlcAddressing.FormatPosition(f, t, m.Rack, m.Slot, PlcAddressing.PositionChannel(f, m, t, 0)),
                PlcAddressing.FormatPosition(f, t, m.Rack, m.Slot, PlcAddressing.PositionChannel(f, m, t, ToInt(Math.Max(0, (t == digital ? dCap : t == analog ? aCap : 0) - 1)))),
            }).ToList();
            return (ends[0], ends[^1]);
        }
        int bpb = f.BitsPerByte;
        long dBytes = (dCap + bpb - 1) / bpb;
        string First()
        {
            if (dCap > 0) return PlcAddressing.Format(f, digital, r.FirstByte, 0);
            return PlcAddressing.Format(f, analog, r.FirstByte, 0);
        }
        string Last()
        {
            if (aCap > 0) return PlcAddressing.Format(f, analog, ToInt(r.FirstByte + dBytes + ((aCap - 1) * f.AnalogBytes)), 0);
            return PlcAddressing.Format(f, digital, ToInt(r.FirstByte + ((dCap - 1) / bpb)), (int)((dCap - 1) % bpb));
        }
        return (First(), Last());
    }

    private static int ToInt(long v) => (int)Math.Clamp(v, 0, int.MaxValue);
}
