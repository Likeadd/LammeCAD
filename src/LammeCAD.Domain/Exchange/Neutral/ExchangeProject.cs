using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Exchange.Neutral;

/// <summary>Bornes du modèle neutre (spec 18 § 8) : dépassement = refus intégral.</summary>
public static class ExchangeLimits
{
    public const int MaxFolios = 10_000, MaxItems = 500_000, MaxText = 4096, MaxId = 64, MaxDensity = 200;
    /// <summary>
    /// Admission du calcul de potentiels, mesurée sur l'index du moteur : entrées par case (<see cref="MaxDensity"/>), candidats lus par les requêtes
    /// ponctuelles (<see cref="MaxNeighbours"/>, « trop dense ») ; cases d'index par folio (<see cref="MaxFolioCells"/>, mémoire) et au total
    /// (<see cref="MaxCells"/>, temps), « trop étendu ».
    /// </summary>
    public const int MaxNeighbours = 12_000_000, MaxFolioCells = 1_500_000, MaxCells = 8_000_000;
    public const double MaxCoordinate = 1e6;

    /// <summary>Identifiant source admis : <c>[A-Za-z0-9_.-]{1,64}</c>.</summary>
    public static bool IsId(string? id) =>
        id is { Length: >= 1 and <= MaxId } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');
}

public sealed record ExInfo(string Name, string Client, string Job, string Standard, string Language, ValueMap Settings);

public sealed record ExFolio(string Id, string Name, int Number, string Title, FolioKind Kind, double Width, double Height, string Revision,
    double GridSpacing, int Columns, int Rows, ValueMap Properties);

public sealed record ExComponent(string Id, string Tag, string FunctionCode, string? ArticleRef, ValueMap Attributes);

public sealed record ExPlacement(string Id, string Folio, string Symbol, Point2 Position, Rotation90 Rotation, bool Mirror, string Tag, string? Component,
    string Layer, int ZOrder, ValueMap Attributes);

public sealed record ExWire(string Id, string Folio, ValueList<Point2> Points, string? WireType, string? Number, bool NumberLocked, string Color, string Layer, int ZOrder);

/// <summary>Lien vers un symbole placé ; <see cref="Pin"/> vide = toutes les broches.</summary>
public sealed record ExLink(string Placement, string Pin);

public sealed record ExStrip(string Id, string Tag, TerminalStripKind Kind, string Location, string Description, string FirstNumber, ConnectorGender Gender, string? Mate, ValueMap Attributes);

public sealed record ExLevel(string Name, string Bridge, string Jumper, ExLink? Link);

public sealed record ExTerminal(string Id, string Strip, string Number, bool NumberLocked, int Order, TerminalKind Kind, ValueList<ExLevel> Levels, bool Reserved, string? ArticleRef, ValueMap Attributes);

public sealed record ExCable(string Id, string Tag, string Reference, string Type, int CoreCount, double CrossSection, bool HasProtectiveCore, double Length, string? From, string? To, ValueMap Attributes);

public sealed record ExCore(string Id, string Cable, int Index, string Color, string Marking, double CrossSection, string? Wire, ExLink? From, ExLink? To);

public sealed record ExPlc(string Id, string Tag, string Family, string Manufacturer, PlcAddressFormat Addressing, int InputStart, int OutputStart, ValueMap Attributes);

public sealed record ExModule(string Id, string Plc, int Rack, int Slot, string Tag, string TemplateKey, string Designation, ValueList<IoBlock> Blocks, int? InputStart, int? OutputStart);

public sealed record ExIoPoint(string Id, string Module, IoType Type, int Channel, string Address, bool AddressLocked, string Signal, string Comment, ExLink? Link);

/// <summary>Connexion déclarée entre deux broches : contrôlée contre la géométrie, jamais créée par elle-même.</summary>
public sealed record ExConnection(string Id, string From, string FromPin, string To, string ToPin);

/// <summary>Projet neutre d'échange : listes plates, références par identifiant source.</summary>
public sealed record ExchangeProject(ExInfo Info, ValueList<ExFolio> Folios, ValueList<ExComponent> Components, ValueList<ExPlacement> Placements,
    ValueList<ExWire> Wires, ValueList<ExStrip> Strips, ValueList<ExTerminal> Terminals, ValueList<ExCable> Cables, ValueList<ExCore> Cores,
    ValueList<ExPlc> Plcs, ValueList<ExModule> Modules, ValueList<ExIoPoint> IoPoints, ValueList<ExConnection> Connections)
{
    /// <summary>Projet sans autre contenu que ses informations.</summary>
    public static ExchangeProject Create(ExInfo info) =>
        new(info, default, default, default, default, default, default, default, default, default, default, default, default);

    /// <summary>Nombre d'éléments source (informations comprises).</summary>
    public int ItemCount => 1 + Folios.Count + Components.Count + Placements.Count + Wires.Count + Strips.Count + Terminals.Count + Cables.Count + Cores.Count
        + Plcs.Count + Modules.Count + IoPoints.Count + Connections.Count;
}
