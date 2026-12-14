using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;

namespace LammeCAD.Infrastructure.Import;

/// <summary>Nature d'un écart entre la table des mnémoniques d'un programme d'automate et le projet.</summary>
public enum PlcProgramDiffKind
{
    /// <summary>Adresse du programme sans voie dans le projet (carte manquante ou adresse différente).</summary>
    OnlyInProgram,
    /// <summary>Voie nommée dans le projet, absente du programme.</summary>
    OnlyInProject,
    /// <summary>Même adresse, mnémonique différent.</summary>
    NameDiffers,
    /// <summary>Même adresse et même mnémonique, commentaire différent.</summary>
    CommentDiffers,
}

/// <summary>Écart relevé. <see cref="Point"/> : voie du projet (nulle pour <see cref="PlcProgramDiffKind.OnlyInProgram"/>).</summary>
public sealed record PlcProgramDiff(PlcProgramDiffKind Kind, string Address, string ProjectName, string ProgramName,
    string ProjectComment, string ProgramComment, IoPoint? Point);

public sealed record PlcProgramComparison(IReadOnlyList<PlcProgramDiff> Diffs, IReadOnlyList<ImportError> Errors, int ProgramSymbols)
{
    /// <summary>Voies du projet mises à jour depuis le programme (mnémonique et commentaire du programme).</summary>
    public IReadOnlyList<IoPoint> Updates() => Diffs
        .Where(d => d.Point != null && d.Kind is PlcProgramDiffKind.NameDiffers or PlcProgramDiffKind.CommentDiffers)
        .Select(d => d.Point! with
        {
            Signal = d.ProgramName.Length > 0 ? d.ProgramName : d.Point!.Signal,
            Comment = d.ProgramComment.Length > 0 ? d.ProgramComment : d.Point!.Comment,
        })
        .ToList();
}

/// <summary>
/// Liaison d'un programme d'automate : la table des mnémoniques exportée par le logiciel de programmation (CSV ou tableur ;
/// colonnes « Nom »/« Name »/« Symbole », « Adresse »/« Address », « Commentaire »/« Comment ») est comparée aux voies de l'automate.
/// Les adresses sont comparées sous forme normalisée : « %IX0.0 », « %I0.0 », « I 0.0 » et « E0.0 » désignent la même voie
/// (« E »/« A » : notation allemande des entrées/sorties). Seules les adresses d'E/S sont retenues (mémentos, temporisations… ignorés).
/// Le fichier est une entrée non fiable : rien n'est écrit, la comparaison est un plan.
/// </summary>
public static class PlcProgramLink
{
    /// <summary>Attribut de <see cref="PlcDevice"/> : chemin du fichier de mnémoniques lié.</summary>
    public const string ProgramKey = "plc.program";

    private static readonly Regex Io = new(@"^%?(?<k>[IQEA])(?<w>[XBWD])?(?<n>\d{1,6})(?:\.(?<b>[0-7]))?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Forme normalisée d'une adresse d'E/S (« I0.0 », « QW64 ») ; nulle si ce n'est pas une adresse d'E/S.</summary>
    public static string? Normalize(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var m = Io.Match(address.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant());
        if (!m.Success) return null;
        var k = m.Groups["k"].Value switch { "E" => "I", "A" => "Q", var x => x };
        var w = m.Groups["w"].Value;
        if (m.Groups["b"].Success) return w is "" or "X" ? $"{k}{m.Groups["n"].Value}.{m.Groups["b"].Value}" : null;
        return w is "W" or "D" or "B" ? $"{k}{w}{m.Groups["n"].Value}" : null;
    }

    public static PlcProgramComparison Compare(TabularData data, IEnumerable<Entity> entities, EntityId plcId)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(entities);
        int cName = data.Column("Nom", "Name", "Symbole", "Symbol", "Mnémonique", "Mnemonic", "Signal"),
            cAddr = data.Column("Adresse", "Address", "Logical Address", "Adresse logique"),
            cCom = data.Column("Commentaire", "Comment");
        if (cAddr < 0) throw new ImportException("colonne « Adresse » absente");
        if (cName < 0) throw new ImportException("colonne « Nom » absente");

        var all = entities.ToList();
        var modules = all.OfType<IoModule>().Where(m => m.PlcId == plcId).Select(m => m.Id).ToHashSet();
        var points = new Dictionary<string, IoPoint>(StringComparer.Ordinal);
        foreach (var p in all.OfType<IoPoint>().Where(p => modules.Contains(p.ModuleId)))
            if (Normalize(p.Address) is { } a) points.TryAdd(a, p);

        var errors = new List<ImportError>(data.Errors);
        var diffs = new List<PlcProgramDiff>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int symbols = 0;
        foreach (var row in data.Rows)
        {
            string Cell(int c) => c >= 0 && c < row.Cells.Count ? row.Cells[c].Trim() : "";
            var addr = Normalize(Cell(cAddr));
            if (addr == null) continue;   // mémento, temporisation, bloc… : hors E/S
            string name = Cell(cName), com = Cell(cCom);
            if (name.Length > IoCommentImporter.MaxTextLength || com.Length > IoCommentImporter.MaxTextLength)
            { errors.Add(new ImportError(row.Line, $"texte de plus de {IoCommentImporter.MaxTextLength} caractères")); continue; }
            if (!seen.Add(addr)) { errors.Add(new ImportError(row.Line, $"adresse « {Cell(cAddr)} » déjà vue plus haut")); continue; }
            symbols++;
            if (!points.TryGetValue(addr, out var p)) { diffs.Add(new(PlcProgramDiffKind.OnlyInProgram, Cell(cAddr), "", name, "", com, null)); continue; }
            if (!string.Equals(p.Signal.Trim(), name, StringComparison.Ordinal))
                diffs.Add(new(PlcProgramDiffKind.NameDiffers, p.Address, p.Signal.Trim(), name, p.Comment.Trim(), com, p));
            else if (com.Length > 0 && !string.Equals(p.Comment.Trim(), com, StringComparison.Ordinal))
                diffs.Add(new(PlcProgramDiffKind.CommentDiffers, p.Address, p.Signal.Trim(), name, p.Comment.Trim(), com, p));
        }
        foreach (var (a, p) in points.OrderBy(x => x.Key, StringComparer.Ordinal))
            if (!seen.Contains(a) && p.Signal.Trim().Length > 0)
                diffs.Add(new(PlcProgramDiffKind.OnlyInProject, p.Address, p.Signal.Trim(), "", p.Comment.Trim(), "", p));
        return new PlcProgramComparison(diffs, errors.OrderBy(e => e.Line).ToList(), symbols);
    }
}
