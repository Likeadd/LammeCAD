using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Infrastructure.Import;

/// <summary>Modification proposée d'une voie (rien n'est écrit dans le document).</summary>
public sealed record IoCommentChange(int Line, IoPoint Original, IoPoint Updated);

/// <summary>Nature d'un conflit signalé par l'import d'E/S.</summary>
public enum IoConflictKind
{
    /// <summary>Le type du fichier (DI/DO/AI/AO) diffère de celui de la voie : ligne refusée.</summary>
    TypeMismatch,
    /// <summary>Adresse présente plusieurs fois dans le fichier : seule la première ligne est appliquée.</summary>
    DuplicateAddress,
    /// <summary>Un signal ou un commentaire déjà renseigné est remplacé par une autre valeur : appliqué, signalé.</summary>
    Overwrite,
    /// <summary>Le même signal serait porté par deux voies d'un même automate : appliqué, signalé.</summary>
    DuplicateSignal,
}

/// <summary>Conflit relevé à une ligne du fichier (1 = première ligne) : rapport affiché avant/après l'application.</summary>
public sealed record IoConflict(int Line, string Address, IoConflictKind Kind, string Message);

public sealed record IoImportResult(IReadOnlyList<IoCommentChange> Changes, IReadOnlyList<ImportError> Errors, IReadOnlyList<IoConflict>? Conflicts = null)
{
    /// <summary>Conflits relevés (vide si aucun).</summary>
    public IReadOnlyList<IoConflict> ConflictList => Conflicts ?? Array.Empty<IoConflict>();
}

/// <summary>
/// Import des signaux (mnémoniques) et commentaires d'E/S par adresse. Colonnes : <c>Adresse</c> (obligatoire), <c>Signal</c> et/ou
/// <c>Commentaire</c>, <c>Type</c> (facultative : DI, DO, AI ou AO, doit correspondre à la voie), <c>Automate</c> (facultative : lève
/// l'ambiguïté d'une adresse présente sur plusieurs automates). Une cellule vide laisse la valeur actuelle inchangée.
/// Les voies sont celles que les cartes définissent déjà : une adresse inconnue est une erreur (aucune voie n'est créée par l'import).
/// Conflits (<see cref="IoImportResult.Conflicts"/>) : type différent, adresse en double, valeur remplacée, signal en double sur un automate.
/// </summary>
public static class IoCommentImporter
{
    public const int MaxTextLength = 1000;

    public static IoImportResult Plan(TabularData data, IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(entities);
        int cAddr = data.Column("Adresse", "Address"), cSig = data.Column("Signal", "Mnémonique", "Mnemonic", "Symbole"),
            cCom = data.Column("Commentaire", "Comment"), cPlc = data.Column("Automate", "PLC"), cType = data.Column("Type");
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
        var conflicts = new List<IoConflict>();
        var seen = new HashSet<EntityId>();
        var plcOf = (EntityId module) => moduleToPlc.TryGetValue(module, out var id) ? id : default;
        var signalHolder = new Dictionary<(EntityId Plc, string Signal), EntityId>();
        foreach (var p in all.OfType<IoPoint>().Where(p => p.Signal.Trim().Length > 0))
            signalHolder[(plcOf(p.ModuleId), p.Signal.Trim().ToUpperInvariant())] = p.Id;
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
            if (!seen.Add(point.Id))
            {
                var dup = $"adresse « {addr} » déjà traitée plus haut";
                errors.Add(new ImportError(row.Line, dup));
                conflicts.Add(new IoConflict(row.Line, addr, IoConflictKind.DuplicateAddress, dup));
                continue;
            }
            var typeText = Cell(cType).Trim();
            if (typeText.Length > 0)
            {
                if (!typeText.All(char.IsLetter) || !Enum.TryParse<IoType>(typeText, ignoreCase: true, out var fileType) || !Enum.IsDefined(fileType)) { errors.Add(new ImportError(row.Line, $"type inconnu : « {typeText} » (DI, DO, AI ou AO)")); continue; }
                if (fileType != point.Type)
                {
                    var msg = $"adresse « {addr} » : type {fileType} dans le fichier, {point.Type} dans le projet";
                    errors.Add(new ImportError(row.Line, msg));
                    conflicts.Add(new IoConflict(row.Line, addr, IoConflictKind.TypeMismatch, msg));
                    continue;
                }
            }

            string sig = Cell(cSig).Trim(), com = Cell(cCom).Trim();
            if (sig.Length > MaxTextLength || com.Length > MaxTextLength) { errors.Add(new ImportError(row.Line, $"texte de plus de {MaxTextLength} caractères")); continue; }
            var updated = point with { Signal = sig.Length > 0 ? sig : point.Signal, Comment = com.Length > 0 ? com : point.Comment };
            if (sig.Length > 0 && point.Signal.Trim().Length > 0 && !string.Equals(point.Signal.Trim(), sig, StringComparison.Ordinal))
                conflicts.Add(new IoConflict(row.Line, addr, IoConflictKind.Overwrite, $"adresse « {addr} » : signal « {point.Signal.Trim()} » remplacé par « {sig} »"));
            if (com.Length > 0 && point.Comment.Trim().Length > 0 && !string.Equals(point.Comment.Trim(), com, StringComparison.Ordinal))
                conflicts.Add(new IoConflict(row.Line, addr, IoConflictKind.Overwrite, $"adresse « {addr} » : commentaire « {point.Comment.Trim()} » remplacé par « {com} »"));
            if (sig.Length > 0)
            {
                var key = (plcOf(point.ModuleId), sig.ToUpperInvariant());
                if (signalHolder.TryGetValue(key, out var holder) && holder != point.Id)
                    conflicts.Add(new IoConflict(row.Line, addr, IoConflictKind.DuplicateSignal, $"adresse « {addr} » : le signal « {sig} » est déjà porté par une autre voie du même automate"));
                if (point.Signal.Trim().Length > 0 && signalHolder.TryGetValue((key.Item1, point.Signal.Trim().ToUpperInvariant()), out var old) && old == point.Id)
                    signalHolder.Remove((key.Item1, point.Signal.Trim().ToUpperInvariant()));
                signalHolder[key] = point.Id;
            }
            if (updated != point) changes.Add(new IoCommentChange(row.Line, point, updated));
        }
        return new IoImportResult(changes, errors.OrderBy(e => e.Line).ToList(), conflicts.OrderBy(c => c.Line).ToList());
    }
}
