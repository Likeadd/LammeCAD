using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Exchange;

/// <summary>Projet encodé pour l'atelier en ligne : JSON et compteurs (objets écrits, objets non représentables ignorés).</summary>
public sealed record WebProjectEncoded(string Json, int Exported, int Skipped);

/// <summary>Projet web décodé : nom, entités prêtes à poser sur un folio, objets ignorés (invalides ou non représentables).</summary>
public sealed record WebProjectDecoded(string Name, IReadOnlyList<FolioEntity> Entities, int Skipped);

/// <summary>Folio d'un projet web (nom et entités).</summary>
public sealed record WebFolio(string Name, IReadOnlyList<FolioEntity> Entities);

/// <summary>Folio décodé : identifiant neuf du folio et entités prêtes à poser.</summary>
public sealed record WebFolioDecoded(EntityId FolioId, string Name, IReadOnlyList<FolioEntity> Entities);

/// <summary>Projet web complet décodé (un ou plusieurs folios) et objets ignorés.</summary>
public sealed record WebProjectDocument(string Name, IReadOnlyList<WebFolioDecoded> Folios, int Skipped);

/// <summary>
/// Échange de projets entre l'atelier en ligne (<c>web/</c>) et l'application Windows. Format des deux côtés :
/// <c>{ "name": "...", "entities": [ ... ] }</c> (même forme que le JSON exporté par l'atelier).
/// Seuls les objets de dessin d'un folio sont échangés : symboles, fils, textes et formes (rectangle, ligne, cercle).
/// Les objets logiques (borniers, câbles, automates, variantes…) ne sont pas représentés : ils sont ignorés et comptés.
/// Entrée non fiable : bornes de taille, de nombre et de coordonnées, aucun throw hors <see cref="InvalidDataException"/>.
/// </summary>
public static class WebProjectCodec
{
    public const int MaxNameLength = 120;
    public const int MaxSymbolKeyLength = 200;
    public const int MaxTagLength = 40;
    public const int MaxEntities = 10000;
    public const int MaxFolios = 50;
    public const int MaxPoints = 2000;
    public const int MaxTextLength = 1000;
    public const int MaxJsonBytes = 3 * 1024 * 1024;
    public const double MaxCoordinate = 100000;
    public const int MaxZ = 100000;

    private static readonly JsonWriterOptions Writer = new() { Indented = true };

    // Classes de conducteur : seules celles qui ont le même sens des deux côtés sont reprises telles quelles.
    // « control » (web) n'a pas d'équivalent unique (AC ou DC) et devient sans classe ; l'inverse donne « control ».
    private static string ClassToWindows(string? web) => web switch
    {
        "power" => "power",
        "neutral" => "neutral",
        "pe" => "pe",
        "signal" => "signal",
        _ => ""
    };

    private static string ClassToWeb(string? windows) => windows switch
    {
        "power" => "power",
        "neutral" => "neutral",
        "pe" => "pe",
        "signal" => "signal",
        _ => "control"
    };

    /// <summary>Encode les objets d'un folio (triés par ordre d'affichage) au format de l'atelier en ligne.</summary>
    public static WebProjectEncoded Encode(string? name, IEnumerable<FolioEntity> entities)
    {
        var cleanName = CleanName(name, "Projet");
        using var stream = new MemoryStream();
        int exported = 0, skipped = 0;
        using (var w = new Utf8JsonWriter(stream, Writer))
        {
            w.WriteStartObject();
            w.WriteString("name", cleanName);
            w.WriteStartArray("entities");
            foreach (var entity in entities.OrderBy(e => e.ZOrder).ThenBy(e => e.Id.Value))
            {
                if (WriteEntity(w, entity)) exported++;
                else skipped++;
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return new WebProjectEncoded(Encoding.UTF8.GetString(stream.ToArray()), exported, skipped);
    }

    private static bool WriteEntity(Utf8JsonWriter w, FolioEntity entity)
    {
        int z = Math.Clamp(entity.ZOrder, -MaxZ, MaxZ);
        switch (entity)
        {
            case SymbolInstance s when !string.IsNullOrWhiteSpace(s.SymbolKey) && Finite(s.Position):
                w.WriteStartObject();
                w.WriteString("id", s.Id.ToString());
                w.WriteString("kind", "symbol");
                w.WriteString("symbolKey", s.SymbolKey);
                WritePoint(w, "x", "y", s.Position);
                w.WriteNumber("rotation", (int)s.Rotation);
                w.WriteBoolean("mirror", s.Mirror);
                w.WriteString("tag", s.Tag.Length > MaxTagLength ? s.Tag[..MaxTagLength] : s.Tag);
                w.WriteNumber("z", z);
                w.WriteEndObject();
                return true;
            case Wire wire when wire.Points.Count >= 2 && wire.Points.Count <= MaxPoints && wire.Points.All(Finite):
                w.WriteStartObject();
                w.WriteString("id", wire.Id.ToString());
                w.WriteString("kind", "wire");
                WritePoints(w, "points", wire.Points);
                if (!string.IsNullOrEmpty(wire.Number)) w.WriteString("number", wire.Number.Length > MaxTagLength ? wire.Number[..MaxTagLength] : wire.Number);
                w.WriteString("wireClass", ClassToWeb(wire.Class));
                w.WriteNumber("z", z);
                w.WriteEndObject();
                return true;
            case TextItem text when !string.IsNullOrWhiteSpace(text.Text) && Finite(text.Position):
                var value = text.Text.Length > MaxTextLength ? text.Text[..MaxTextLength] : text.Text;
                w.WriteStartObject();
                w.WriteString("id", text.Id.ToString());
                w.WriteString("kind", "text");
                WritePoint(w, "x", "y", text.Position);
                w.WriteString("text", value);
                w.WriteNumber("height", Math.Clamp(text.Height, 0.5, 100));
                w.WriteNumber("z", z);
                w.WriteEndObject();
                return true;
            case GraphicShape shape when Finite(shape.Points):
                var kind = shape.Kind switch
                {
                    ShapeKind.Rect when shape.Points.Count >= 2 => "rect",
                    ShapeKind.Line when shape.Points.Count == 2 => "line",
                    ShapeKind.Circle when shape.Points.Count >= 1 && shape.Radius > 0 => "circle",
                    _ => null
                };
                if (kind is null) return false;
                w.WriteStartObject();
                w.WriteString("id", shape.Id.ToString());
                w.WriteString("kind", "shape");
                w.WriteString("shape", kind);
                var points = kind switch
                {
                    "rect" or "line" => shape.Points.Take(2).ToArray(),
                    _ => new[] { shape.Points[0] }
                };
                WritePoints(w, "points", points);
                if (kind == "circle") w.WriteNumber("radius", shape.Radius);
                w.WriteNumber("z", z);
                w.WriteEndObject();
                return true;
            default:
                return false;
        }
    }

    private static void WritePoint(Utf8JsonWriter w, string xn, string yn, Point2 p)
    {
        w.WriteNumber(xn, Round(p.X));
        w.WriteNumber(yn, Round(p.Y));
    }

    private static void WritePoints(Utf8JsonWriter w, string property, IReadOnlyList<Point2> points)
    {
        w.WriteStartArray(property);
        foreach (var p in points)
        {
            w.WriteStartObject();
            WritePoint(w, "x", "y", p);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static double Round(double v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);

    private static bool Finite(Point2 p) => double.IsFinite(p.X) && double.IsFinite(p.Y) && Math.Abs(p.X) <= MaxCoordinate && Math.Abs(p.Y) <= MaxCoordinate;

    private static bool Finite(IReadOnlyList<Point2> points) => points.All(Finite);

    /// <summary>
    /// Encode un projet complet (tous ses folios) : <c>{ "name": "...", "folios": [ { "name": "...", "entities": [ ... ] } ] }</c>.
    /// Les compteurs couvrent l'ensemble des folios.
    /// </summary>
    public static WebProjectEncoded EncodeProject(string? name, IEnumerable<WebFolio> folios)
    {
        var cleanName = CleanName(name, "Projet");
        using var stream = new MemoryStream();
        int exported = 0, skipped = 0;
        using (var w = new Utf8JsonWriter(stream, Writer))
        {
            w.WriteStartObject();
            w.WriteString("name", cleanName);
            w.WriteStartArray("folios");
            foreach (var folio in folios.Take(MaxFolios))
            {
                w.WriteStartObject();
                w.WriteString("name", CleanName(folio.Name, "Folio"));
                w.WriteStartArray("entities");
                foreach (var entity in folio.Entities.OrderBy(e => e.ZOrder).ThenBy(e => e.Id.Value))
                {
                    if (WriteEntity(w, entity)) exported++;
                    else skipped++;
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return new WebProjectEncoded(Encoding.UTF8.GetString(stream.ToArray()), exported, skipped);
    }

    /// <summary>
    /// Décode un projet complet : forme actuelle <c>{ name, folios }</c> ou forme simple <c>{ name, entities }</c>
    /// (un seul folio « Folio 1 »). Chaque folio reçoit un identifiant neuf.
    /// </summary>
    /// <exception cref="InvalidDataException">Texte absent, trop grand, JSON invalide, folios ou entités absents ou trop nombreux.</exception>
    public static WebProjectDocument DecodeProject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Projet en ligne vide.");
        if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes) throw new InvalidDataException("Projet en ligne trop volumineux (3 Mo maximum).");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (JsonException) { throw new InvalidDataException("Projet en ligne illisible : JSON invalide."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Projet en ligne illisible : objet attendu.");
            var name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
            var folios = new List<WebFolioDecoded>();
            int skipped = 0, total = 0;
            if (root.TryGetProperty("folios", out var foliosEl))
            {
                if (foliosEl.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Projet en ligne illisible : liste de folios invalide.");
                if (foliosEl.GetArrayLength() > MaxFolios) throw new InvalidDataException("Projet en ligne trop volumineux : trop de folios.");
                int index = 0;
                foreach (var f in foliosEl.EnumerateArray())
                {
                    index++;
                    if (f.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Projet en ligne illisible : folio invalide.");
                    var fname = f.TryGetProperty("name", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() : null;
                    if (!f.TryGetProperty("entities", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Projet en ligne illisible : liste d'objets absente.");
                    if (arr.GetArrayLength() > MaxEntities - total) throw new InvalidDataException("Projet en ligne trop volumineux : trop d'objets.");
                    total += arr.GetArrayLength();
                    var folioId = EntityId.New();
                    var list = new List<FolioEntity>();
                    foreach (var el in arr.EnumerateArray())
                    {
                        var entity = DecodeEntity(el, folioId);
                        if (entity != null) list.Add(entity);
                        else skipped++;
                    }
                    folios.Add(new WebFolioDecoded(folioId, CleanName(fname, "Folio " + index), list));
                }
                if (folios.Count == 0) throw new InvalidDataException("Projet en ligne illisible : aucun folio.");
            }
            else if (root.TryGetProperty("entities", out var arrSingle) && arrSingle.ValueKind == JsonValueKind.Array)
            {
                if (arrSingle.GetArrayLength() > MaxEntities) throw new InvalidDataException("Projet en ligne trop volumineux : trop d'objets.");
                var folioId = EntityId.New();
                var list = new List<FolioEntity>();
                foreach (var el in arrSingle.EnumerateArray())
                {
                    var entity = DecodeEntity(el, folioId);
                    if (entity != null) list.Add(entity);
                    else skipped++;
                }
                folios.Add(new WebFolioDecoded(folioId, "Folio 1", list));
            }
            else throw new InvalidDataException("Projet en ligne illisible : liste d'objets absente.");
            return new WebProjectDocument(CleanName(name, "Projet en ligne"), folios, skipped);
        }
    }

    /// <summary>
    /// Décode un projet de l'atelier en ligne pour un folio donné (identifiants neufs, <c>FolioId</c> = <paramref name="folioId"/>).
    /// Les objets invalides ou non représentables sont ignorés et comptés.
    /// </summary>
    /// <exception cref="InvalidDataException">Texte absent, trop grand, JSON invalide ou liste d'entités absente ou trop longue.</exception>
    public static WebProjectDecoded Decode(string? json, EntityId folioId)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("Projet en ligne vide.");
        if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes) throw new InvalidDataException("Projet en ligne trop volumineux (3 Mo maximum).");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (JsonException) { throw new InvalidDataException("Projet en ligne illisible : JSON invalide."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Projet en ligne illisible : objet attendu.");
            var name = root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
            if (!root.TryGetProperty("entities", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Projet en ligne illisible : liste d'objets absente.");
            if (arr.GetArrayLength() > MaxEntities) throw new InvalidDataException("Projet en ligne trop volumineux : trop d'objets.");
            var list = new List<FolioEntity>();
            int skipped = 0;
            foreach (var el in arr.EnumerateArray())
            {
                var entity = DecodeEntity(el, folioId);
                if (entity != null) list.Add(entity);
                else skipped++;
            }
            return new WebProjectDecoded(CleanName(name, "Projet en ligne"), list, skipped);
        }
    }

    private static FolioEntity? DecodeEntity(JsonElement el, EntityId folioId)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (!el.TryGetProperty("kind", out var kindEl) || kindEl.ValueKind != JsonValueKind.String) return null;
        int z = ReadZ(el);
        switch (kindEl.GetString())
        {
            case "symbol":
            {
                var key = ReadString(el, "symbolKey", MaxSymbolKeyLength);
                if (string.IsNullOrWhiteSpace(key)) return null;
                if (!ReadPoint(el, out var pos)) return null;
                return new SymbolInstance
                {
                    Id = EntityId.New(),
                    FolioId = folioId,
                    SymbolKey = key,
                    Position = pos,
                    Rotation = ReadRotation(el),
                    Mirror = el.TryGetProperty("mirror", out var m) && m.ValueKind == JsonValueKind.True,
                    Tag = ReadString(el, "tag", MaxTagLength) ?? "",
                    ZOrder = z
                };
            }
            case "wire":
            {
                var points = ReadPoints(el, "points");
                if (points == null || points.Count < 2 || !Wire.IsOrthogonal(points)) return null;
                return new Wire
                {
                    Id = EntityId.New(),
                    FolioId = folioId,
                    Points = new ValueList<Point2>(points),
                    Number = ReadString(el, "number", MaxTagLength),
                    Class = ClassToWindows(ReadString(el, "wireClass", 32)),
                    ZOrder = z
                };
            }
            case "text":
            {
                var text = ReadString(el, "text", MaxTextLength);
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (!ReadPoint(el, out var pos)) return null;
                double height = ReadNumber(el, "height") is { } h && h is >= 0.5 and <= 100 ? h : 3.5;
                return new TextItem { Id = EntityId.New(), FolioId = folioId, Position = pos, Text = text, Height = height, ZOrder = z };
            }
            case "shape":
            {
                var kind = ReadString(el, "shape", 16);
                var points = ReadPoints(el, "points");
                if (kind == null || points == null) return null;
                ShapeKind shape;
                switch (kind)
                {
                    case "rect":
                        if (points.Count < 2) return null;
                        shape = ShapeKind.Rect;
                        points = points.Take(2).ToList();
                        break;
                    case "line":
                        if (points.Count != 2) return null;
                        shape = ShapeKind.Line;
                        break;
                    case "circle":
                        if (points.Count < 1) return null;
                        shape = ShapeKind.Circle;
                        points = points.Take(1).ToList();
                        break;
                    default:
                        return null;
                }
                double radius = 0;
                if (shape == ShapeKind.Circle)
                {
                    if (ReadNumber(el, "radius") is not { } r || r <= 0 || r > MaxCoordinate) return null;
                    radius = r;
                }
                return new GraphicShape
                {
                    Id = EntityId.New(),
                    FolioId = folioId,
                    Kind = shape,
                    Points = new ValueList<Point2>(points),
                    Radius = radius,
                    ZOrder = z
                };
            }
            default:
                return null;
        }
    }

    private static string CleanName(string? name, string fallback)
    {
        var clean = (name ?? "").Trim();
        if (clean.Length == 0) return fallback;
        return clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean;
    }

    private static string? ReadString(JsonElement el, string property, int maxLength)
    {
        if (!el.TryGetProperty(property, out var v) || v.ValueKind != JsonValueKind.String) return null;
        var s = v.GetString() ?? "";
        if (s.Length == 0) return null;
        return s.Length > maxLength ? s[..maxLength] : s;
    }

    private static double? ReadNumber(JsonElement el, string property)
    {
        if (!el.TryGetProperty(property, out var v) || v.ValueKind != JsonValueKind.Number) return null;
        if (!v.TryGetDouble(out var d) || !double.IsFinite(d)) return null;
        return d;
    }

    private static int ReadZ(JsonElement el) => ReadNumber(el, "z") is { } z ? (int)Math.Clamp(Math.Round(z), -MaxZ, MaxZ) : 0;

    private static Rotation90 ReadRotation(JsonElement el)
    {
        if (ReadNumber(el, "rotation") is not { } r) return Rotation90.R0;
        int quarter = (int)Math.Round(r / 90.0, MidpointRounding.AwayFromZero);
        int deg = ((quarter % 4) + 4) % 4 * 90;
        return (Rotation90)deg;
    }

    private static bool ReadPoint(JsonElement el, out Point2 point)
    {
        point = Point2.Origin;
        if (!el.TryGetProperty("x", out var xEl) || !el.TryGetProperty("y", out var yEl)) return false;
        if (xEl.ValueKind != JsonValueKind.Number || yEl.ValueKind != JsonValueKind.Number) return false;
        if (!xEl.TryGetDouble(out var x) || !yEl.TryGetDouble(out var y)) return false;
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > MaxCoordinate || Math.Abs(y) > MaxCoordinate) return false;
        point = new Point2(x, y);
        return true;
    }

    private static List<Point2>? ReadPoints(JsonElement el, string property)
    {
        if (!el.TryGetProperty(property, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        if (arr.GetArrayLength() > MaxPoints) return null;
        var points = new List<Point2>();
        foreach (var p in arr.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Object || !ReadPoint(p, out var pt)) return null;
            points.Add(pt);
        }
        return points;
    }
}
