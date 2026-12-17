using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Terminals;

/// <summary>Une ligne du plan de bornes : un (borne, niveau). Côtés A/B, fils et câbles : valeurs multiples jointes par « ; » dans l'ordre du rapport.</summary>
public sealed record StripReportRow(EntityId Terminal, string Designation, int Level, string LevelName, TerminalKind Kind, bool Reserved,
    string Bridge, string Jumper, string SideA, string SideB, string WireA, string WireB, string CableA, string CableB, string Article)
{
    /// <summary>Cellules alignées sur <see cref="TerminalStripReport.Columns"/>.</summary>
    public IReadOnlyList<string> Cells() => new[]
    {
        Designation, Level.ToString(CultureInfo.InvariantCulture), LevelName, Kind.ToString(), Reserved ? "oui" : "", Bridge, Jumper,
        SideA, SideB, WireA, WireB, CableA, CableB, Article,
    };
}

/// <summary>En-tête du plan : bornier, emplacement, nombre de bornes, réserves, ponts et cavaliers.</summary>
public sealed record StripReportHeader(string Tag, string Location, int Terminals, int Reserved, int Bridges, int Jumpers);

/// <summary>
/// Plan de bornes d'un bornier (spec 14 § 3.3) : une ligne par (borne, niveau) dans l'ordre ADR-0006 § 5 ; côtés et fils/câbles tirés de
/// <see cref="ConnectionReport.ForStrip"/> (jamais recalculés). Rapport seul : aucune écriture.
/// </summary>
public sealed class TerminalStripReport
{
    public static readonly ValueList<string> Columns = new[]
    {
        "Borne", "Niveau", "Nom du niveau", "Type", "Réserve", "Pont", "Cavalier", "Côté A", "Côté B", "Fil A", "Fil B", "Câble A", "Câble B", "Article",
    }.ToValueList();

    private TerminalStripReport(StripReportHeader header, List<StripReportRow> rows)
    {
        Header = header;
        Rows = rows.AsReadOnly();
    }

    public StripReportHeader Header { get; }
    public IReadOnlyList<StripReportRow> Rows { get; }

    public static TerminalStripReport Build(IReadOnlyList<Entity> all, EntityId stripId, ConnectionReport connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        var idx = Snapshot.Index(all);
        if (idx.GetValueOrDefault(stripId) is not TerminalStrip strip) throw new ArgumentException("bornier introuvable", nameof(stripId));
        var terms = TerminalEditSupport.OrderedOf(idx, stripId);
        var rows = connections.ForStrip(stripId)?.Rows ?? ValueList<ConnectionRow>.Empty;
        var byLevel = rows.ToLookup(r => (r.Item, r.Level));
        static string Join(IEnumerable<string> values) => string.Join("; ", values.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal));

        var result = new List<StripReportRow>();
        foreach (var t in terms)
            for (int lv = 1; lv <= t.Levels.Count; lv++)
            {
                var level = t.Levels[lv - 1];
                var a = byLevel[(t.Id, lv)].Where(r => r.Side == "A").ToList();
                var b = byLevel[(t.Id, lv)].Where(r => r.Side == "B").ToList();
                result.Add(new StripReportRow(t.Id, TerminalNumbering.Designation(strip, t, lv), lv, TerminalNumbering.LevelName(t, lv), t.Kind, t.Reserved,
                    // ADR-0023 : L1 seul tel quel (colonne historique) ; autres emplacements suffixés « (R1) »
                    string.Join(" ", level.Bridges().Select(b => b.Slot == BridgeSlots.Default ? b.Label.Trim() : $"{b.Label.Trim()} ({b.Slot})")), level.Jumper.Trim(),
                    Join(a.Select(r => r.To)), Join(b.Select(r => r.To)),
                    Join(a.Select(r => r.WireNumber)), Join(b.Select(r => r.WireNumber)),
                    Join(a.Select(r => r.Cable)), Join(b.Select(r => r.Cable)),
                    t.ArticleRef ?? ""));
            }
        var header = new StripReportHeader(strip.Tag, strip.Location, terms.Count, terms.Count(t => t.Reserved),
            TerminalNumbering.Bridges(terms).Count, TerminalNumbering.Jumpers(terms).Count);
        return new TerminalStripReport(header, result);
    }
}
