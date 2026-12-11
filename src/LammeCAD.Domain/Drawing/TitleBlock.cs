using System.Globalization;
using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Cellule de texte d'un cartouche. <see cref="Box"/> : (X, Y) = point d'ancrage (ligne de base) relatif au coin haut-gauche du cartouche.
/// Texte = <see cref="Label"/> + valeur du <see cref="Field"/> tronquée à <see cref="MaxChars"/> (« … ») ; sans champ, c'est un libellé (grisé).
/// </summary>
/// <see cref="Color"/> : rôle de couleur du thème (<see cref="TitleBlockColors"/>) ; vide = libellé discret, valeur en encre.
/// <see cref="ShowIf"/> : champ conditionnel (vide = toujours) ; la cellule n'est dessinée que si ce champ a une valeur (ex. libellé « ADRESSE » si
/// <c>project.address</c> est renseigné). <see cref="MaxLines"/> : texte réparti sur ce nombre de lignes au plus, coupé aux espaces à
/// <see cref="MaxChars"/> caractères par ligne (interligne 1,45 × hauteur). Absents d'un ancien fichier : toujours affichée, une ligne.
public sealed record TitleBlockCell(Rect2 Box, string Label, string Field, double TextHeight, bool Bold, TextAnchor Anchor, int MaxChars, string Color = "",
    string ShowIf = "", int MaxLines = 1);

/// <summary>Aplat de couleur d'un cartouche (X, Y, largeur, hauteur relatifs au cartouche), coloré selon un rôle du thème (<c>accent</c> ou <c>tint</c>).</summary>
public sealed record TitleBlockFill(Rect2 Box, string Color);

/// <summary>Rôles de couleur des cellules et aplats, résolus par le <see cref="DrawingTheme"/> du projet.</summary>
public static class TitleBlockColors
{
    public const string Default = "", Accent = "accent", OnAccent = "onAccent", Tint = "tint", Ink = "ink", Label = "label";
    public static readonly IReadOnlyList<string> CellRoles = new[] { Default, Accent, OnAccent, Ink, Label };
    public static readonly IReadOnlyList<string> FillRoles = new[] { Accent, Tint };

    public static uint Resolve(string? role, DrawingTheme t, bool isLabel) => role switch
    {
        Accent => t.Accent, OnAccent => t.OnAccent, Tint => t.Tint, Ink => t.Ink, Label => t.Label,
        _ => isLabel ? t.Label : t.Ink,
    };
}

/// <summary>
/// Modèle de cartouche. <see cref="Lines"/> : segments (X, Y, Width, Height) = de (X, Y) à (X + Width, Y + Height), relatifs au cartouche.
/// <see cref="Fills"/> : aplats dessinés sous les traits et les textes (absents d'un ancien fichier = aucun). <see cref="Outline"/> : cadre extérieur
/// dessiné (absent d'un ancien fichier = vrai) ; faux pour un cartouche « ouvert » (style minimal).
/// <see cref="KeepOut"/> : zone interdite au dessin, relative au gabarit ; largeur ou hauteur nulle (défaut, ancien fichier) = tout le gabarit. Un modèle
/// de page de garde (toute la page) n'interdit que son petit cartouche.
/// </summary>
public sealed record TitleBlockTemplate(string Id, double Width, double Height, double RightOffset, double BottomOffset, ValueList<Rect2> Lines, ValueList<TitleBlockCell> Cells,
    ValueList<TitleBlockFill> Fills = default, bool Outline = true, Rect2 KeepOut = default)
{
    /// <summary>Zone interdite effective, relative au gabarit.</summary>
    public Rect2 EffectiveKeepOut => KeepOut.Width > 0 && KeepOut.Height > 0 ? KeepOut : new Rect2(0, 0, Width, Height);
}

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

    private static TitleBlockCell C(double x, double y, string label, string field, double h, bool bold, TextAnchor a, int max, string color) =>
        new(new Rect2(x, y, 0, 0), label, field, h, bold, a, max, color);

    /// <summary>
    /// « Moderne » (style B, défaut) : 180 × 28 mm, liseré d'accent à gauche, titre du folio en grand, grille fine (affaire, dessiné, date, indice) et
    /// numéro de folio en couleur d'accent. Couleurs données par le thème du projet.
    /// </summary>
    public static TitleBlockTemplate Modern { get; } = new("modern", 180, 28, 15, 15,
        ValueList.Of(new Rect2(82, 0, 0, 28), new Rect2(120, 0, 0, 28), new Rect2(155, 0, 0, 28), new Rect2(82, 14, 73, 0)),
        ValueList.Of(
            C(6, 5.5, "", "project.name", 2, false, TextAnchor.BottomLeft, 44, TitleBlockColors.Label),
            C(6, 16, "", "folio.title", 5, true, TextAnchor.BottomLeft, 26, TitleBlockColors.Ink),
            C(6, 24, "Client : ", "project.client", 2, false, TextAnchor.BottomLeft, 40, TitleBlockColors.Label),
            L(84, 4.2, "Affaire", 1.8), V(84, 9.6, "", "project.job", 2.4, false, TextAnchor.BottomLeft, 14),
            L(122, 4.2, "Dessiné", 1.8), V(122, 9.6, "", "titleblock.drawnBy", 2.4, false, TextAnchor.BottomLeft, 14),
            L(84, 18.2, "Date", 1.8), V(84, 23.6, "", "titleblock.date", 2.4, false, TextAnchor.BottomLeft, 14),
            L(122, 18.2, "Indice", 1.8), V(122, 23.6, "", "folio.revision", 2.4, true, TextAnchor.BottomLeft, 8),
            L(158, 4.6, "Folio", 1.8),
            C(166, 21, "", "folio.number", 10, true, TextAnchor.BottomCenter, 6, TitleBlockColors.Accent),
            C(178.5, 26, "/ ", "folio.count", 2.2, false, TextAnchor.BottomRight, 6, TitleBlockColors.Label)),
        ValueList.Of(new TitleBlockFill(new Rect2(0, 0, 2.5, 28), TitleBlockColors.Accent)));

    /// <summary>
    /// « Minimal » (style F, défaut des projets neufs) : 180 × 28 mm sans cadre ni grille, un liseré d'accent en tête, titre du folio en grand,
    /// projet et client, ligne affaire · dessiné · date · indice, grand numéro de folio en couleur d'accent à droite.
    /// </summary>
    public static TitleBlockTemplate Minimal { get; } = new("minimal", 180, 28, 15, 15,
        ValueList<Rect2>.Empty,
        ValueList.Of(
            C(0, 11, "", "folio.title", 5.2, true, TextAnchor.BottomLeft, 30, TitleBlockColors.Ink),
            C(0, 17.5, "", "project.name", 2.2, false, TextAnchor.BottomLeft, 34, TitleBlockColors.Label),
            C(76, 17.5, "Client : ", "project.client", 2.2, false, TextAnchor.BottomLeft, 26, TitleBlockColors.Label),
            C(0, 24, "Affaire ", "project.job", 2.1, false, TextAnchor.BottomLeft, 14, TitleBlockColors.Label),
            C(38, 24, "Dessiné ", "titleblock.drawnBy", 2.1, false, TextAnchor.BottomLeft, 14, TitleBlockColors.Label),
            C(76, 24, "Date ", "titleblock.date", 2.1, false, TextAnchor.BottomLeft, 12, TitleBlockColors.Label),
            C(112, 24, "Ind. ", "folio.revision", 2.1, false, TextAnchor.BottomLeft, 6, TitleBlockColors.Label),
            C(180, 22, "", "folio.number", 14, false, TextAnchor.BottomRight, 5, TitleBlockColors.Accent),
            C(180, 26.5, "folio / ", "folio.count", 1.9, false, TextAnchor.BottomRight, 6, TitleBlockColors.Label)),
        ValueList.Of(new TitleBlockFill(new Rect2(0, 2, 180, 1.2), TitleBlockColors.Accent)),
        Outline: false);

    /// <summary>Cartouches intégrés, dans l'ordre de présentation (identifiants réservés).</summary>
    public static IReadOnlyList<TitleBlockTemplate> BuiltIns { get; } = new[] { Minimal, Modern, Standard, Extended, Full };

    // ---------- pages de garde ----------

    /// <summary>Réglage du projet : identifiant du modèle de page de garde (intégré ou définition du projet) ; absent = <see cref="Cover"/>.</summary>
    public const string SettingCover = "cover.template";

    private static IEnumerable<TitleBlockCell> Shift(IEnumerable<TitleBlockCell> cells, double dx, double dy) =>
        cells.Select(c => c with { Box = c.Box with { X = c.Box.X + dx, Y = c.Box.Y + dy } });

    private static TitleBlockCell Caption(double x, double y, string label, string showIf, TextAnchor a = TextAnchor.BottomLeft) =>
        new(new Rect2(x, y, 0, 0), label, "", 3, false, a, 0, TitleBlockColors.Label, showIf);

    private static TitleBlockCell Value(double x, double y, string field, double h, int max, string color = TitleBlockColors.Ink, int lines = 1) =>
        new(new Rect2(x, y, 0, 0), "", field, h, false, TextAnchor.BottomLeft, max, color, "", lines);

    /// <summary>
    /// Page de garde « minimale » (style F) : toute la zone intérieure d'un A3 paysage (390 × 267 mm, réduite à l'échelle sur un format plus petit).
    /// Liseré d'accent, titre du folio en discret, nom du projet en très grand (2 lignes), informations sur deux colonnes (libellé affiché seulement si
    /// la valeur existe), description sur 4 lignes, logo du projet en haut à droite, indice de révision en grand dans la couleur d'accent et le
    /// cartouche minimal en bas à droite (seule zone interdite au dessin). Entièrement modifiable par l'éditeur de cartouche.
    /// </summary>
    public static TitleBlockTemplate Cover { get; } = new("garde-minimal", 390, 267, 15, 15,
        ValueList<Rect2>.Empty,
        new[]
        {
            Value(31, 60, "folio.title", 5, 60, TitleBlockColors.Label),
            Value(31, 78, "project.name", 14, 38, lines: 2),
            Caption(31, 120, "CLIENT", "project.client"), Value(31, 127, "project.client", 5, 50),
            Caption(195, 120, "AFFAIRE", "project.job"), Value(195, 127, "project.job", 5, 50),
            Caption(31, 138, "ADRESSE", "project.address"), Value(31, 145, "project.address", 5, 50),
            Caption(195, 138, "AUTEUR", "project.author"), Value(195, 145, "project.author", 5, 50),
            Caption(31, 156, "DATE", "dossier.date"), Value(31, 163, "dossier.date", 5, 50),
            Caption(195, 156, "DESSINÉ PAR", "titleblock.drawnBy"), Value(195, 163, "titleblock.drawnBy", 5, 50),
            Value(31, 180, "project.description", 4, 95, lines: 4),
            new TitleBlockCell(new Rect2(279, 18, 80, 40), "", ImageLogoField, 1, false, TextAnchor.BottomLeft, 0),
            Caption(359, 189, "RÉVISION", "revision.1.index", TextAnchor.BottomRight),
            new TitleBlockCell(new Rect2(359, 215, 0, 0), "", "revision.current", 22, false, TextAnchor.BottomRight, 6, TitleBlockColors.Accent, "revision.1.index"),
        }.Concat(Shift(Minimal.Cells, 210, 239)).ToValueList(),
        ValueList.Of(new TitleBlockFill(new Rect2(31, 46, 70, 2), TitleBlockColors.Accent), new TitleBlockFill(new Rect2(210, 241, 180, 1.2), TitleBlockColors.Accent)),
        Outline: false, KeepOut: new Rect2(210, 239, 180, 28));

    /// <summary>Modèles de page de garde intégrés (identifiants réservés, copiables et modifiables dans l'éditeur de cartouche).</summary>
    public static IReadOnlyList<TitleBlockTemplate> Covers { get; } = new[] { Cover };

    /// <summary>Tous les gabarits intégrés : cartouches puis pages de garde.</summary>
    public static IReadOnlyList<TitleBlockTemplate> AllBuiltIns { get; } = BuiltIns.Concat(Covers).ToArray();

    /// <summary>Page de garde générée d'un projet avec palette : dessinée par le modèle de page de garde du projet (et non par son cartouche).</summary>
    public static bool IsStyledCover(ProjectInfo? info, Folio folio) =>
        DrawingThemes.IsStyled(info) && Reports.EndFolioMarks.GroupOf(folio) is { } g && Reports.EndFolioMarks.KindOf(g) == Reports.EndFolioKind.Cover;

    /// <summary>Modèle de page de garde du projet : <see cref="SettingCover"/> (intégré ou définition), sinon <see cref="Cover"/>.</summary>
    public static TitleBlockTemplate CoverOf(ProjectInfo? info, IReadOnlyList<TitleBlockDefinition> definitions) =>
        Find(info != null && info.Settings.TryGetValue(SettingCover, out var v) ? v : null, definitions) ?? Cover;

    /// <summary>Cartouche écrit dans les projets NEUFS et les modèles : <see cref="Minimal"/> (style F).</summary>
    public static TitleBlockTemplate Default => Minimal;

    /// <summary>
    /// Cartouche d'un projet sans choix enregistré (fichiers existants) : <see cref="Standard"/>, pour qu'un projet ancien se dessine à l'identique ;
    /// les projets neufs portent explicitement <see cref="Default"/>.
    /// </summary>
    public static TitleBlockTemplate Fallback => Standard;

    /// <summary>Modèle choisi par <c>titleblock.template</c> parmi les cartouches intégrés ; valeur absente ou inconnue → <see cref="Fallback"/>.</summary>
    public static TitleBlockTemplate Resolve(ProjectInfo? info) =>
        // (conservé : ≡ Resolve(info, folio sans propriété, []) pour les cartouches intégrés)
        Find(info != null && info.Settings.TryGetValue(SettingTemplate, out var v) ? v : null, Array.Empty<TitleBlockDefinition>()) ?? Fallback;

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
        "project.name", "project.client", "project.job", "project.standard", "project.description", "project.author", "project.address", "dossier.date",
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
        else if (IsStyledCover(info, folio)) return CoverOf(info, definitions);
        else if (info != null && info.Settings.TryGetValue(SettingTemplate, out var pv) && pv.Trim().Length > 0) id = pv.Trim();
        return Find(id, definitions) ?? Fallback;
    }

    /// <summary>Identifiant réservé à un gabarit intégré, cartouche ou page de garde (insensible à la casse).</summary>
    public static bool IsBuiltInId(string? id) => id != null && AllBuiltIns.Any(b => b.Id.Equals(id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Cartouche d'identifiant donné (intégrés puis définitions du projet), sinon null.</summary>
    public static TitleBlockTemplate? Find(string? id, IReadOnlyList<TitleBlockDefinition> definitions)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        id = id.Trim();
        foreach (var b in AllBuiltIns) if (b.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return b;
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
            .With("project.description", S("project.description")).With("project.author", S("project.author")).With("project.address", S("project.address"))
            .With("dossier.date", folio.Properties.TryGetValue(Reports.EndFolioMarks.DateKey, out var dd) ? dd : "")
            .With("folio.title", folio.Title.Length > 0 ? folio.Title : folio.Name)
            .With("folio.name", folio.Name).With("folio.kind", folio.Kind.ToString())
            .With("folio.number", LammeCAD.Domain.Dossier.FolioNumbering.Of(info).Label(folio)).With("folio.count", folioCount.ToString(inv))
            .With("folio.of", LammeCAD.Domain.Dossier.FolioNumbering.Of(info).Label(folio) + "/" + folioCount.ToString(inv))
            .With("folio.revision", string.IsNullOrEmpty(folio.Revision) ? "-" : folio.Revision);
        foreach (var k in UserFields) m = m.With(k, S(k));
        // signataires et dates : le folio prime sur le projet
        foreach (var k in Projects.FolioSignatures.Keys) m = m.With(k, Projects.FolioSignatures.Of(info, folio, k));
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

    /// <summary>Champ texte d'une cellule : champ fixe connu ou variable <c>var.X</c>.</summary>
    public static bool IsTextField(string field) =>
        KnownFields.Contains(field) && field != ImageLogoField
        || (field.StartsWith(VariablePrefix, StringComparison.Ordinal) && IsVariableName(field[VariablePrefix.Length..]));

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
        else if (IsBuiltInId(t.Id)) e.Add($"identifiant « {t.Id} » réservé à un cartouche intégré");
        if (!(Fin(t.Width) && t.Width > 0 && t.Width <= 1000)) e.Add("largeur hors ]0, 1000] mm");
        if (!(Fin(t.Height) && t.Height > 0 && t.Height <= 1000)) e.Add("hauteur hors ]0, 1000] mm");
        if (!(Fin(t.RightOffset) && t.RightOffset is >= 0 and <= 1000)) e.Add("décalage droit hors [0, 1000] mm");
        if (!(Fin(t.BottomOffset) && t.BottomOffset is >= 0 and <= 1000)) e.Add("décalage bas hors [0, 1000] mm");
        if (t.Lines.Count > MaxLines) e.Add($"plus de {MaxLines} segments");
        if (t.Cells.Count > MaxCells) e.Add($"plus de {MaxCells} cellules");
        if (t.Fills.Count > MaxLines) e.Add($"plus de {MaxLines} aplats");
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
        foreach (var f in t.Fills)
        {
            i++;
            if (f == null) { e.Add($"aplat {i} nul"); continue; }
            if (!(In(f.Box.X, f.Box.Y) && In(f.Box.X + f.Box.Width, f.Box.Y + f.Box.Height) && f.Box.Width > 0 && f.Box.Height > 0)) e.Add($"aplat {i} vide ou hors du gabarit");
            if (!TitleBlockColors.FillRoles.Contains(f.Color ?? "")) e.Add($"aplat {i} : couleur inconnue « {f.Color} »");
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
            if (!TitleBlockColors.CellRoles.Contains(c.Color ?? "")) e.Add($"cellule {i} : couleur inconnue « {c.Color} »");
            if (c.Field == null) e.Add($"cellule {i} : champ nul");
            else if (c.Field.Length > 0 && !IsTextField(c.Field) && !IsImageField(c.Field)) e.Add($"cellule {i} : champ inconnu « {c.Field} »");
            if (c.ShowIf == null || (c.ShowIf.Length > 0 && !IsTextField(c.ShowIf))) e.Add($"cellule {i} : champ conditionnel inconnu « {c.ShowIf} »");
            if (c.MaxLines is < 1 or > 20) e.Add($"cellule {i} : nombre de lignes hors [1, 20]");
        }
        if (t.KeepOut.Width > 0 && t.KeepOut.Height > 0 && !(In(t.KeepOut.X, t.KeepOut.Y) && In(t.KeepOut.X + t.KeepOut.Width, t.KeepOut.Y + t.KeepOut.Height)))
            e.Add("zone interdite hors du gabarit");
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
    /// <summary>Thème <c>null</c> = <see cref="DrawingThemes.Classic"/> (noir et blanc, rendu d'origine) ; un aplat de couleur 0 n'est pas dessiné.</summary>
    public static ValueList<DrawItem> Draw(TitleBlockTemplate t, ValueMap fields, double folioW, double folioH, ImageAsset? logo = null, IReadOnlyList<ImageAsset>? images = null,
        DrawingTheme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(t);
        var th = theme ?? DrawingThemes.Classic;
        double s = Scale(t, folioW, folioH);
        double x = folioW - t.RightOffset - (t.Width * s), y = folioH - t.BottomOffset - (t.Height * s);
        var items = new List<DrawItem>();
        const double w = 0.35;
        static ValueList<Point2> Box(double x0, double y0, double bw, double bh) =>
            ValueList.Of(new Point2(x0, y0), new Point2(x0 + bw, y0), new Point2(x0 + bw, y0 + bh), new Point2(x0, y0 + bh));
        Point2 P(double px, double py) => new(x + (px * s), y + (py * s));
        foreach (var f in t.Fills)
            if (TitleBlockColors.Resolve(f.Color, th, false) is var fc and not 0)
                items.Add(new DrawPolyline(Layer, fc, 0, DashStyle.Solid, Box(x + (f.Box.X * s), y + (f.Box.Y * s), f.Box.Width * s, f.Box.Height * s), true, true));
        if (t.Outline) items.Add(new DrawPolyline(Layer, th.Border, w, DashStyle.Solid, Box(x, y, t.Width * s, t.Height * s), true, false));
        foreach (var l in t.Lines)
            items.Add(new DrawLine(Layer, th.Grid, th.Grid == th.Border ? w : 0.25, DashStyle.Solid, P(l.X, l.Y), P(l.X + l.Width, l.Y + l.Height)));
        string Value(string field) => fields.TryGetValue(field, out var v) ? v : "";
        foreach (var c in t.Cells)
        {
            if (c.ShowIf is { Length: > 0 } cond && Value(cond).Trim().Length == 0) continue;
            if (IsImageField(c.Field))
            {
                if (ResolveImage(c.Field, logo, images) is { } img && c.Box.Width > 0 && c.Box.Height > 0)
                    items.Add(new DrawImage(Layer, DrawPlacement.InkColor, 0, DashStyle.Solid, new Rect2(x + (c.Box.X * s), y + (c.Box.Y * s), c.Box.Width * s, c.Box.Height * s), img));
                continue;
            }
            var color = TitleBlockColors.Resolve(c.Color, th, c.Field.Length == 0);
            var lines = c.MaxLines > 1 && c.MaxChars > 0
                ? WrapLines(DrawPlacement.OneLine(c.Field.Length == 0 ? c.Label : c.Label + Value(c.Field)), c.MaxChars, c.MaxLines)
                : new List<string> { DrawPlacement.OneLine(c.Field.Length == 0 ? c.Label : c.Label + Fit(Value(c.Field), c.MaxChars)) };
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Length > 0)
                    items.Add(new DrawText(Layer, color, 0, DashStyle.Solid, P(c.Box.X, c.Box.Y + (i * c.TextHeight * 1.45)), lines[i], c.TextHeight * s, 0, c.Anchor, c.Bold));
        }
        return items.ToValueList();
    }

    /// <summary>
    /// Échelle du gabarit sur le folio : 1, sauf s'il ne tient pas dans le folio avec des marges égales à ses décalages (page de garde A3 posée sur
    /// un A4) : il est alors réduit proportionnellement. Les cartouches 180 mm tiennent sur tous les formats usuels (échelle 1, rendu inchangé).
    /// </summary>
    public static double Scale(TitleBlockTemplate t, double folioW, double folioH)
    {
        ArgumentNullException.ThrowIfNull(t);
        double availW = folioW - (2 * t.RightOffset), availH = folioH - (2 * t.BottomOffset);
        if (t.Width <= availW || availW <= 0) availW = t.Width;
        if (t.Height <= availH || availH <= 0) availH = t.Height;
        return Math.Min(availW / t.Width, availH / t.Height);
    }

    /// <summary>Texte réparti aux espaces sur <paramref name="maxLines"/> lignes d'au plus <paramref name="maxChars"/> caractères (dernière tronquée par « … »).</summary>
    internal static List<string> WrapLines(string text, int maxChars, int maxLines)
    {
        var lines = new List<string>();
        var current = new System.Text.StringBuilder();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            if (current.Length > 0 && current.Length + 1 + word.Length > maxChars)
            {
                if (lines.Count == maxLines - 1) { current.Append(' ').Append(string.Join(' ', words.Skip(i))); break; }
                lines.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(word);
        }
        if (current.Length > 0 || lines.Count == 0) lines.Add(current.ToString());
        return lines.Select(l => Fit(l, maxChars)).ToList();
    }
}
