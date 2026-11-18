using VoltCAD.Domain.Exchange;
using VoltCAD.Domain.Entities;

namespace VoltCAD.Infrastructure.Import;

/// <summary>Modification proposée d'une voie (rien n'est écrit dans le document).</summary>
public sealed record IoCommentChange(int Line, IoPoint Original, IoPoint Updated);

public sealed record IoImportResult(IReadOnlyList<IoCommentChange> Changes, IReadOnlyList<ImportError> Errors);

/// <summary>
/// Import des signaux (mnémoniques) et commentaires d'E/S par adresse. Colonnes : <c>Adresse</c> (obligatoire), <c>Signal</c> et/ou
/// <c>Commentaire</c>, <c>Automate</c> (facultative : lève l'ambiguïté d'une adresse présente sur plusieurs automates).
/// Une cellule vide laisse la valeur actuelle inchangée.
/// </summary>
public static class IoCommentImporter
{
    public const int MaxTextLength = 1000;

    public static IoImportResult Plan(TabularData data, IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(entities);
        int cAddr = data.Column("Adresse", "Address"), cSig = data.Column("Signal", "Mnémonique", "Mnemonic", "Symbole"),
            cCom = data.Column("Commentaire", "Comment"), cPlc = data.Column("Automate", "PLC");
        if (cAddr < 0) throw new ImportException("colonne « Adresse » absente");
        if (cSig < 0 && cCom < 0) throw new ImportException("aucune colonne « Signal » ou « Commentaire »");

        var all = entities.ToList();
        var plcTag = all.OfType<PlcDevice>().ToDictionary(p => p.Id, p => p.Tag.Trim());
        var moduleToPlc = all.OfType<IoModule>().ToDictionary(m => m.Id, m => m.PlcId);
        var byAddress = new Dictionary<string, List<IoPoint>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in all.OfType<IoPoint>().Where(p => p.Address.Trim().Length > 0))
        {
            if (!byAddress.TryGetValue(p.Address.Trim(), out var l)) byAddress[p.Address.Trim()] = l = [];
            l.Add(p);
        }

        var errors = new List<ImportError>(data.Errors);
        var changes = new List<IoCommentChange>();
        var seen = new HashSet<EntityId>();
        foreach (var row in data.Rows)
        {
            string Cell(int c) => c >= 0 && c < row.Cells.Count ? row.Cells[c] : "";
            var addr = Cell(cAddr).Trim();
            if (addr.Length == 0) { errors.Add(new ImportError(row.Line, "adresse vide")); continue; }
            if (!byAddress.TryGetValue(addr, out var candidates)) { errors.Add(new ImportError(row.Line, $"adresse inconnue : « {addr} »")); continue; }
            var plc = Cell(cPlc).Trim();
            if (cPlc >= 0 && plc.Length > 0)
                candidates = candidates.Where(p => moduleToPlc.TryGetValue(p.ModuleId, out var id) && plcTag.GetValueOrDefault(id) == plc).ToList();
            if (candidates.Count == 0) { errors.Add(new ImportError(row.Line, $"adresse « {addr} » inconnue pour l'automate « {plc} »")); continue; }
            if (candidates.Count > 1) { errors.Add(new ImportError(row.Line, $"adresse « {addr} » ambiguë ({candidates.Count} automates) : renseigner la colonne « Automate »")); continue; }
            var point = candidates[0];
            if (!seen.Add(point.Id)) { errors.Add(new ImportError(row.Line, $"adresse « {addr} » déjà traitée plus haut")); continue; }

            string sig = Cell(cSig).Trim(), com = Cell(cCom).Trim();
            if (sig.Length > MaxTextLength || com.Length > MaxTextLength) { errors.Add(new ImportError(row.Line, $"texte de plus de {MaxTextLength} caractères")); continue; }
            var updated = point with { Signal = sig.Length > 0 ? sig : point.Signal, Comment = com.Length > 0 ? com : point.Comment };
            if (updated != point) changes.Add(new IoCommentChange(row.Line, point, updated));
        }
        return new IoImportResult(changes, errors.OrderBy(e => e.Line).ToList());
    }
}
