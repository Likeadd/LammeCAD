namespace LammeCAD.Domain.Exchange.Dxf;

/// <summary>Bornes de l'import DXF (spec P15 § 5.3, I14) : toutes vérifiées AVANT de matérialiser ; un dépassement refuse le fichier en entier (aucune troncature).</summary>
public static class DxfLimits
{
    public const long MaxFileBytes = 32L * 1024 * 1024;
    public const int MaxPairs = 4_000_000, MaxLine = 2049, MaxEntities = 20_000, MaxVertices = 10_000, MaxBlockDepth = 8, MaxArrayCells = 1_000, MaxText = 4096, MaxLayers = 1_000;
    public const double MaxCoordinate = 1e9;

    /// <summary>Entités lues (toutes sections, blocs compris) ; le DXF d'un projet réaliste en compte bien moins. Au-delà : refus (mémoire bornée avant développement des blocs).</summary>
    public const int MaxRawEntities = 200_000;

    /// <summary>Points produits après développement des blocs (borne de mémoire, majorant : renflements au pire cas).</summary>
    public const long MaxProducedPoints = 2_000_000;

    /// <summary>Entités parcourues au développement (produisent ou non : blocs vides, entités ignorées, blocs absents) : borne le TEMPS, pas seulement la production.</summary>
    public const long MaxVisits = 1_000_000;

    /// <summary>Types ignorés distincts retenus (au-delà : « INCONNU ») : borne la taille du compteur.</summary>
    public const int MaxIgnoredKinds = 64;

    /// <summary>Rapport hauteur de capitale / corps de police (même valeur que l'export DXF) : la hauteur DXF lue est la hauteur de capitale.</summary>
    public const double CapHeightRatio = 0.716;
}

/// <summary>Point en unités DXF.</summary>
public readonly record struct DxfPoint(double X, double Y);

/// <summary>Propriétés communes (spec § 5.3 « Couleurs et traits d'entité »). <see cref="Color"/> : 256 = BYLAYER, 0 = BYBLOCK, 1-255 ACI (signe ignoré) ; <see cref="Weight"/> en 1/100 mm : -1 BYLAYER, -2 BYBLOCK, -3 défaut.</summary>
public abstract record DxfEntity
{
    public string Layer { get; init; } = "0";
    public int Color { get; init; } = 256;
    public uint? TrueColor { get; init; }
    public string LineType { get; init; } = "";
    public int Weight { get; init; } = -1;
    /// <summary>Extrusion (0, 0, -1) : repère objet miroir en X.</summary>
    public bool FlipX { get; init; }
}

public sealed record DxfLine(DxfPoint A, DxfPoint B) : DxfEntity;

public sealed record DxfVertex(DxfPoint P, double Bulge);

public sealed record DxfPolyline(IReadOnlyList<DxfVertex> Vertices, bool Closed) : DxfEntity;

public sealed record DxfCircle(DxfPoint C, double R) : DxfEntity;

public sealed record DxfArc(DxfPoint C, double R, double StartDeg, double EndDeg) : DxfEntity;

/// <summary><see cref="Major"/> : extrémité du grand axe relative au centre ; <see cref="Ratio"/> : petit axe / grand axe ; paramètres en radians.</summary>
public sealed record DxfEllipse(DxfPoint C, DxfPoint Major, double Ratio, double StartRad, double EndRad) : DxfEntity;

/// <summary>TEXT / ATTRIB visible. <see cref="P"/> : point d'ancrage (point d'alignement si justifié) ; <see cref="HAlign"/> 72, <see cref="VAlign"/> 73 (74 pour ATTRIB).</summary>
public sealed record DxfText(DxfPoint P, string Text, double Height, double RotationDeg, int HAlign, int VAlign) : DxfEntity;

/// <summary>MTEXT : un élément par paragraphe (<c>\P</c>), codes de mise en forme retirés. <see cref="Attachment"/> : 1-9 (71).</summary>
public sealed record DxfMText(DxfPoint P, IReadOnlyList<string> Paragraphs, double Height, double RotationDeg, int Attachment) : DxfEntity;

/// <summary>INSERT (MINSERT si <see cref="Columns"/> × <see cref="Rows"/> &gt; 1). <see cref="Attributes"/> : ATTRIB visibles qui suivent (coordonnées du conteneur).</summary>
public sealed record DxfInsert(string Block, DxfPoint P, double ScaleX, double ScaleY, double RotationDeg, int Columns, int Rows, double ColumnSpacing, double RowSpacing,
    IReadOnlyList<DxfText> Attributes) : DxfEntity;

/// <summary>Calque de la table LAYER : <see cref="Color"/> ACI (négatif = éteint), <see cref="Flags"/> bit 1 = gelé.</summary>
public sealed record DxfLayer(string Name, int Color, uint? TrueColor, int Flags);

public sealed record DxfBlock(string Name, DxfPoint Base, IReadOnlyList<DxfEntity> Entities, IReadOnlyDictionary<string, int> Ignored);

/// <summary>Contenu lu d'un DXF ASCII, en unités DXF, avant tout choix de placement. <see cref="Ignored"/> : entités non prises en charge, par type.</summary>
public sealed record DxfModel(string Version, int? InsUnits, IReadOnlyList<DxfLayer> Layers, IReadOnlyDictionary<string, DxfBlock> Blocks,
    IReadOnlyList<DxfEntity> Entities, IReadOnlyDictionary<string, int> Ignored, IReadOnlyList<string> Warnings)
{
    public static DxfModel Empty { get; } = new("", null, Array.Empty<DxfLayer>(), new Dictionary<string, DxfBlock>(StringComparer.OrdinalIgnoreCase),
        Array.Empty<DxfEntity>(), new Dictionary<string, int>(), Array.Empty<string>());
}

/// <summary>
/// Développement des blocs compté AVANT d'être fait (anti-« milliard de rires ») : profondeur ≤ <see cref="DxfLimits.MaxBlockDepth"/>, référence circulaire refusée,
/// tableaux ≤ <see cref="DxfLimits.MaxArrayCells"/>, entités produites ≤ <see cref="DxfLimits.MaxEntities"/>, points ≤ <see cref="DxfLimits.MaxProducedPoints"/>.
/// Comptes saturés (aucun dépassement arithmétique). Partagé par le lecteur et le planificateur.
/// </summary>
public static class DxfExpansion
{
    private const long Cap = 1L << 40;

    /// <summary>Motif de refus, ou nul si le développement est admissible.</summary>
    public static string? Check(DxfModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var w = new Walker(model);
        var (ents, pts, _, visits) = w.List(model.Entities, 0);
        if (w.Error != null) return w.Error;
        if (ents > DxfLimits.MaxEntities) return $"plus de {DxfLimits.MaxEntities} entités à produire (développement des blocs compris) : fichier refusé en entier";
        if (visits > DxfLimits.MaxVisits) return $"plus de {DxfLimits.MaxVisits} entités à parcourir (développement des blocs compris, blocs vides ou ignorés inclus) : fichier refusé en entier";
        if (pts > DxfLimits.MaxProducedPoints) return $"plus de {DxfLimits.MaxProducedPoints} points à produire (développement des blocs compris) : fichier refusé en entier";
        return null;
    }

    private static long Sat(long v) => v > Cap ? Cap : v;

    private sealed class Walker
    {
        private readonly DxfModel _m;
        private readonly Dictionary<string, (long Ents, long Pts, int Height, long Visits)> _memo = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _stack = new(StringComparer.OrdinalIgnoreCase);

        public Walker(DxfModel m) => _m = m;

        public string? Error { get; private set; }

        public (long Ents, long Pts, int Height, long Visits) List(IReadOnlyList<DxfEntity> es, int depth)
        {
            long ents = 0, pts = 0, visits = 0; int height = 0;
            foreach (var e in es)
            {
                if (Error != null) break;
                switch (e)
                {
                    case DxfLine: ents++; pts += 2; break;
                    case DxfCircle or DxfArc: ents++; pts += 73; break;
                    case DxfEllipse: ents++; pts += 73; break;
                    case DxfText: ents++; pts++; break;
                    case DxfMText mt: ents += mt.Paragraphs.Count(p => p.Length > 0); pts += mt.Paragraphs.Count; break;
                    case DxfPolyline p:
                        {
                            int bulged = p.Vertices.Count(v => v.Bulge != 0);
                            ents++;
                            pts += p.Vertices.Count + (63L * bulged) + 1;
                            break;
                        }
                    case DxfInsert ins:
                        {
                            long cells = (long)Math.Max(1, ins.Columns) * Math.Max(1, ins.Rows);
                            if (cells > DxfLimits.MaxArrayCells) { Error = $"tableau d'insertion de {cells} cellules (maximum {DxfLimits.MaxArrayCells}) : fichier refusé"; break; }
                            int attr = ins.Attributes.Count(a => a.Text.Length > 0);
                            ents += attr; pts += attr;
                            if (!_m.Blocks.ContainsKey(ins.Block)) break;
                            var b = Block(ins.Block, depth + 1);
                            if (Error != null) break;
                            ents = Sat(ents + (cells * b.Ents)); pts = Sat(pts + (cells * b.Pts)); visits = Sat(visits + (cells * (1 + b.Visits)));
                            height = Math.Max(height, b.Height);
                            break;
                        }
                }
                ents = Sat(ents); pts = Sat(pts); visits = Sat(visits + 1);
            }
            return (ents, pts, height, visits);
        }

        private (long Ents, long Pts, int Height, long Visits) Block(string name, int depth)
        {
            if (_stack.Contains(name)) { Error = $"référence circulaire du bloc « {Short(name)} » : fichier refusé"; return default; }
            if (_memo.TryGetValue(name, out var hit))
            {
                if (depth + hit.Height - 1 > DxfLimits.MaxBlockDepth) Error = TooDeep();
                return hit;
            }
            if (depth > DxfLimits.MaxBlockDepth) { Error = TooDeep(); return default; }
            _stack.Add(name);
            var (e, p, h, v) = List(_m.Blocks[name].Entities, depth);
            _stack.Remove(name);
            var r = (e, p, h + 1, v);
            if (Error == null) _memo[name] = r;
            return r;
        }

        private static string TooDeep() => $"imbrication de blocs de plus de {DxfLimits.MaxBlockDepth} niveaux : fichier refusé";

        private static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;
    }
}
