using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Entities;

/// <summary>Identifiant stable (GUID) d'une entité.</summary>
[JsonConverter(typeof(EntityIdConverter))]
public readonly record struct EntityId(Guid Value)
{
    public static EntityId New() => new(Guid.NewGuid());
    public override string ToString() => Value.ToString("N");
    public static EntityId Parse(string s) => new(Guid.Parse(s));
}

internal sealed class EntityIdConverter : JsonConverter<EntityId>
{
    public override EntityId Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => ReadId(ref r);
    public override void Write(Utf8JsonWriter w, EntityId v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString());
    public override EntityId ReadAsPropertyName(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => ReadId(ref r);
    public override void WriteAsPropertyName(Utf8JsonWriter w, EntityId v, JsonSerializerOptions o) => w.WritePropertyName(v.ToString());

    /// <summary>Entrée non fiable : null, non-chaîne ou GUID invalide → <see cref="JsonException"/> (jamais d'exception brute).</summary>
    private static EntityId ReadId(ref Utf8JsonReader r) =>
        r.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && Guid.TryParse(r.GetString(), out var g)
            ? new EntityId(g)
            : throw new JsonException($"identifiant d'entité invalide ({r.TokenType})");
}

/// <summary>Entité persistée, immuable. Toute modification = nouvelle instance (<c>with</c>) via une transaction.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(ProjectInfo), "project")]
[JsonDerivedType(typeof(Folio), "folio")]
[JsonDerivedType(typeof(GraphicShape), "shape")]
[JsonDerivedType(typeof(TextItem), "text")]
[JsonDerivedType(typeof(SymbolInstance), "symbol")]
[JsonDerivedType(typeof(Wire), "wire")]
[JsonDerivedType(typeof(Component), "component")]
[JsonDerivedType(typeof(TerminalStrip), "terminalStrip")]
[JsonDerivedType(typeof(Terminal), "terminal")]
[JsonDerivedType(typeof(Cable), "cable")]
[JsonDerivedType(typeof(CableCore), "cableCore")]
[JsonDerivedType(typeof(PlcDevice), "plc")]
[JsonDerivedType(typeof(IoModule), "ioModule")]
[JsonDerivedType(typeof(IoPoint), "ioPoint")]
[JsonDerivedType(typeof(Board), "board")]
[JsonDerivedType(typeof(Circuit), "circuit")]
[JsonDerivedType(typeof(Enclosure), "enclosure")]
[JsonDerivedType(typeof(LayoutItem), "layoutItem")]
[JsonDerivedType(typeof(LayoutView), "layoutView")]
[JsonDerivedType(typeof(LayoutDimension), "layoutDimension")]
[JsonDerivedType(typeof(NetworkSettings), "networkSettings")]
[JsonDerivedType(typeof(TitleBlockDefinition), "titleBlockDefinition")]
[JsonDerivedType(typeof(LayerDefinition), "layerDefinition")]
[JsonDerivedType(typeof(EmbeddedSymbol), "embeddedSymbol")]
[JsonDerivedType(typeof(ImageAsset), "imageAsset")]
[JsonDerivedType(typeof(ProjectMacro), "projectMacro")]
[JsonDerivedType(typeof(MacroOccurrence), "macroOccurrence")]
[JsonDerivedType(typeof(ProjectAttachment), "projectAttachment")]
[JsonDerivedType(typeof(TextGlossary), "textGlossary")]
[JsonDerivedType(typeof(FolioImage), "folioImage")]
public abstract record Entity
{
    public required EntityId Id { get; init; }
}

/// <summary>Entité dessinée sur un folio.</summary>
public abstract record FolioEntity : Entity
{
    public required EntityId FolioId { get; init; }
    public int ZOrder { get; init; }
    public string Layer { get; init; } = "0";
}

public sealed record ProjectInfo : Entity
{
    public string Name { get; init; } = "Nouveau projet";
    public string Client { get; init; } = "";
    public string Job { get; init; } = "";
    public string Standard { get; init; } = "IEC";
    public string Language { get; init; } = "fr";
    public ValueMap Settings { get; init; } = ValueMap.Empty;
    /// <summary>Tableau de révisions (ancienne → récente). Absent d'un fichier ancien = vide ; vide = non écrit (octets des projets existants inchangés).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ValueList<DrawingRevision> Revisions { get; init; }
}

public enum FolioKind { Multiwire, SingleLine, Synoptic, Terminal, Plc, Layout, Fluid, Cover, Bom, Other }

public sealed record Folio : Entity
{
    public string Name { get; init; } = "Folio";
    public int Number { get; init; } = 1;
    public string Title { get; init; } = "";
    public FolioKind Kind { get; init; } = FolioKind.Multiwire;
    /// <summary>Format en mm (défaut A3 paysage).</summary>
    public double Width { get; init; } = 420;
    public double Height { get; init; } = 297;
    public string Revision { get; init; } = "";
    public double GridSpacing { get; init; } = 5;
    public int Columns { get; init; } = 20;
    public int Rows { get; init; } = 8;
    /// <summary>Propriétés libres du folio : <c>titleblock.template</c> (cartouche du folio), <c>var.X</c> (variables de cartouche). Absent d'un fichier ancien = vide ; vide = non écrit (octets des projets existants inchangés).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ValueMap Properties { get; init; } = ValueMap.Empty;
}

public enum ShapeKind { Line, Rect, Circle, Arc, Polyline }
public enum DashStyle { Solid, Dash, Dot, DashDot }

/// <summary>Style de trait. <see cref="Color"/> en ARGB.</summary>
public sealed record Stroke(double Width = 0.25, uint Color = 0xFF000000, DashStyle Dash = DashStyle.Solid);

/// <summary>Forme : Line (2 pts) · Rect (2 coins) · Circle (centre + Radius) · Arc (centre + Radius + angles °) · Polyline (n pts).</summary>
public sealed record GraphicShape : FolioEntity
{
    public ShapeKind Kind { get; init; }
    public ValueList<Point2> Points { get; init; }
    public double Radius { get; init; }
    public double StartAngle { get; init; }
    public double SweepAngle { get; init; }
    public Stroke Stroke { get; init; } = new();
    public bool Filled { get; init; }
    /// <summary>
    /// Cadre de localisation (rectangle uniquement) : segment IEC 81346 « + » sans le signe (ex. « EXT », « A2 ») attribué aux symboles placés dedans
    /// (matériel hors de l'armoire ou du coffret). Nul = simple rectangle ; absent d'un fichier ancien, non écrit quand nul (octets inchangés).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Location { get; init; }

    /// <summary>Vrai pour un rectangle portant une localisation.</summary>
    [JsonIgnore]
    public bool IsLocationFrame => Kind == ShapeKind.Rect && !string.IsNullOrWhiteSpace(Location) && Points.Count >= 2;
}

/// <summary>
/// Image posée sur un folio (photo, plan, schéma reçu en image) : les octets sont ceux de l'<see cref="ImageAsset"/> <see cref="ImageId"/> du projet,
/// dessinée dans <see cref="Box"/> (mm folio) sans déformation, centrée. Image absente du projet : rien n'est dessiné.
/// </summary>
public sealed record FolioImage : FolioEntity
{
    public EntityId ImageId { get; init; }
    public Rect2 Box { get; init; }
}

public enum TextAnchor { TopLeft, TopCenter, TopRight, MiddleLeft, Center, MiddleRight, BottomLeft, BottomCenter, BottomRight }

public sealed record TextItem : FolioEntity
{
    public Point2 Position { get; init; }
    public string Text { get; init; } = "";
    public double Height { get; init; } = 3.5;
    public double Angle { get; init; }
    public TextAnchor Anchor { get; init; } = TextAnchor.BottomLeft;
    public uint Color { get; init; } = 0xFF000000;
}

public sealed record SymbolInstance : FolioEntity
{
    /// <summary>Clé de <c>SymbolDefinition</c> dans la bibliothèque.</summary>
    public required string SymbolKey { get; init; }
    public Point2 Position { get; init; }
    public Rotation90 Rotation { get; init; }
    public bool Mirror { get; init; }
    /// <summary>Repère affiché (ex. « K1 »). Vide si porté par le composant.</summary>
    public string Tag { get; init; } = "";
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
    public EntityId? ComponentId { get; init; }

    public Transform2 Transform => new(Position, Rotation, Mirror);
}

/// <summary>Fil : polyligne <b>orthogonale</b> (≥ 2 points).</summary>
public sealed record Wire : FolioEntity
{
    public ValueList<Point2> Points { get; init; }
    public string? WireType { get; init; }
    public string? Number { get; init; }
    public bool NumberLocked { get; init; }
    /// <summary>Couleur IEC 60757 (<c>Cables.WireColors</c>, forme canonique) ; « » = non renseignée (anciens fichiers lus sans ce champ).</summary>
    public string Color { get; init; } = "";
    /// <summary>Classe de conducteur (<c>Wiring.WireClasses</c> : puissance, commande AC/DC, 0 V, neutre, PE, HT, signal) ; « » = aucune (aspect historique).</summary>
    public string Class { get; init; } = "";

    public static bool IsOrthogonal(IReadOnlyList<Point2> pts)
    {
        if (pts.Count < 2) return false;
        for (int i = 1; i < pts.Count; i++)
            if (!(Math.Abs(pts[i].X - pts[i - 1].X) < Point2.Tolerance || Math.Abs(pts[i].Y - pts[i - 1].Y) < Point2.Tolerance)) return false;
        return true;
    }
}

/// <summary>Équipement logique regroupant plusieurs représentations (bobine + pôles + auxiliaires).</summary>
public sealed record Component : Entity
{
    public string Tag { get; init; } = "";
    public string FunctionCode { get; init; } = "";
    public string? ArticleRef { get; init; }
    public ValueMap Attributes { get; init; } = ValueMap.Empty;
}

/// <summary>Options JSON canoniques du domaine (aller-retour sans perte).</summary>
public static class DomainJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(Entity e) => JsonSerializer.Serialize(e, Options);
    public static Entity Deserialize(string json) => JsonSerializer.Deserialize<Entity>(json, Options) ?? throw new JsonException("entité nulle");
}
