using System.Text.Json.Serialization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Entities;

/// <summary>Face d'une armoire : porte (vue de face) ou plaque de montage (vue de fond).</summary>
public enum LayoutFace { Front, MountingPlate }

/// <summary>
/// Projection d'une vue d'implantation : <see cref="Face"/> = vue de face (porte ou plaque, historique) ; <see cref="Left"/>, <see cref="Right"/>, <see cref="Top"/> =
/// vues de côté de l'armoire et des appareils, à partir des profondeurs connues (jamais inventées) ; <see cref="Drilling"/> = plan de perçage de la porte
/// (découpes des appareils de face avant lues sur leur article). Valeur 0 = vue de face : omise du fichier (format v4).
/// </summary>
public enum LayoutProjection { Face, Left, Right, Top, Drilling }

/// <summary>
/// Nature d'un élément placé. Rail, goulotte, accessoire et zone sont propres à l'implantation (aucune cible). Une zone (<see cref="Zone"/>) est un
/// rectangle nommé (ex. « Puissance ») : elle ne produit ni nomenclature ni chevauchement, sa profondeur peut être nulle.
/// </summary>
public enum LayoutItemKind { Device, TerminalStrip, Plc, Rail, Duct, Accessory, Zone }

/// <summary>Bornes communes de validation des entités d'implantation (spec phase 8 § Intégrité) : tout résultat géométrique reste fini.</summary>
internal static class LayoutLimits
{
    public const double MaxRule = 1_000, MaxSize = 100_000, MaxCoordinate = 1_000_000, MinLength = 1e-6;
    /// <summary>Nombre maximal de plaques de montage (ou de portes) par armoire ; un indice vaut 1 à cette borne.</summary>
    public const int MaxSheets = 16;
    public static readonly int[] Scales = { 1, 2, 5, 10, 20, 25, 50 };

    public static string? Finite(double v, double min, double max, string what, bool minExclusive = false) =>
        double.IsFinite(v) && (minExclusive ? v > min : v >= min) && v <= max ? null : $"{what} hors {(minExclusive ? "]" : "[")}{min}, {max}] : {v}";

    public static string? Text(string? s, string what) => s == null ? $"{what} nul" : null;

    public static string? Point(Point2 p, double max, string what) =>
        double.IsFinite(p.X) && double.IsFinite(p.Y) && Math.Abs(p.X) <= max && Math.Abs(p.Y) <= max ? null : $"{what} non finie ou hors bornes : ({p.X} ; {p.Y})";
}

/// <summary>
/// Seuils de contrôle saisis par l'utilisateur (mm, défaut 0, sans source normative) : écart minimal entre éléments et marge au bord
/// de la face. Ce ne sont ni des distances d'isolement ni des lignes de fuite.
/// </summary>
public sealed record LayoutRules(double MinGap = 0, double EdgeMargin = 0)
{
    /// <summary>Message d'erreur, ou nul si les seuils sont valides.</summary>
    public string? Error() =>
        LayoutLimits.Finite(MinGap, 0, LayoutLimits.MaxRule, "écart minimal") ?? LayoutLimits.Finite(EdgeMargin, 0, LayoutLimits.MaxRule, "marge de bord");
}

/// <summary>
/// Armoire (ADR-0010 § 1) : dimensions extérieures et de la plaque de montage en mm réels, sans valeur par défaut.
/// <see cref="Location"/> : aspect IEC 81346 sans « + ». <see cref="BoardId"/> : lien faible vers un tableau (P7).
/// <see cref="UsableDepth"/> 0 = profondeur non contrôlée.
/// </summary>
public sealed record Enclosure : Entity
{
    public string Location { get; init; } = "";
    public string Description { get; init; } = "";
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required double Depth { get; init; }
    public required double PlateWidth { get; init; }
    public required double PlateHeight { get; init; }
    public double UsableDepth { get; init; }
    /// <summary>Nombre de plaques de montage (indices 1 à n, toutes de <see cref="PlateWidth"/> × <see cref="PlateHeight"/>). Fichiers anciens : 1.</summary>
    [JsonIgnore]
    public int Plates { get => ExtraPlates + 1; init => ExtraPlates = value - 1; }
    /// <summary>Forme persistée de <see cref="Plates"/> (plaques en plus de la première) : omise quand elle vaut 0, un fichier d'armoire à une plaque est donc octet pour octet celui d'avant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ExtraPlates { get; init; }
    /// <summary>Nombre de portes (indices 1 à n, de <see cref="Width"/> × <see cref="Height"/> sauf dimensions propres, <see cref="DoorSize"/>). Fichiers anciens : 1.</summary>
    [JsonIgnore]
    public int Doors { get => ExtraDoors + 1; init => ExtraDoors = value - 1; }
    /// <summary>Forme persistée de <see cref="Doors"/> (portes en plus de la première), omise quand elle vaut 0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ExtraDoors { get; init; }
    public string? ArticleRef { get; init; }
    public EntityId? BoardId { get; init; }
    public LayoutRules Rules { get; init; } = new();
    public ValueMap Attributes { get; init; } = ValueMap.Empty;

    /// <summary>Nombre maximal de plaques, et de portes, par armoire.</summary>
    public const int MaxSheets = LayoutLimits.MaxSheets;

    /// <summary>Nombre de plaques (face de fond) ou de portes (face avant).</summary>
    public int SheetCount(LayoutFace face) => face == LayoutFace.Front ? Doors : Plates;

    /// <summary>Préfixe de l'attribut de dimensions propres à une plaque (« plate.size.N » = « largeur;hauteur » en mm, N ≥ 2) ; sans attribut, la plaque a <see cref="PlateWidth"/> × <see cref="PlateHeight"/>. Aucun membre persisté nouveau.</summary>
    public const string PlateSizeKey = "plate.size.";

    /// <summary>
    /// Préfixe de l'attribut de dimensions propres à une porte (« door.size.N » = « largeur;hauteur » en mm, 1 ≤ N ≤ <see cref="Doors"/>) ; sans attribut, la porte a
    /// <see cref="Width"/> × <see cref="Height"/> (comportement antérieur). Attribut de l'armoire comme « plate.size.N » : aucun membre persisté nouveau, pas de
    /// migration ; un lecteur antérieur l'ignore (porte aux dimensions de l'armoire).
    /// </summary>
    public const string DoorSizeKey = "door.size.";

    /// <summary>Dimensions (mm) de la plaque <paramref name="sheet"/> ; la plaque 1 et toute plaque sans attribut valide ont celles de l'armoire.</summary>
    public (double Width, double Height) PlateSize(int sheet) =>
        sheet >= 2 && TryParseSize(Attributes, PlateSizeKey, sheet, out var w, out var h) ? (w, h) : (PlateWidth, PlateHeight);

    /// <summary>Vrai si la plaque porte des dimensions propres (attribut lisible).</summary>
    public bool HasOwnPlateSize(int sheet) => sheet >= 2 && TryParseSize(Attributes, PlateSizeKey, sheet, out _, out _);

    /// <summary>Attributs portant les dimensions de la plaque <paramref name="sheet"/> (≥ 2) ; mêmes dimensions que la plaque 1 : attribut retiré.</summary>
    public ValueMap WithPlateSize(int sheet, double width, double height)
    {
        if (sheet < 2) throw new ArgumentOutOfRangeException(nameof(sheet), "la plaque 1 a les dimensions de l'armoire");
        return WithSize(PlateSizeKey, sheet, width, height, PlateWidth, PlateHeight);
    }

    /// <summary>Dimensions (mm) de la porte <paramref name="sheet"/> ; sans attribut valide, celles de l'armoire.</summary>
    public (double Width, double Height) DoorSize(int sheet) =>
        sheet >= 1 && TryParseSize(Attributes, DoorSizeKey, sheet, out var w, out var h) ? (w, h) : (Width, Height);

    /// <summary>Vrai si la porte porte des dimensions propres (attribut lisible).</summary>
    public bool HasOwnDoorSize(int sheet) => sheet >= 1 && TryParseSize(Attributes, DoorSizeKey, sheet, out _, out _);

    /// <summary>Attributs portant les dimensions de la porte <paramref name="sheet"/> (≥ 1) ; mêmes dimensions que l'armoire : attribut retiré.</summary>
    public ValueMap WithDoorSize(int sheet, double width, double height)
    {
        if (sheet < 1) throw new ArgumentOutOfRangeException(nameof(sheet), "porte 1 à n attendue");
        return WithSize(DoorSizeKey, sheet, width, height, Width, Height);
    }

    /// <summary>
    /// Préfixe de l'attribut de position d'une porte dans l'armoire (« door.pos.N » = « x;y » en mm du coin haut-gauche de la porte depuis le coin haut-gauche de
    /// la face avant de l'armoire, 1 ≤ N ≤ <see cref="Doors"/>) ; sans attribut, la porte est en (0 ; 0) (comportement antérieur). Attribut de l'armoire comme
    /// « door.size.N » : aucun membre persisté nouveau, pas de migration ; un lecteur antérieur l'ignore.
    /// </summary>
    public const string DoorPositionKey = "door.pos.";

    /// <summary>Position (mm) du coin haut-gauche de la porte <paramref name="sheet"/> dans la face avant de l'armoire ; sans attribut valide, (0 ; 0).</summary>
    public Point2 DoorPosition(int sheet) =>
        sheet >= 1 && TryParsePair(Attributes, DoorPositionKey, sheet, true, out var x, out var y) ? new Point2(x, y) : new Point2(0, 0);

    /// <summary>Vrai si la porte porte une position propre (attribut lisible).</summary>
    public bool HasOwnDoorPosition(int sheet) => sheet >= 1 && TryParsePair(Attributes, DoorPositionKey, sheet, true, out _, out _);

    /// <summary>Attributs portant la position de la porte <paramref name="sheet"/> (≥ 1) ; position (0 ; 0) : attribut retiré (comportement antérieur).</summary>
    public ValueMap WithDoorPosition(int sheet, double x, double y)
    {
        if (sheet < 1) throw new ArgumentOutOfRangeException(nameof(sheet), "porte 1 à n attendue");
        return WithSize(DoorPositionKey, sheet, x, y, 0, 0);
    }

    /// <summary>
    /// Vrai si la porte est « placée » : position ou dimensions propres. Une porte sans attribut garde le comportement antérieur (face pleine, sans emprise propre) :
    /// elle n'entre pas dans le contrôle de chevauchement (sinon toute armoire à plusieurs portes d'un fichier existant serait signalée).
    /// </summary>
    public bool IsDoorPlaced(int sheet) => HasOwnDoorPosition(sheet) || HasOwnDoorSize(sheet);

    /// <summary>
    /// Paires de portes placées (<see cref="IsDoorPlaced"/>) dont les rectangles (position + dimensions) se recouvrent sur une surface non nulle ;
    /// bords qui se touchent = pas de chevauchement. Calculé, jamais persisté ; trié (A &lt; B).
    /// </summary>
    public IReadOnlyList<(int A, int B, double Width, double Height)> DoorOverlaps()
    {
        var result = new List<(int, int, double, double)>();
        for (int a = 1; a <= Doors; a++)
        {
            if (!IsDoorPlaced(a)) continue;
            var pa = DoorPosition(a);
            var sa = DoorSize(a);
            for (int b = a + 1; b <= Doors; b++)
            {
                if (!IsDoorPlaced(b)) continue;
                var pb = DoorPosition(b);
                var sb = DoorSize(b);
                double ix = Math.Min(pa.X + sa.Width, pb.X + sb.Width) - Math.Max(pa.X, pb.X);
                double iy = Math.Min(pa.Y + sa.Height, pb.Y + sb.Height) - Math.Max(pa.Y, pb.Y);
                if (ix > 1e-6 && iy > 1e-6) result.Add((a, b, ix, iy));
            }
        }
        return result;
    }

    private ValueMap WithSize(string prefix, int sheet, double width, double height, double defaultWidth, double defaultHeight)
    {
        var key = prefix + sheet.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (Math.Abs(width - defaultWidth) < 1e-9 && Math.Abs(height - defaultHeight) < 1e-9) return Attributes.Without(key);
        return Attributes.With(key, width.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ";" + height.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    }

    private static bool TryParseSize(ValueMap attributes, string prefix, int sheet, out double w, out double h) => TryParsePair(attributes, prefix, sheet, false, out w, out h);

    /// <summary>Couple « a;b » lu dans l'attribut ; <paramref name="zero"/> : valeurs ≥ 0 admises (position), sinon &gt; 0 (dimensions).</summary>
    private static bool TryParsePair(ValueMap attributes, string prefix, int sheet, bool zero, out double w, out double h)
    {
        w = h = 0;
        if (!attributes.TryGetValue(prefix + sheet.ToString(System.Globalization.CultureInfo.InvariantCulture), out var raw) || raw == null || raw.Length > 64) return false;
        var parts = raw.Split(';');
        return parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out w)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h)
            && double.IsFinite(w) && double.IsFinite(h) && (zero ? w >= 0 && h >= 0 : w > 0 && h > 0);
    }

    /// <summary>Largeur de la face en mm : porte = largeur de la porte <paramref name="sheet"/> (celle de l'armoire par défaut), plaque = largeur de la plaque <paramref name="sheet"/>.</summary>
    public double FaceWidth(LayoutFace face, int sheet = 1) => face == LayoutFace.Front ? DoorSize(sheet).Width : PlateSize(sheet).Width;

    /// <summary>Hauteur de la face en mm.</summary>
    public double FaceHeight(LayoutFace face, int sheet = 1) => face == LayoutFace.Front ? DoorSize(sheet).Height : PlateSize(sheet).Height;

    /// <summary>
    /// Erreur des attributs « plate.size.N », « door.size.N » et « door.pos.N » : indice hors des plaques/portes, valeur illisible, plus grande que l'armoire ou
    /// porte placée hors de l'armoire (position + dimensions de la porte) ; nul si valides.
    /// </summary>
    private string? SizeError()
    {
        foreach (var (k, v) in Attributes)
        {
            if (k.StartsWith(DoorPositionKey, StringComparison.Ordinal))
            {
                if (!int.TryParse(k.AsSpan(DoorPositionKey.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var d) || d < 1 || d > Doors)
                    return $"position de porte : indice hors [1, nombre de portes] ({k})";
                if (!TryParsePair(Attributes, DoorPositionKey, d, true, out var x, out var y)) return $"position de la porte {d} illisible : « {v} »";
                var (dw, dh) = DoorSize(d);
                if (x + dw > Width + 1e-9 || y + dh > Height + 1e-9) return $"la porte {d} placée en ({x} ; {y}) sort de l'armoire : {dw} × {dh}";
                continue;
            }
            bool plate = k.StartsWith(PlateSizeKey, StringComparison.Ordinal);
            if (!plate && !k.StartsWith(DoorSizeKey, StringComparison.Ordinal)) continue;
            var (prefix, min, max, what) = plate ? (PlateSizeKey, 2, Plates, "plaque") : (DoorSizeKey, 1, Doors, "porte");
            if (!int.TryParse(k.AsSpan(prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < min || n > max)
                return plate ? $"dimensions de plaque : indice hors [2, nombre de plaques] ({k})" : $"dimensions de porte : indice hors [1, nombre de portes] ({k})";
            if (!TryParseSize(Attributes, prefix, n, out var w, out var h)) return $"dimensions de la {what} {n} illisibles : « {v} »";
            if (w > Width || h > Height) return $"la {what} {n} dépasse l'armoire : {w} × {h}";
        }
        return null;
    }

    /// <summary>Message d'erreur, ou nul si l'armoire est valide (hors références).</summary>
    public string? Error() =>
        LayoutLimits.Text(Location, "localisation") ?? LayoutLimits.Text(Description, "description")
        ?? LayoutLimits.Finite(Width, 0, LayoutLimits.MaxSize, "largeur", true)
        ?? LayoutLimits.Finite(Height, 0, LayoutLimits.MaxSize, "hauteur", true)
        ?? LayoutLimits.Finite(Depth, 0, LayoutLimits.MaxSize, "profondeur", true)
        ?? (double.IsFinite(PlateWidth) && PlateWidth > 0 && PlateWidth <= Width ? null : $"largeur de plaque hors ]0, largeur] : {PlateWidth}")
        ?? (double.IsFinite(PlateHeight) && PlateHeight > 0 && PlateHeight <= Height ? null : $"hauteur de plaque hors ]0, hauteur] : {PlateHeight}")
        ?? (double.IsFinite(UsableDepth) && UsableDepth >= 0 && UsableDepth <= Depth ? null : $"profondeur utile hors [0, profondeur] : {UsableDepth}")
        ?? (Plates >= 1 && Plates <= LayoutLimits.MaxSheets ? null : $"nombre de plaques hors [1, {LayoutLimits.MaxSheets}] : {Plates}")
        ?? (Doors >= 1 && Doors <= LayoutLimits.MaxSheets ? null : $"nombre de portes hors [1, {LayoutLimits.MaxSheets}] : {Doors}")
        ?? (Rules == null ? "règles nulles" : Rules.Error())
        ?? SizeError();
}

/// <summary>
/// Élément placé sur une face d'armoire. Position en mm de face (origine : coin haut-gauche, Y vers le bas), coin haut-gauche de
/// l'emprise <b>après</b> rotation. <see cref="Target"/> : lien faible vers l'objet représenté (nul pour rail, goulotte, accessoire).
/// <see cref="Size"/> : obligatoire pour rail/goulotte/accessoire (L = longueur), surcharge sinon.
/// </summary>
public sealed record LayoutItem : Entity
{
    public required EntityId EnclosureId { get; init; }
    public LayoutFace Face { get; init; }
    /// <summary>Indice (1 à n) de la plaque ou de la porte portant l'élément (<see cref="Face"/>). Fichiers anciens : 1.</summary>
    [JsonIgnore]
    public int Sheet { get => SheetOffset + 1; init => SheetOffset = value - 1; }
    /// <summary>Forme persistée de <see cref="Sheet"/> (indice moins un), omise quand elle vaut 0 : un fichier sans autre plaque ni porte que la première est octet pour octet celui d'avant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SheetOffset { get; init; }
    public LayoutItemKind Kind { get; init; }
    public EntityId? Target { get; init; }
    public Point2 Position { get; init; }
    public Rotation90 Rotation { get; init; }
    public Dimensions? Size { get; init; }
    public EntityId? MountedOn { get; init; }
    public string? ArticleRef { get; init; }
    public string Label { get; init; } = "";
    public ValueMap Attributes { get; init; } = ValueMap.Empty;

    /// <summary>Rail, goulotte ou accessoire : élément propre à l'implantation.</summary>
    [JsonIgnore]
    public bool IsOwn => Kind is LayoutItemKind.Rail or LayoutItemKind.Duct or LayoutItemKind.Accessory or LayoutItemKind.Zone;

    /// <summary>Message d'erreur, ou nul si l'élément est valide (hors références : armoire, cible, rail).</summary>
    public string? Error()
    {
        if (!Enum.IsDefined(Face)) return $"face invalide : {(int)Face}";
        if (Sheet < 1 || Sheet > LayoutLimits.MaxSheets) return $"indice de plaque ou de porte hors [1, {LayoutLimits.MaxSheets}] : {Sheet}";
        if (!Enum.IsDefined(Kind)) return $"type d'élément invalide : {(int)Kind}";
        if (!Enum.IsDefined(Rotation)) return $"rotation invalide : {(int)Rotation}";
        if (LayoutLimits.Point(Position, LayoutLimits.MaxCoordinate, "position") is { } p) return p;
        if (Size is { } s)
            foreach (var (v, n) in new[] { (s.Width, "longueur"), (s.Height, "hauteur"), (s.Depth, "profondeur") })
                if (LayoutLimits.Finite(v, 0, LayoutLimits.MaxSize, n, !(Kind == LayoutItemKind.Zone && n == "profondeur")) is { } e) return $"dimension : {e}";
        if (IsOwn)
        {
            if (Target != null) return "un rail, une goulotte ou un accessoire n'a pas de cible";
            if (Size == null) return "un rail, une goulotte ou un accessoire exige des dimensions";
            if (Kind == LayoutItemKind.Zone && ArticleRef != null) return "une zone ne porte pas d'article";
        }
        else
        {
            if (Target == null) return "cible absente";
            if (ArticleRef != null) return "un élément ciblé ne porte pas d'article (lu sur la cible)";
        }
        if (MountedOn != null)
        {
            if (IsOwn) return "seuls un appareil, un bornier ou un automate se posent sur un rail";
            if (MountedOn == Id) return "un élément ne peut pas être posé sur lui-même";
        }
        return LayoutLimits.Text(Label, "libellé");
    }
}

/// <summary>
/// Présentation d'une face sur un folio d'implantation : origine papier du coin haut-gauche de la face, échelle 1:n.
/// Aucune vérité géométrique (supprimer une vue ne perd aucun placement).
/// </summary>
public sealed record LayoutView : FolioEntity
{
    public required EntityId EnclosureId { get; init; }
    public LayoutFace Face { get; init; }
    /// <summary>Indice (1 à n) de la plaque ou de la porte présentée. Fichiers anciens : 1.</summary>
    [JsonIgnore]
    public int Sheet { get => SheetOffset + 1; init => SheetOffset = value - 1; }
    /// <summary>Forme persistée de <see cref="Sheet"/> (indice moins un), omise quand elle vaut 0 : un fichier sans autre plaque ni porte que la première est octet pour octet celui d'avant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SheetOffset { get; init; }
    public Point2 Origin { get; init; }
    public int ScaleDenominator { get; init; } = 10;
    /// <summary>
    /// Projection de la vue (<see cref="LayoutProjection.Face"/> par défaut). Membre ajouté au format v4 : omis tant qu'il vaut la vue de face, de sorte qu'un
    /// projet sans vue de côté ni plan de perçage s'écrit octet pour octet comme en v3. Vue de côté : <see cref="Face"/> et <see cref="Sheet"/> sans effet ;
    /// plan de perçage : <see cref="Face"/> = porte, <see cref="Sheet"/> = indice de porte.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public LayoutProjection Projection { get; init; }

    public string? Error() =>
        (Enum.IsDefined(Face) ? null : $"face invalide : {(int)Face}")
        ?? (Enum.IsDefined(Projection) ? null : $"projection invalide : {(int)Projection}")
        ?? (Projection == LayoutProjection.Drilling && Face != LayoutFace.Front ? "un plan de perçage est celui d'une porte" : null)
        ?? (Sheet >= 1 && Sheet <= LayoutLimits.MaxSheets ? null : $"indice de plaque ou de porte hors [1, {LayoutLimits.MaxSheets}] : {Sheet}")
        ?? LayoutLimits.Point(Origin, LayoutLimits.MaxCoordinate, "origine")
        ?? (Array.IndexOf(LayoutLimits.Scales, ScaleDenominator) >= 0 ? null : $"échelle 1:{ScaleDenominator} non admise");
}

/// <summary>Cote : deux points de face et un décalage ; la valeur affichée est recalculée, jamais saisie.</summary>
public sealed record LayoutDimension : Entity
{
    public required EntityId EnclosureId { get; init; }
    public LayoutFace Face { get; init; }
    /// <summary>Indice (1 à n) de la plaque ou de la porte cotée. Fichiers anciens : 1.</summary>
    [JsonIgnore]
    public int Sheet { get => SheetOffset + 1; init => SheetOffset = value - 1; }
    /// <summary>Forme persistée de <see cref="Sheet"/> (indice moins un), omise quand elle vaut 0 : un fichier sans autre plaque ni porte que la première est octet pour octet celui d'avant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SheetOffset { get; init; }
    public Point2 Start { get; init; }
    public Point2 End { get; init; }
    /// <summary>Décalage signé (mm de face), perpendiculaire à Start→End.</summary>
    public double Offset { get; init; } = 10;
    /// <summary>Cote posée par « Coter le matériel » : remplacée à la cotation suivante. Omise quand fausse (fichiers antérieurs inchangés).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Auto { get; init; }

    public string? Error()
    {
        if (!Enum.IsDefined(Face)) return $"face invalide : {(int)Face}";
        if (Sheet < 1 || Sheet > LayoutLimits.MaxSheets) return $"indice de plaque ou de porte hors [1, {LayoutLimits.MaxSheets}] : {Sheet}";
        if (LayoutLimits.Point(Start, LayoutLimits.MaxCoordinate, "point de départ de la cote") is { } ps) return ps;
        if (LayoutLimits.Point(End, LayoutLimits.MaxCoordinate, "point d'arrivée de la cote") is { } pe) return pe;
        if (!(Start.DistanceTo(End) > LayoutLimits.MinLength)) return "une cote a deux points distincts";
        return LayoutLimits.Finite(Offset, -LayoutLimits.MaxSize, LayoutLimits.MaxSize, "décalage");
    }
}
