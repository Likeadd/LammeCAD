using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

/// <summary>
/// Ligne de la table de références croisées d'E/S : la voie, puis chaque emploi de l'appareil raccordé dans le schéma
/// (bobine, contacts, autres éléments) avec son emplacement folio.colonne.
/// </summary>
public sealed record PlcCrossRow(string PlcTag, string Card, string Address, string Signal, string Comment, string ChannelLocation,
    string Device, ValueList<string> Uses)
{
    public ValueList<string> Cells() => ValueList.Of(PlcTag, Card, Address, Signal, Comment, ChannelLocation, Device, string.Join(" ; ", Uses));
}

/// <summary>Table de références croisées des entrées/sorties (fonction pure, déterministe). Calculée à la demande, jamais stockée.</summary>
public static class PlcCrossReference
{
    public static readonly ValueList<string> Columns =
        ValueList.Of("Automate", "Carte", "Adresse", "Mnémonique", "Commentaire", "Emplacement voie", "Appareil", "Emplois dans le schéma");

    /// <summary><paramref name="table"/> : table d'E/S du même instantané (<see cref="IoTable.Build"/>).</summary>
    public static IReadOnlyList<PlcCrossRow> Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, IoTable table)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(table);
        var all = Snapshot.Index(entities);
        var devices = DeviceModel.Build(all.Values, catalog);
        var byTag = devices.Devices.Where(d => d.Tag.Length > 0).GroupBy(d => d.Tag, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(d => d.Members).ToList(), StringComparer.Ordinal);
        var xfmt = CrossRefFormats.Of(all.Values);
        var flabels = Dossier.FolioNumbering.LabelsOf(all.Values);

        var rows = new List<PlcCrossRow>();
        foreach (var r in table.Rows)
        {
            var uses = new List<string>();
            foreach (var tag in r.Device.Split(", ", StringSplitOptions.RemoveEmptyEntries))
                foreach (var m in (byTag.GetValueOrDefault(tag) ?? new()).OrderBy(m => m, Comparer<DeviceMember>.Create(DeviceMember.Compare)))
                    uses.Add($"{tag} {RoleText(m)} {CrossRefText.Location(m.Location, xfmt, flabels)}".TrimEnd());
            rows.Add(new PlcCrossRow(r.PlcTag, r.ModuleTag, r.Address, r.Signal, r.Comment, r.Location, r.Device, uses.ToValueList()));
        }
        return rows.AsReadOnly();
    }

    private static string RoleText(DeviceMember m) => m.Role switch
    {
        SymbolRole.Coil => "bobine",
        SymbolRole.ContactNo => "contact F",
        SymbolRole.ContactNc => "contact O",
        SymbolRole.ContactCo => "contact OF",
        SymbolRole.PowerContact => "contact de puissance",
        _ => "élément",
    };
}
