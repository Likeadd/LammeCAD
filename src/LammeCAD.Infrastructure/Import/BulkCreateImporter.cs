using LammeCAD.Domain.Exchange;
using System.Globalization;
using LammeCAD.Domain;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Infrastructure.Import;

/// <summary>Entités nouvelles à appliquer par l'appelant (une transaction) + erreurs par ligne.</summary>
public sealed record BulkResult<T>(IReadOnlyList<T> Items, IReadOnlyList<ImportError> Errors);

public sealed record NewCable(int Line, Cable Cable, IReadOnlyList<CableCore> Cores);

/// <summary>Création en masse de bornes et de câbles depuis une liste Excel/CSV. Ne modifie jamais le document.</summary>
public static class BulkCreateImporter
{
    public const int MaxTextLength = 100;

    /// <summary>
    /// Colonnes : <c>Numéro</c> (obligatoire), <c>Niveau</c> (nom), <c>Pont</c> (label), <c>Type</c> (<see cref="TerminalKind"/> en texte),
    /// <c>Repère</c> (repère du bornier ; absent ou vide : <paramref name="defaultStrip"/>). Plusieurs lignes de même numéro et de niveau
    /// renseigné = une borne à plusieurs niveaux. Un numéro vide crée une borne à numéroter ensuite.
    /// </summary>
    public static BulkResult<Terminal> Terminals(TabularData data, IEnumerable<Entity> existing, TerminalStrip? defaultStrip = null, Func<EntityId>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(existing);
        newId ??= EntityId.New;
        int cNum = data.Column("Numéro", "Numero", "Number", "Borne"), cLvl = data.Column("Niveau", "Level"), cBr = data.Column("Pont", "Bridge"),
            cTag = data.Column("Repère", "Repere", "Bornier", "Strip"), cKind = data.Column("Type", "Kind");
        if (cNum < 0) throw new ImportException("colonne « Numéro » absente");

        var all = existing.ToList();
        var strips = all.OfType<TerminalStrip>().Where(s => s.Tag.Trim().Length > 0).GroupBy(s => s.Tag.Trim(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var takenNumbers = all.OfType<Terminal>().Where(t => t.Number.Trim().Length > 0).Select(t => (t.StripId, t.Number.Trim())).ToHashSet();
        var nextOrder = all.OfType<Terminal>().GroupBy(t => t.StripId).ToDictionary(g => g.Key, g => g.Max(t => t.Order) + 1);

        var errors = new List<ImportError>(data.Errors);
        var built = new List<(EntityId Strip, string Number, Terminal Terminal)>();
        var index = new Dictionary<(EntityId, string), int>();
        foreach (var row in data.Rows)
        {
            string Cell(int c) => c >= 0 && c < row.Cells.Count ? row.Cells[c].Trim() : "";
            void Fail(string m) => errors.Add(new ImportError(row.Line, m));

            TerminalStrip? strip = defaultStrip;
            var tag = Cell(cTag);
            if (tag.Length > 0)
            {
                if (!strips.TryGetValue(tag, out var found)) { Fail($"bornier inconnu : « {tag} »"); continue; }
                if (found.Count > 1) { Fail($"repère de bornier « {tag} » ambigu"); continue; }
                strip = found[0];
            }
            if (strip == null) { Fail("aucun bornier : renseigner « Repère » ou choisir un bornier cible"); continue; }
            string number = Cell(cNum), level = Cell(cLvl), bridge = Cell(cBr), kindText = Cell(cKind);
            if (number.Length > MaxTextLength || level.Length > MaxTextLength || bridge.Length > MaxTextLength) { Fail($"texte de plus de {MaxTextLength} caractères"); continue; }
            var kind = TerminalKind.Feedthrough;
            if (kindText.Length > 0 && !(char.IsAsciiLetter(kindText[0]) && Enum.TryParse(kindText, ignoreCase: true, out kind) && Enum.IsDefined(kind)))
            { Fail($"type de borne inconnu : « {kindText} »"); continue; }
            var lvl = new TerminalLevel { Name = level, Bridge = bridge };

            if (number.Length > 0 && index.TryGetValue((strip.Id, number), out var at))
            {
                if (level.Length == 0) { Fail($"numéro « {number} » en double"); continue; }
                var t = built[at].Terminal;
                if (t.Levels.Count >= 16) { Fail($"borne « {number} » : plus de 16 niveaux"); continue; }
                built[at] = built[at] with { Terminal = t with { Levels = t.Levels.Append(lvl).ToValueList() } };
                continue;
            }
            if (number.Length > 0 && takenNumbers.Contains((strip.Id, number))) { Fail($"numéro « {number} » déjà présent dans le bornier « {strip.Tag} »"); continue; }

            int order = nextOrder.GetValueOrDefault(strip.Id);
            nextOrder[strip.Id] = order + 1;
            if (number.Length > 0) index[(strip.Id, number)] = built.Count;
            built.Add((strip.Id, number, new Terminal { Id = newId(), StripId = strip.Id, Number = number, Order = order, Kind = kind, Levels = ValueList.Of(lvl) }));
        }
        return new BulkResult<Terminal>(built.Select(b => b.Terminal).ToList(), errors.OrderBy(e => e.Line).ToList());
    }

    /// <summary>
    /// Colonnes : <c>Repère</c> (obligatoire), <c>Âmes</c>, <c>Couleurs</c> (codes IEC 60757 séparés par espace, virgule ou `;`, bicolore collé ou
    /// avec `/` : « GNYE BN BK GY »), <c>Section</c> (mm², virgule ou point), <c>Type</c>, <c>Référence</c>, <c>Longueur</c> (m).
    /// Sans couleurs : séquence par défaut HD 308 S2 sans conducteur de protection.
    /// </summary>
    public static BulkResult<NewCable> Cables(TabularData data, IEnumerable<Entity> existing, Func<EntityId>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(existing);
        newId ??= EntityId.New;
        int cTag = data.Column("Repère", "Repere", "Câble", "Cable", "Tag"), cCores = data.Column("Âmes", "Ames", "Cores"),
            cColors = data.Column("Couleurs", "Colors"), cSec = data.Column("Section"), cType = data.Column("Type"),
            cRef = data.Column("Référence", "Reference"), cLen = data.Column("Longueur", "Length");
        if (cTag < 0) throw new ImportException("colonne « Repère » absente");

        var tags = existing.OfType<Cable>().Select(c => c.Tag.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        var errors = new List<ImportError>(data.Errors);
        var items = new List<NewCable>();
        foreach (var row in data.Rows)
        {
            string Cell(int c) => c >= 0 && c < row.Cells.Count ? row.Cells[c].Trim() : "";
            void Fail(string m) => errors.Add(new ImportError(row.Line, m));

            var tag = Cell(cTag);
            if (tag.Length == 0) { Fail("repère de câble vide"); continue; }
            if (tag.Length > MaxTextLength || Cell(cType).Length > MaxTextLength || Cell(cRef).Length > MaxTextLength) { Fail($"texte de plus de {MaxTextLength} caractères"); continue; }
            if (tags.Contains(tag)) { Fail($"repère de câble « {tag} » déjà utilisé"); continue; }

            var colors = new List<string>();
            bool badColor = false;
            foreach (var tok in Cell(cColors).Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (CoreColors.Normalize(tok) is { Length: > 0 } n) colors.Add(n);
                else { Fail($"couleur invalide : « {tok} » (code IEC 60757 attendu)"); badColor = true; break; }
            }
            if (badColor) continue;

            int cores;
            var coresText = Cell(cCores);
            if (coresText.Length == 0) cores = Math.Max(1, colors.Count);
            else if (!int.TryParse(coresText, NumberStyles.None, CultureInfo.InvariantCulture, out cores) || cores is < 1 or > 1000) { Fail($"nombre d'âmes invalide : « {coresText} » (1 à 1000)"); continue; }
            if (colors.Count > 0 && colors.Count != cores) { Fail($"{colors.Count} couleur(s) pour {cores} âme(s)"); continue; }
            if (colors.Count == 0) colors.AddRange(CoreColors.DefaultSequence(cores, false));

            double section = 1.5;
            if (Cell(cSec).Length > 0 && !(TryNumber(Cell(cSec), out section) && section > 0 && section <= 2000)) { Fail($"section invalide : « {Cell(cSec)} » (mm², > 0)"); continue; }
            double length = 0;
            if (Cell(cLen).Length > 0 && !(TryNumber(Cell(cLen), out length) && length >= 0 && length <= 1_000_000)) { Fail($"longueur invalide : « {Cell(cLen)} »"); continue; }

            tags.Add(tag);
            var cable = new Cable
            {
                Id = newId(), Tag = tag, Type = Cell(cType), Reference = Cell(cRef), CoreCount = cores, CrossSection = section, Length = length,
                HasProtectiveCore = colors.Any(c => CoreColors.IsProtective(c)),
            };
            var list = colors.Select((c, i) => new CableCore { Id = newId(), CableId = cable.Id, Index = i + 1, Color = c }).ToList();
            items.Add(new NewCable(row.Line, cable, list));
        }
        return new BulkResult<NewCable>(items, errors.OrderBy(e => e.Line).ToList());
    }

    private static bool TryNumber(string s, out double v) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
}
