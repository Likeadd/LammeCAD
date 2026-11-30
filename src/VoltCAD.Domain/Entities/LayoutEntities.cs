using System.Text.Json.Serialization;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Entities;

/// <summary>Face d'une armoire : porte (vue de face) ou plaque de montage (vue de fond).</summary>
public enum LayoutFace { Front, MountingPlate }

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
    /// <summary>Nombre de portes (indices 1 à n, toutes de <see cref="Width"/> × <see cref="Height"/>). Fichiers anciens : 1.</summary>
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

    /// <summary>Largeur de la face en mm : porte = largeur extérieure, plaque = largeur de plaque.</summary>
    public double FaceWidth(LayoutFace face) => face == LayoutFace.Front ? Width : PlateWidth;

    /// <summary>Hauteur de la face en mm.</summary>
    public double FaceHeight(LayoutFace face) => face == LayoutFace.Front ? Height : PlateHeight;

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
        ?? (Rules == null ? "règles nulles" : Rules.Error());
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

    public string? Error() =>
        (Enum.IsDefined(Face) ? null : $"face invalide : {(int)Face}")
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
