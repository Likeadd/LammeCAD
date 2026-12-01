using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Cables;

/// <summary>Ligne de la liste de conducteurs. <see cref="Spare"/> : âme sans fil ni extrémité, ou âme absente (<see cref="ConductorList.Missing"/>).</summary>
public sealed record ConductorRow(int Index, string Color, string Marking, double Section, string WireNumber, string Potential, string From, string To, bool Spare)
{
    /// <summary>Cellules d'export, dans l'ordre de <see cref="ConductorList.Columns"/> (section au format du projet, « oui »/« non »).</summary>
    public IReadOnlyList<string> Cells() => new[]
    {
        Index.ToString(CultureInfo.InvariantCulture), Color, Marking, Section > 0 ? CableCheck.Mm(Section) : "", WireNumber, Potential, From, To, Spare ? "oui" : "non",
    };
}

/// <summary>Liste des conducteurs d'un câble : une ligne par âme 1…<see cref="Cable.CoreCount"/> (indices absents = ligne de réserve, listés dans <see cref="Missing"/>).</summary>
public sealed class ConductorList
{
    public static readonly ValueList<string> Columns =
        ValueList.Of("Âme", "Couleur", "Repère", "Section (mm²)", "Numéro de fil", "Potentiel", "Origine", "Destination", "Réserve");

    private ConductorList(EntityId cable, List<ConductorRow> rows, int used, int spare, List<int> missing)
    {
        Cable = cable; Rows = rows.AsReadOnly(); Used = used; Spare = spare; Missing = missing.AsReadOnly();
    }

    public EntityId Cable { get; }
    public IReadOnlyList<ConductorRow> Rows { get; }
    /// <summary>Âmes avec un fil présent ou une extrémité.</summary>
    public int Used { get; }
    /// <summary>Âmes existantes sans fil ni extrémité (hors âmes absentes : Used + Spare + Missing.Count = nombre d'âmes du câble).</summary>
    public int Spare { get; }
    /// <summary>Indices 1…CoreCount sans âme.</summary>
    public IReadOnlyList<int> Missing { get; }

    public static ConductorList Build(IReadOnlyList<Entity> all, EntityId cable, ConnectionReport connections)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(connections);
        var index = Snapshot.Index(all);
        if (index.GetValueOrDefault(cable) is not Cable c) throw new ArgumentException("câble introuvable", nameof(cable));
        var byRow = connections.ForCable(cable)?.Rows.GroupBy(r => r.Item).ToDictionary(g => g.Key, g => g.First()) ?? new();
        var cores = index.Values.OfType<CableCore>().Where(k => k.CableId == cable).GroupBy(k => k.Index)
            .ToDictionary(g => g.Key, g => g.OrderBy(k => k.Id.Value).First());
        var rows = new List<ConductorRow>();
        var missing = new List<int>();
        int used = 0, spare = 0;
        for (int i = 1; i <= Math.Clamp(c.CoreCount, 0, 1000); i++)
        {
            if (!cores.TryGetValue(i, out var k))
            {
                rows.Add(new ConductorRow(i, "", "", 0, "", "", "", "", true));
                missing.Add(i);
                continue;
            }
            var r = byRow.GetValueOrDefault(k.Id);
            bool isUsed = (k.Wire is { } w && index.GetValueOrDefault(w) is Wire) || k.From != null || k.To != null;
            if (isUsed) used++; else spare++;
            rows.Add(new ConductorRow(i, k.Color, k.Marking.Trim(), CableCheck.EffectiveSection(c, k), r?.WireNumber ?? "", r?.Potential ?? "", r?.From ?? "", r?.To ?? "", !isUsed));
        }
        return new ConductorList(cable, rows, used, spare, missing);
    }
}
