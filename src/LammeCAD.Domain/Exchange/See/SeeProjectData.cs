using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Exchange.See;

/// <summary>
/// Contenu d'un projet SEE Electrical Expert (<c>.seexpprj</c>) appartenant à l'utilisateur, réduit aux données de conception (ADR-0022) :
/// folios, repères, points de raccordement, fils, bornes, câbles, matériel. Aucun dessin de symbole ni de cartouche n'y figure.
/// Coordonnées en pas de grille du folio, axe Y vers le haut. Les codes numériques sont ceux relevés dans les projets de l'utilisateur.
/// </summary>
public sealed record SeeProjectData(string Name, string Version)
{
    /// <summary>Champs du cartouche du projet, par nom de champ de SEE (« 01 » à « 14 », « DATEAFFCREA »).</summary>
    public ValueMap Info { get; init; }
    /// <summary>Langue principale des textes (fr, en, de, es ; « » : inconnue).</summary>
    public string Language { get; init; } = "";
    public ValueList<SeeSheet> Sheets { get; init; }
    public ValueList<SeeSymbol> Symbols { get; init; }
    public ValueList<SeePin> Pins { get; init; }
    public ValueList<SeeSegment> Segments { get; init; }
    public ValueList<SeeNet> Nets { get; init; }
    public ValueList<SeeReference> References { get; init; }
    public ValueList<SeeStrip> Strips { get; init; }
    public ValueList<SeeTerminal> Terminals { get; init; }
    public ValueList<SeeCable> Cables { get; init; }
    public ValueList<SeeCore> Cores { get; init; }
    public ValueList<SeeArticle> Articles { get; init; }
    public ValueList<SeeText> Texts { get; init; }
    public ValueList<SeeGraphic> Graphics { get; init; }
    public ValueList<SeeRevision> Revisions { get; init; }
    /// <summary>Images posées sur les folios (objets graphiques de type 16 lisibles).</summary>
    public ValueList<SeeImage> Images { get; init; }
    /// <summary>Plans d'implantation : passage des unités du plan aux mm du folio.</summary>
    public ValueList<SeePlan> Plans { get; init; }
    /// <summary>Rails d'implantation du projet (comptés : leur structure n'est pas relevée).</summary>
    public int Rails { get; init; }
}

/// <summary>Folio. <see cref="Type"/> : 9 schéma, 7 folio généré par SEE, 3 implantation, 13 page interne.</summary>
public sealed record SeeSheet(long Id, int Type, string Group, string Number, int Order, double Step, string Title, string Revision)
{
    public const int Drawing = 9, Generated = 7, Layout = 3, Internal = 13;

    /// <summary>Réalisateur, vérificateur, émetteur (lu comme approbateur, correspondance À VALIDER) et dates de création, vérification, approbation.</summary>
    public string DrawnBy { get; init; } = "";
    public string DrawnDate { get; init; } = "";
    public string CheckedBy { get; init; } = "";
    public string CheckedDate { get; init; } = "";
    public string ApprovedBy { get; init; } = "";
    public string ApprovedDate { get; init; } = "";
}

/// <summary>
/// Symbole posé : position, encombrement (avant rotation) et données ; jamais son dessin. <see cref="Function"/> : 10 renvoi départ, 11 arrivée, 12 vertical,
/// 201 entrée TOR, 202 sortie TOR, 207 en-tête de carte, 211 voie analogique, 566 cadre de localisation.
/// </summary>
public sealed record SeeSymbol(long Id, long SheetId, string Tag, int TagType, long? ReferenceId, double X, double Y, int Angle, double SizeX, double SizeY,
    int Function, double Left, double Bottom, double Right, double Top, string Location, ValueMap Attributes)
{
    public const int Out = 10, In = 11, Through = 12, DigitalIn = 201, DigitalOut = 202, CardHeader = 207, Analog = 211, LocationFrame = 566;
}

public sealed record SeePin(long Id, long SymbolId, string Name, double X, double Y, long? NetId);

public sealed record SeeSegment(long Id, long SheetId, double X1, double Y1, double X2, double Y2, long? NetId);

/// <summary>Potentiel de SEE : repère affiché et nature (1 puissance, 5 neutre, 8 terre, 10 et 11 réseau, 12 commande).</summary>
public sealed record SeeNet(long Id, string Label, int Kind, string Gauge)
{
    /// <summary>Tension nommée de l'équipotentielle (ex. « +24VDC ») ; « » : aucune.</summary>
    public string Voltage { get; init; } = "";
}

public sealed record SeeReference(long Id, string Tag);

public sealed record SeeStrip(long Id, string Tag)
{
    /// <summary>Butées d'arrêt : classe et code d'article, nombre posé (début + fin).</summary>
    public string StopClass { get; init; } = "";
    public string StopCode { get; init; } = "";
    public int Stops { get; init; }
}

/// <summary>Borne. <see cref="Type"/> 0 ou 1 : borne ; au-delà : accessoire (butée, séparation).</summary>
public sealed record SeeTerminal(long Id, long StripId, string Number, int Type, int Position, long? SymbolId);

public sealed record SeeCable(long Id, long? SymbolId, string Tag, string Type, string Gauge, double Length, string From, string To)
{
    public bool Twisted { get; init; }
    public bool Shielded { get; init; }
}

/// <summary>Âme : <see cref="SegmentId"/> et <see cref="MarkId"/> viennent du repère de câble posé sur le fil ; <see cref="TerminalId"/> = borne raccordée.</summary>
public sealed record SeeCore(long Id, long CableId, int Position, string Marking, string Color, string Gauge, bool Protective, long? SegmentId, long? MarkId, long? TerminalId)
{
    /// <summary>Autres bornes de l'âme (autre bout du câble), après <see cref="TerminalId"/>.</summary>
    public ValueList<long> OtherTerminals { get; init; }
}

/// <summary>Matériel affecté à un symbole (référence du fabricant).</summary>
public sealed record SeeArticle(long SymbolId, string Class, string Code, int Quantity);

public sealed record SeeText(long Id, long SheetId, string Value, double X, double Y, int Size, int Angle)
{
    /// <summary>Traductions du texte (langue fr, en, de, es → valeur), lues dans les autres langues du projet.</summary>
    public ValueMap Translations { get; init; } = ValueMap.Empty;
}

/// <summary>Trait libre du folio : 1 ligne et 4 trait court (4 valeurs), 2 rectangle (4 sommets), 16 image (non reprise) ; autre type : non repris.</summary>
public sealed record SeeGraphic(long Id, long SheetId, int Type, ValueList<double> Values);

public sealed record SeeRevision(string Index, int Order, string Date, string Author, string Label);
