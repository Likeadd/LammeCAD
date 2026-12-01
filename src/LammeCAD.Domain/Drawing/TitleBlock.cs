using System.Globalization;
using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Cellule de texte d'un cartouche. <see cref="Box"/> : (X, Y) = point d'ancrage (ligne de base) relatif au coin haut-gauche du cartouche.
/// Texte = <see cref="Label"/> + valeur du <see cref="Field"/> tronquée à <see cref="MaxChars"/> (« … ») ; sans champ, c'est un libellé (grisé).
/// </summary>
public sealed record TitleBlockCell(Rect2 Box, string Label, string Field, double TextHeight, bool Bold, TextAnchor Anchor, int MaxChars);

/// <summary>Modèle de cartouche. <see cref="Lines"/> : segments (X, Y, Width, Height) = de (X, Y) à (X + Width, Y + Height), relatifs au cartouche.</summary>
public sealed record TitleBlockTemplate(string Id, double Width, double Height, double RightOffset, double BottomOffset, ValueList<Rect2> Lines, ValueList<TitleBlockCell> Cells);

/// <summary>Cartouches intégrés (propres à LammeCAD) et dessin partagé par l'écran, le PDF, le DXF et l'impression.</summary>
public static class TitleBlocks
{
    public const string Layer = "VC_TITLEBLOCK";
    public const string SettingTemplate = "titleblock.template";
    /// <summary>Réglage du projet : identifiant (<see cref="EntityId"/>) de l'<see cref="ImageAsset"/> utilisée comme logo.</summary>
    public const string SettingLogo = "titleblock.logo";
    /// <summary>Champ d'une cellule image : la cellule (<c>Box</c> = X, Y, largeur, hauteur) reçoit le logo du projet.</summary>
    public const string ImageLogoField = "image.logo";
    /// <summary>Préfixe d'un champ image : <c>image.logo</c> (logo du projet) ou <c>image.&lt;nom&gt;</c> (image embarquée de ce nom, voir <see cref="IsImageName"/>).</summary>
    public const string ImagePrefix = "image.";
    public static readonly string[] UserFields = { "titleblock.company", "titleblock.drawnBy", "titleblock.checkedBy", "titleblock.date", "titleblock.projectNumber" };

    private static TitleBlockCell L(double x, double y, string label, double h = 2.2) => new(new Rect2(x, y, 0, 0), label, "", h, false, TextAnchor.BottomLeft, 0);
    private static TitleBlockCell V(double x, double y, string label, string field, double h, bool bold, TextAnchor a, int max) => new(new Rect2(x, y, 0, 0), label, field, h, bold, a, max);

    private static readonly Rect2[] StandardLines =
    {
        new(0, 9, 180, 0), new(120, 0, 0, 28), new(150, 9, 0, 19),
    };

    private static readonly TitleBlockCell[] StandardCells =
    {
        L(1.5, 3, "Projet"), V(3, 7.3, "", "project.name", 3.4, false, TextAnchor.BottomLeft, 34),
        V(123, 5.5, "Client : ", "project.client", 2.2, false, TextAnchor.BottomLeft, 24),
        L(1.5, 12, "Titre"), V(3, 22, "", "folio.title", 5, true, TextAnchor.BottomLeft, 24),
        L(122, 12, "Folio"), V(135, 22, "", "folio.number", 5, true, TextAnchor.BottomCenter, 0),
        L(152, 12, "Ind."), V(165, 22, "", "folio.revision", 3.4, false, TextAnchor.BottomCenter, 0),
    };

    /// <summary>Reproduit exactement le cartouche d'origine : 180 × 28 mm à 15 mm des bords bas et droit.</summary>
    public static TitleBlockTemplate Standard { get; } = new("standard", 180, 28, 15, 15, StandardLines.ToValueList(), StandardCells.ToValueList());

    /// <summary>180 × 40 : ajoute une rangée « Dessiné », « Vérifié », « Date », « Folio n/N ».</summary>
    public static TitleBlockTemplate Extended { get; } = new("extended", 180, 40, 15, 15,
        StandardLines.Concat(new Rect2[] { new(0, 28, 180, 0), new(45, 28, 0, 12), new(90, 28, 0, 12), new(135, 28, 0, 12) }).ToValueList(),
        StandardCells.Concat(new[]
        {
            L(1.5, 31, "Dessiné"), V(3, 37, "", "titleblock.drawnBy", 3.4, false, TextAnchor.BottomLeft, 20),
            L(46.5, 31, "Vérifié"), V(48, 37, "", "titleblock.checkedBy", 3.4, false, TextAnchor.BottomLeft, 20),
            L(91.5, 31, "Date"), V(93, 37, "", "titleblock.date", 3.4, false, TextAnchor.BottomLeft, 20),
            V(136.5, 37, "Folio ", "folio.of", 3.4, false, TextAnchor.BottomLeft, 12),
        }).ToValueList());

    private static IEnumerable<TitleBlockCell> RevisionCells()
    {
        yield return L(31.5, 44.3, "Ind."); yield return L(43.5, 44.3, "Date"); yield return L(73.5, 44.3, "Auteur"); yield return L(103.5, 44.3, "Modification");
        for (int r = 1; r <= 3; r++)
        {
            double y = 44.6 + (6 * r);
            yield return V(31.5, y, "", $"revision.{r}.index", 2.8, true, TextAnchor.BottomLeft, 6);
            yield return V(43.5, y, "", $"revision.{r}.date", 2.8, false, TextAnchor.BottomLeft, 10);
            yield return V(73.5, y, "", $"revision.{r}.author", 2.8, false, TextAnchor.BottomLeft, 14);
            yield return V(103.5, y, "", $"revision.{r}.description", 2.8, false, TextAnchor.BottomLeft, 48);
        }
    }

    /// <summary>180 × 64 : « extended » + logo du projet (28 × 22 mm) et tableau des 3 dernières révisions.</summary>
    public static TitleBlockTemplate Full { get; } = new("full", 180, 64, 15, 15,
        Extended.Lines.Concat(new Rect2[]
        {
            new(0, 40, 180, 0), new(30, 40, 0, 24), new(42, 40, 0, 24), new(72, 40, 0, 24), new(102, 40, 0, 24),
            new(30, 46, 150, 0), new(30, 52, 150, 0), new(30, 58, 150, 0),
        }).ToValueList(),
        Extended.Cells.Concat(new[] { new TitleBlockCell(new Rect2(1, 41, 28, 22), "", ImageLogoField, 1, false, TextAnchor.BottomLeft, 0) }).Concat(RevisionCells()).ToValueList());

    /// <summary>Modèle choisi par <c>titleblock.template</c> (<c>standard</c> / <c>extended</c>) ; valeur absente ou illisible → <see cref="Standard"/>.</summary>
    public static TitleBlockTemplate Resolve(ProjectInfo? info) =>
        // (conservé : ≡ Resolve(info, folio sans propriété, []) pour les cartouches intégrés)
        info != null && info.Settings.TryGetValue(SettingTemplate, out var v) && v.Trim().Equals("extended", StringComparison.OrdinalIgnoreCase) ? Extended : Standard;

    /// <summary>Clé de <see cref="Folio.Properties"/> : identifiant du cartouche du folio (absent ou blanc = suivre le projet).</summary>
    public const string FolioSettingTemplate = "titleblock.template";
    /// <summary>Préfixe des variables (<c>var.X</c>) dans <see cref="ProjectInfo.Settings"/>, <see cref="Folio.Properties"/> et les cellules.</summary>
    public const string VariablePrefix = "var.";
    public const string CodecFormat = "lammecad.titleblock";
    /// <summary>Version écrite des .vtb : 2 depuis les cellules <c>image.&lt;nom&gt;</c> ; les .vtb de version 1 restent lus (<see cref="MinCodecVersion"/>).</summary>
    public const int CodecVersion = 2, MinCodecVersion = 1;
    public const int MaxBytes = 256 * 1024, MaxDepth = 16, MaxLines = 200, MaxCells = 200, MaxVariableValue = 256;

    /// <summary>Champs fixes connus d'une cellule (hors variables <c>var.X</c>).</summary>
    public static readonly IReadOnlyList<string> KnownFields = new[]
    {
        "project.name", "project.client", "project.job", "project.standard", "project.description", "project.author",
        "folio.title", "folio.name", "folio.kind", "folio.number", "folio.count", "folio.of", "folio.revision",
    }.Concat(UserFields).Concat(RevisionFieldNames()).Append(ImageLogoField).ToArray();

    private static IEnumerable<string> RevisionFieldNames()
    {
        yield return "project.revision"; yield return "revision.current"; yield return "revision.date"; yield return "revision.author"; yield return "revision.description";
        for (int r = 1; r <= DrawingRevisions.TableRows; r++)
            foreach (var c in new[] { "index", "date", "author", "description" }) yield return $"revision.{r}.{c}";
    }

    /// <summary>Champ d'une cellule image (<c>image.logo</c> ou <c>image.&lt;nom&gt;</c> au nom valide).</summary>
    public static bool IsImageField(string? field) =>
        field != null && field.StartsWith(ImagePrefix, StringComparison.Ordinal) && (field == ImageLogoField || IsImageName(field[ImagePrefix.Length..]));

    /// <summary>Nom d'image adressable par un champ : <c>[A-Za-z0-9_]{1,32}</c> (même alphabet que les variables).</summary>
    public static bool IsImageName(string? name) => IsVariableName(name);

    /// <summary>Image désignée par un champ : <c>image.logo</c> → <paramref name="logo"/> ; <c>image.X</c> → image de nom X (insensible à la casse) ; sinon nul.</summary>
    public static ImageAsset? ResolveImage(string field, ImageAsset? logo, IReadOnlyList<ImageAsset>? images)
    {
        if (field == ImageLogoField) return logo;
        if (images == null || !IsImageField(field)) return null;
        var n = field[ImagePrefix.Length..];
        foreach (var a in images) if (a.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) return a;
        return null;
    }

    /// <summary>Nom valide dérivé d'un nom de fichier : sans extension, caractères hors alphabet remplacés par « _ », 32 au plus ; vide → « image ».</summary>
    public static string SuggestImageName(string? fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName ?? "");
        var chars = stem.Select(c => c < 128 && (char.IsAsciiLetterOrDigit(c) || c == '_') ? c : '_').Take(32).ToArray();
        var n = new string(chars).Trim('_');
        return n.Length == 0 ? "image" : n;
    }

    /// <summary>Nom de variable valide : <c>[A-Za-z0-9_]{1,32}</c>.</summary>
    public static bool IsVariableName(string? name) =>
        name != null && name.Length is >= 1 and <= 32 && name.All(c => c < 128 && (char.IsAsciiLetterOrDigit(c) || c == '_'));

    /// <summary>Valeur de variable valide : ≤ 256 caractères, sans caractère de contrôle.</summary>
    public static bool IsVariableValue(string? v) => v != null && v.Length <= MaxVariableValue && !v.Any(char.IsControl);

    /// <summary>
    /// Cartouche d'un folio : <c>Folio.Properties[titleblock.template]</c>, sinon celui du projet, sinon <c>standard</c> ; identifiant cherché parmi les
    /// cartouches intégrés puis <paramref name="definitions"/> (ordinal, insensible à la casse) ; inconnu → <see cref="Standard"/> (association tolérée).
    /// </summary>
    public static TitleBlockTemplate Resolve(ProjectInfo? info, Folio folio, IReadOnlyList<TitleBlockDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(definitions);
        string? id = null;
        if (folio.Properties.TryGetValue(FolioSettingTemplate, out var fv) && fv.Trim().Length > 0) id = fv.Trim();
        else if (info != null && info.Settings.TryGetValue(SettingTemplate, out var pv) && pv.Trim().Length > 0) id = pv.Trim();
        return Find(id, definitions) ?? Standard;
    }

    /// <summary>Cartouche d'identifiant donné (intégrés puis définitions du projet), sinon null.</summary>
    public static TitleBlockTemplate? Find(string? id, IReadOnlyList<TitleBlockDefinition> definitions)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        if (id.Equals(Standard.Id, StringComparison.OrdinalIgnoreCase)) return Standard;
        if (id.Equals(Extended.Id, StringComparison.OrdinalIgnoreCase)) return Extended;
        if (id.Equals(Full.Id, StringComparison.OrdinalIgnoreCase)) return Full;
        foreach (var d in definitions) if (d.Template.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return d.Template;
        return null;
    }

    /// <summary>
    /// Champs : projet, client, affaire, norme, description, auteur, titre (sinon nom), nom, type, numéro, nombre de folios, indice (« - » si vide),
    /// saisies <c>titleblock.*</c>, variables <c>var.X</c> (le folio prime sur le projet). Jamais l'horloge.
    /// </summary>
    public static ValueMap Fields(ProjectInfo? info, Folio folio, int folioCount)
    {
        ArgumentNullException.ThrowIfNull(folio);
        var inv = CultureInfo.InvariantCulture;
        string S(string k) => info != null && info.Settings.TryGetValue(k, out var v) ? v : "";
        var m = ValueMap.Empty
            .With("project.name", info?.Name ?? "").With("project.client", info?.Client ?? "")
            .With("project.job", info?.Job ?? "").With("project.standard", info?.Standard ?? "")
            .With("project.description", S("project.description")).With("project.author", S("project.author"))
            .With("folio.title", folio.Title.Length > 0 ? folio.Title : folio.Name)
            .With("folio.name", folio.Name).With("folio.kind", folio.Kind.ToString())
            .With("folio.number", LammeCAD.Domain.Dossier.FolioNumbering.Of(info).Label(folio)).With("folio.count", folioCount.ToString(inv))
            .With("folio.of", LammeCAD.Domain.Dossier.FolioNumbering.Of(info).Label(folio) + "/" + folioCount.ToString(inv))
            .With("folio.revision", string.IsNullOrEmpty(folio.Revision) ? "-" : folio.Revision);
        foreach (var k in UserFields) m = m.With(k, S(k));
        m = AddRevisionFields(m, info);
        if (info != null)
            foreach (var kv in info.Settings) if (kv.Key.StartsWith(VariablePrefix, StringComparison.Ordinal)) m = m.With(kv.Key, kv.Value);
        foreach (var kv in folio.Properties) if (kv.Key.StartsWith(VariablePrefix, StringComparison.Ordinal)) m = m.With(kv.Key, kv.Value);
        return m;
    }

    /// <summary>
    /// Champs de révision : <c>project.revision</c> / <c>revision.current</c> (indice courant, « - » sans révision), <c>revision.date|author|description</c> (dernière ligne),
    /// <c>revision.N.index|date|author|description</c> (N = 1 : la plus récente, jusqu'à 6 ; vides au-delà).
    /// </summary>
    private static ValueMap AddRevisionFields(ValueMap m, ProjectInfo? info)
    {
        var rows = info?.Revisions ?? default;
        var last = rows.Count > 0 ? rows[^1] : null;
        m = m.With("project.revision", DrawingRevisions.Current(info)).With("revision.current", DrawingRevisions.Current(info))
            .With("revision.date", last?.Date ?? "").With("revision.author", last?.Author ?? "").With("revision.description", last?.Description ?? "");
        for (int r = 1; r <= DrawingRevisions.TableRows; r++)
        {
            var row = r <= rows.Count ? rows[rows.Count - r] : null;
            m = m.With($"revision.{r}.index", row?.Index ?? "").With($"revision.{r}.date", row?.Date ?? "")
                .With($"revision.{r}.author", row?.Author ?? "").With($"revision.{r}.description", row?.Description ?? "");
        }
        return m;
    }

    /// <summary>Logo du projet : l'image désignée par <c>titleblock.logo</c>, sinon nul (absente ou identifiant inconnu : cellule vide).</summary>
    public static ImageAsset? Logo(IEnumerable<ImageAsset> images, ProjectInfo? info)
    {
        ArgumentNullException.ThrowIfNull(images);
        if (info == null || !info.Settings.TryGetValue(SettingLogo, out var v) || !Guid.TryParse(v, out var g)) return null;
        var id = new EntityId(g);
        return images.FirstOrDefault(a => a.Id == id);
    }

    // ---------- validation et codec (entrée non fiable) ----------

    private static bool Fin(double v) => double.IsFinite(v);

    /// <summary>
    /// Règles d'un gabarit (import et document) : identifiant <c>[a-z0-9-]{1,32}</c> non réservé, dimensions et décalages finis dans les bornes,
    /// ≤ 200 segments et ≤ 200 cellules dans l'enveloppe (tolérance 0,01 mm), hauteur de texte, nombre de caractères, libellé et champ valides.
    /// Retourne les motifs de refus ; vide = valide. L'unicité parmi les définitions est vérifiée par le document.
    /// </summary>
    public static ValueList<string> Validate(TitleBlockTemplate t)
    {
        var e = new List<string>();
        if (t == null) return ValueList.Of("gabarit nul");
        if (t.Id == null || t.Id.Length is < 1 or > 32 || !t.Id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            e.Add("identifiant : 1 à 32 caractères parmi a-z, 0-9 et « - »");
        else if (t.Id is "standard" or "extended" or "full") e.Add($"identifiant « {t.Id} » réservé à un cartouche intégré");
        if (!(Fin(t.Width) && t.Width > 0 && t.Width <= 1000)) e.Add("largeur hors ]0, 1000] mm");
        if (!(Fin(t.Height) && t.Height > 0 && t.Height <= 1000)) e.Add("hauteur hors ]0, 1000] mm");
        if (!(Fin(t.RightOffset) && t.RightOffset is >= 0 and <= 1000)) e.Add("décalage droit hors [0, 1000] mm");
        if (!(Fin(t.BottomOffset) && t.BottomOffset is >= 0 and <= 1000)) e.Add("décalage bas hors [0, 1000] mm");
        if (t.Lines.Count > MaxLines) e.Add($"plus de {MaxLines} segments");
        if (t.Cells.Count > MaxCells) e.Add($"plus de {MaxCells} cellules");
        if (e.Count > 0) return e.ToValueList();
        const double tol = 0.01;
        bool In(double x, double y) => Fin(x) && Fin(y) && x >= -tol && x <= t.Width + tol && y >= -tol && y <= t.Height + tol;
        int i = 0;
        foreach (var l in t.Lines)
        {
            i++;
            if (!(In(l.X, l.Y) && In(l.X + l.Width, l.Y + l.Height))) e.Add($"segment {i} hors du gabarit");
        }
        i = 0;
        foreach (var c in t.Cells)
        {
            i++;
            if (c == null) { e.Add($"cellule {i} nulle"); continue; }
            if (!In(c.Box.X, c.Box.Y)) e.Add($"cellule {i} : ancre hors du gabarit");
            if (IsImageField(c.Field) && !(Fin(c.Box.Width) && Fin(c.Box.Height) && c.Box.Width > 0 && c.Box.Height > 0 && In(c.Box.X + c.Box.Width, c.Box.Y + c.Box.Height)))
                e.Add($"cellule {i} : cadre de l'image (ou du logo) vide ou hors du gabarit");
            if (!(Fin(c.TextHeight) && c.TextHeight > 0 && c.TextHeight <= 50)) e.Add($"cellule {i} : hauteur de texte hors ]0, 50] mm");
            if (c.MaxChars is < 0 or > 256) e.Add($"cellule {i} : nombre de caractères hors [0, 256]");
            if (!Enum.IsDefined(c.Anchor)) e.Add($"cellule {i} : ancrage inconnu");
            if (c.Label == null || c.Label.Length > 128 || c.Label.Any(char.IsControl)) e.Add($"cellule {i} : libellé de 128 caractères au plus, sans caractère de contrôle");
            if (c.Field == null) e.Add($"cellule {i} : champ nul");
            else if (c.Field.Length > 0 && !KnownFields.Contains(c.Field) && !IsImageField(c.Field)
                && !(c.Field.StartsWith(VariablePrefix, StringComparison.Ordinal) && IsVariableName(c.Field[VariablePrefix.Length..])))
                e.Add($"cellule {i} : champ inconnu « {c.Field} »");
        }
        return e.ToValueList();
    }

    private static readonly JsonSerializerOptions CodecOptions = new(DomainJson.Options) { MaxDepth = MaxDepth };

    /// <summary>Enveloppe <c>{ "format": "lammecad.titleblock", "version": 2, "template": … }</c> en UTF-8.</summary>
    public static byte[] Encode(TitleBlockTemplate t)
    {
        ArgumentNullException.ThrowIfNull(t);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("format", CodecFormat);
            w.WriteNumber("version", CodecVersion);
            w.WritePropertyName("template");
            JsonSerializer.Serialize(w, t, CodecOptions);
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>Décode et valide un cartouche importé (≤ 256 Kio, profondeur ≤ 16) ; tout écart est un refus intégral avec message, jamais une exception.</summary>
    public static Result<TitleBlockTemplate, string> TryDecode(ReadOnlySpan<byte> json)
    {
        static Result<TitleBlockTemplate, string> Fail(string m) => Result<TitleBlockTemplate, string>.Fail(m);
        if (json.Length > MaxBytes) return Fail($"cartouche trop volumineux ({json.Length} octets > {MaxBytes})");
        if (json.Length == 0) return Fail("fichier vide");
        if (!System.Text.Unicode.Utf8.IsValid(json)) return Fail("texte UTF-8 invalide");
        try
        {
            using var doc = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = MaxDepth });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail("enveloppe absente");
            if (!root.TryGetProperty("format", out var fmt) || fmt.ValueKind != JsonValueKind.String || fmt.GetString() != CodecFormat)
                return Fail("format de cartouche absent ou inconnu");
            if (!root.TryGetProperty("version", out var ver) || ver.ValueKind != JsonValueKind.Number || !ver.TryGetInt32(out int version))
                return Fail("version de cartouche absente");
            if (version > CodecVersion) return Fail("cartouche d'une version plus récente");
            if (version < MinCodecVersion) return Fail($"version de cartouche non prise en charge : {version}");
            if (!root.TryGetProperty("template", out var body) || body.ValueKind != JsonValueKind.Object) return Fail("gabarit absent");
            var t = body.Deserialize<TitleBlockTemplate>(CodecOptions);
            if (t == null) return Fail("gabarit nul");
            var errors = Validate(t);
            return errors.Count > 0 ? Fail("gabarit refusé : " + string.Join(" ; ", errors.Take(5))) : Result<TitleBlockTemplate, string>.Ok(t);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or ArgumentException or NotSupportedException or OverflowException)
        {
            return Fail("JSON illisible : " + ex.Message);
        }
    }

    /// <summary>Troncature au nombre de caractères (« … » en dernier), sans métrique de police.</summary>
    public static string Fit(string s, int max) => max <= 0 || s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>Éléments du cartouche en coordonnées papier du folio (coin haut-gauche du cartouche à (W − droite − largeur, H − bas − hauteur)).</summary>
    public static ValueList<DrawItem> Draw(TitleBlockTemplate t, ValueMap fields, double folioW, double folioH, ImageAsset? logo = null, IReadOnlyList<ImageAsset>? images = null)
    {
        ArgumentNullException.ThrowIfNull(t);
        double x = folioW - t.RightOffset - t.Width, y = folioH - t.BottomOffset - t.Height;
        var items = new List<DrawItem>();
        const double w = 0.35;
        items.Add(new DrawPolyline(Layer, DrawPlacement.InkColor, w, DashStyle.Solid,
            ValueList.Of(new Point2(x, y), new Point2(x + t.Width, y), new Point2(x + t.Width, y + t.Height), new Point2(x, y + t.Height)), true, false));
        foreach (var l in t.Lines)
            items.Add(new DrawLine(Layer, DrawPlacement.InkColor, w, DashStyle.Solid, new Point2(x + l.X, y + l.Y), new Point2(x + l.X + l.Width, y + l.Y + l.Height)));
        foreach (var c in t.Cells)
        {
            if (IsImageField(c.Field))
            {
                if (ResolveImage(c.Field, logo, images) is { } img && c.Box.Width > 0 && c.Box.Height > 0)
                    items.Add(new DrawImage(Layer, DrawPlacement.InkColor, 0, DashStyle.Solid, new Rect2(x + c.Box.X, y + c.Box.Y, c.Box.Width, c.Box.Height), img));
                continue;
            }
            string text = c.Field.Length == 0 ? c.Label : c.Label + Fit(fields.TryGetValue(c.Field, out var v) ? v : "", c.MaxChars);
            text = DrawPlacement.OneLine(text);
            if (text.Length == 0) continue;
            items.Add(new DrawText(Layer, c.Field.Length == 0 ? DrawPlacement.MutedColor : DrawPlacement.InkColor, 0, DashStyle.Solid,
                new Point2(x + c.Box.X, y + c.Box.Y), text, c.TextHeight, 0, c.Anchor, c.Bold));
        }
        return items.ToValueList();
    }
}
