using System.Globalization;
using System.Text;
using System.Xml;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Infrastructure.Import.Adapters;

/// <summary>
/// XML d'échange <c>lammecad-exchange</c> version 1 (docs/formats/lammecad-exchange-1.md). Entrée NON FIABLE : lecture en flux, DTD interdite, aucun résolveur,
/// UTF-8 strict, taille, profondeur, nombre, textes et attributs bornés, aucune désérialisation par réflexion. Défaut = refus intégral.
/// Nœud inconnu : compté « non reconnu », sous-arbre sauté dans les mêmes bornes.
/// </summary>
public sealed class XmlDataAdapter : IProjectAdapter
{
    public const string RootName = "lammecad-exchange", NamespaceUri = "urn:lammecad:exchange:1", Version = "1", FormatName = "LammeCAD XML";
    public const int MaxFileBytes = 50 * 1024 * 1024, MaxDepth = 16, MaxElements = ExchangeLimits.MaxItems, MaxValue = ExchangeLimits.MaxText, MaxAttributes = 64, MaxExtras = 100_000;

    public string Id => "xml";
    public ValueList<string> Extensions => ValueList.Of(".xml");
    public long MaxBytes => MaxFileBytes;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).Equals(".xml", StringComparison.OrdinalIgnoreCase)
        ? new ProbeResult(ProbeStatus.Supported, FormatName, Version, "exchange.probe.xml", default) : ProbeResult.Unknown;

    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            using var fs = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var r = Plan(fs, options.Symbols, options.Seed, source.FileName, cancel);
            return r.IsOk ? Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForNewProject(r.Value!.Report, r.Value.Entities)) : Result<AdapterPreview, ConversionReport>.Fail(r.Error!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, FormatName, Version, source.FileName, ex.Message));
        }
    }

    /// <summary>Lecture, planification et validation de document d'un flux ; refus = rapport, jamais d'exception hors annulation et erreur d'E/S.</summary>
    internal static Result<ExchangePlan, ConversionReport> Plan(Stream xml, ISymbolCatalog symbols, Guid seed, string name, CancellationToken cancel)
    {
        Result<ExchangePlan, ConversionReport> Refuse(string m) => Result<ExchangePlan, ConversionReport>.Fail(ConversionReport.Refused("xml", FormatName, Version, name, m));
        try
        {
            if (xml.Length > MaxFileBytes) return Refuse($"fichier de plus de {MaxFileBytes / (1024 * 1024)} Mio : refusé");
            var reader = new Reader(xml, cancel);
            var project = reader.Read();
            cancel.ThrowIfCancellationRequested();
            var plan = ExchangePlanner.Plan(project, symbols, seed, cancel);
            if (!plan.IsOk) return Result<ExchangePlan, ConversionReport>.Fail(plan.Error!.With("xml", FormatName, Version, reader.Extras));
            ProjectDocument.ValidateWhole(plan.Value!.Entities);
            return Result<ExchangePlan, ConversionReport>.Ok(plan.Value with { Report = plan.Value.Report.With("xml", FormatName, Version, reader.Extras) });
        }
        catch (XmlException ex) { return Refuse("XML refusé : " + ex.Message); }
        catch (DecoderFallbackException) { return Refuse("le fichier n'est pas en UTF-8"); }
        catch (InvalidDataException ex) { return Refuse(ex.Message); }
    }

    // ---------- lecture ----------

    /// <summary>Élément de premier niveau : attributs et enfants connus (un seul niveau), déjà bornés.</summary>
    private sealed class Node
    {
        private readonly List<(string Name, string Value)> _attributes;   // au plus MaxAttributes : parcours linéaire, mémoire minimale
        private List<Node>? _children;
        private ulong _used;

        public Node(string name, int line, List<(string Name, string Value)> attributes) { Name = name; Line = line; _attributes = attributes; }

        public string Name { get; }
        public int Line { get; }
        public IReadOnlyList<Node> Children => _children ?? (IReadOnlyList<Node>)Array.Empty<Node>();

        public void AddChild(Node child) => (_children ??= new()).Add(child);

        public IEnumerable<string> Unused => _attributes.Where((_, i) => (_used & (1UL << i)) == 0).Select(a => a.Name);

        public string? Opt(string name)
        {
            for (int i = 0; i < _attributes.Count; i++)
                if (_attributes[i].Name == name)
                {
                    _used |= 1UL << i;
                    return _attributes[i].Value;
                }
            return null;
        }

        public string Str(string name, string fallback = "") => Opt(name) ?? fallback;

        public string Req(string name) => Opt(name) ?? throw Bad($"attribut « {name} » absent");

        public int Int(string name, int fallback) => OptInt(name) ?? fallback;

        public int? OptInt(string name) => Opt(name) is not { } s ? null
            : int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : throw Bad($"« {name} » n'est pas un entier");

        public double Dbl(string name, double? fallback = null)
        {
            var s = fallback == null ? Req(name) : Opt(name);
            if (s == null) return fallback!.Value;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : throw Bad($"« {name} » n'est pas un nombre fini");
        }

        public bool Bool(string name) => Opt(name) switch
        {
            null or "false" or "0" => false,
            "true" or "1" => true,
            _ => throw Bad($"« {name} » n'est pas un booléen"),
        };

        /// <summary>Nom exact d'un membre de l'énumération (jamais un nombre).</summary>
        public T Enum<T>(string name, T fallback) where T : struct, Enum =>
            Opt(name) is not { } s ? fallback : System.Enum.GetNames<T>().Contains(s, StringComparer.Ordinal) ? System.Enum.Parse<T>(s) : throw Bad($"« {name} » : valeur inconnue");

        public ExLink? Link(string placement, string pin)
        {
            var p = Opt(placement);
            var i = Opt(pin);
            return p != null ? new ExLink(p, i ?? "") : i == null ? null : throw Bad($"« {pin} » sans « {placement} »");
        }

        public ValueMap Map()
        {
            if (!Children.Any(c => c.Name == "attr")) return ValueMap.Empty;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in Children.Where(c => c.Name == "attr"))
                if (!map.TryAdd(c.Req("name"), c.Req("value"))) throw c.Bad("attribut en double");
            return new ValueMap(map);
        }

        public InvalidDataException Bad(string message) => new($"ligne {Line}, <{Name}> : {message}");
    }

    private sealed class Reader
    {
        // enfants admis par élément de premier niveau
        private static readonly Dictionary<string, string[]> Known = new(StringComparer.Ordinal)
        {
            ["info"] = new[] { "attr" }, ["folio"] = new[] { "attr" }, ["component"] = new[] { "attr" }, ["placement"] = new[] { "attr" }, ["wire"] = new[] { "point" },
            ["strip"] = new[] { "attr" }, ["terminal"] = new[] { "level", "attr" }, ["cable"] = new[] { "attr" }, ["core"] = Array.Empty<string>(), ["plc"] = new[] { "attr" },
            ["module"] = new[] { "block" }, ["io"] = Array.Empty<string>(), ["connection"] = Array.Empty<string>(), ["potential"] = Array.Empty<string>(),
        };

        private readonly XmlReader _r;
        private readonly CancellationToken _cancel;
        private int _elements, _other;

        private readonly List<ExFolio> _folios = new();
        private readonly List<ExComponent> _components = new();
        private readonly List<ExPlacement> _placements = new();
        private readonly List<ExWire> _wires = new();
        private readonly List<ExStrip> _strips = new();
        private readonly List<ExTerminal> _terminals = new();
        private readonly List<ExCable> _cables = new();
        private readonly List<ExCore> _cores = new();
        private readonly List<ExPlc> _plcs = new();
        private readonly List<ExModule> _modules = new();
        private readonly List<ExIoPoint> _io = new();
        private readonly List<ExConnection> _connections = new();
        private ExInfo? _info;

        public Reader(Stream xml, CancellationToken cancel)
        {
            _cancel = cancel;
            Span<byte> bom = stackalloc byte[3];
            int n = xml.Read(bom);
            xml.Position = n == 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF ? 3 : 0;
            var text = new StreamReader(new GuardedStream(xml), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: false, 64 * 1024, leaveOpen: true);
            _r = XmlReader.Create(text, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 1024, MaxCharactersInDocument = MaxFileBytes,
                IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true, CheckCharacters = true, ConformanceLevel = ConformanceLevel.Document, Async = false,
            });
        }

        /// <summary>Éléments source hors modèle : nœuds non reconnus, potentiels fournis (ignorés).</summary>
        public List<ConversionItem> Extras { get; } = new();

        private int Line => (_r as IXmlLineInfo)?.LineNumber ?? 0;

        public ExchangeProject Read()
        {
            bool root = false;
            while (Next())
            {
                switch (_r.NodeType)
                {
                    case XmlNodeType.XmlDeclaration:
                        if (_r.GetAttribute("encoding") is { } enc && !enc.Equals("utf-8", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"encodage déclaré « {Cut(enc)} » : seul UTF-8 est admis");
                        break;
                    case XmlNodeType.Element when !root:
                        root = true;
                        Root();
                        break;
                    case XmlNodeType.Element:
                        Item();
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA:
                        Extra("text", RootName, "texte hors d'un attribut");
                        break;
                }
            }
            return new ExchangeProject(_info ?? throw new InvalidDataException("élément <info> absent"), _folios.ToValueList(), _components.ToValueList(), _placements.ToValueList(),
                _wires.ToValueList(), _strips.ToValueList(), _terminals.ToValueList(), _cables.ToValueList(), _cores.ToValueList(), _plcs.ToValueList(), _modules.ToValueList(),
                _io.ToValueList(), _connections.ToValueList());
        }

        /// <summary>Nœud suivant, toutes bornes contrôlées (y compris dans un sous-arbre sauté).</summary>
        private bool Next()
        {
            if (!_r.Read()) return false;
            if (_r.Depth > MaxDepth) throw new InvalidDataException($"profondeur de plus de {MaxDepth} niveaux");
            if (_r.NodeType == XmlNodeType.Element)
            {
                if (++_elements > MaxElements) throw new InvalidDataException($"plus de {MaxElements} éléments");
                if ((_elements & 0x3FF) == 0) _cancel.ThrowIfCancellationRequested();
                if (_r.AttributeCount > MaxAttributes) throw new InvalidDataException($"plus de {MaxAttributes} attributs sur un élément");
                for (int i = 0; i < _r.AttributeCount; i++)
                    if (_r.GetAttribute(i).Length > MaxValue) throw new InvalidDataException($"ligne {Line} : attribut de plus de {MaxValue} caractères");
            }
            else if (_r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && _r.Value.Length > MaxValue) throw new InvalidDataException($"ligne {Line} : texte de plus de {MaxValue} caractères");
            return true;
        }

        private void Root()
        {
            if (_r.LocalName != RootName || _r.NamespaceURI != NamespaceUri) throw new InvalidDataException($"racine <{Cut(_r.LocalName)}> inconnue : <{RootName} xmlns=\"{NamespaceUri}\"> attendue");
            var node = new Node(RootName, Line, Attributes(RootName));
            if (node.Opt("version") is var v && v != Version) throw new InvalidDataException($"version « {Cut(v ?? "")} » non prise en charge (seule la version {Version} est lue)");
            foreach (var a in node.Unused) Extra("attribute", RootName + "@" + Cut(a), "attribut inconnu ignoré");
        }

        private void Item()
        {
            if (_r.NamespaceURI != NamespaceUri || !Known.TryGetValue(_r.LocalName, out var children)) { Skip(); return; }
            var node = new Node(_r.LocalName, Line, Attributes(_r.LocalName));
            Body(node, children);
            Add(node);
            foreach (var n in node.Children.Prepend(node))
                foreach (var a in n.Unused) Extra("attribute", n.Name + "@" + Cut(a), "attribut inconnu ignoré");
        }

        /// <summary>Contenu de l'élément courant : enfants admis lus, tout le reste compté et sauté.</summary>
        private void Body(Node node, string[] children)
        {
            if (_r.IsEmptyElement) return;
            int depth = _r.Depth;
            while (Next() && !(_r.NodeType == XmlNodeType.EndElement && _r.Depth == depth))
            {
                if (_r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA) { Extra("text", node.Name, "texte hors d'un attribut"); continue; }
                if (_r.NodeType != XmlNodeType.Element) continue;
                if (_r.NamespaceURI != NamespaceUri || !children.Contains(_r.LocalName, StringComparer.Ordinal)) { Skip(); continue; }
                var child = new Node(_r.LocalName, Line, Attributes(_r.LocalName));
                Body(child, Array.Empty<string>());
                node.AddChild(child);
            }
        }

        private void Skip()
        {
            Extras.Add(new ConversionItem(ItemOutcome.Unrecognized, "element", Cut(_r.LocalName), "élément inconnu, contenu ignoré"));
            if (_r.IsEmptyElement) return;
            int depth = _r.Depth;
            while (Next() && !(_r.NodeType == XmlNodeType.EndElement && _r.Depth == depth)) { }
        }

        private void Extra(string kind, string id, string message)
        {
            if (++_other > MaxExtras) throw new InvalidDataException($"plus de {MaxExtras} nœuds non reconnus");
            Extras.Add(new ConversionItem(ItemOutcome.Unrecognized, kind, id, message));
        }

        private List<(string Name, string Value)> Attributes(string element)
        {
            var map = new List<(string Name, string Value)>(_r.AttributeCount);
            if (!_r.MoveToFirstAttribute()) return map;
            do
            {
                if (_r.NamespaceURI == "http://www.w3.org/2000/xmlns/") continue;
                if (_r.NamespaceURI.Length > 0) Extra("attribute", element + "@" + Cut(_r.Name), "attribut d'un autre espace de noms ignoré");
                else map.Add((_r.LocalName, _r.Value));
            }
            while (_r.MoveToNextAttribute());
            _r.MoveToElement();
            return map;
        }

        private static string Cut(string s) => s.Length > ExchangeLimits.MaxId ? s[..ExchangeLimits.MaxId] + "…" : s;

        // ---------- conversion (explicite, champ par champ) ----------

        private void Add(Node n)
        {
            switch (n.Name)
            {
                case "info":
                    if (_info != null) throw n.Bad("élément en double");
                    _info = new ExInfo(n.Str("name"), n.Str("client"), n.Str("job"), n.Str("standard", "IEC"), n.Str("language", "fr"), n.Map());
                    break;
                case "folio":
                    if (_folios.Count >= ExchangeLimits.MaxFolios) throw new InvalidDataException($"plus de {ExchangeLimits.MaxFolios} folios");
                    _folios.Add(new ExFolio(n.Req("id"), n.Str("name"), n.Int("number", 1), n.Str("title"), n.Enum("kind", FolioKind.Multiwire), n.Dbl("width", 420), n.Dbl("height", 297),
                        n.Str("revision"), n.Dbl("gridSpacing", 5), n.Int("columns", 20), n.Int("rows", 8), n.Map()));
                    break;
                case "component":
                    _components.Add(new ExComponent(n.Req("id"), n.Str("tag"), n.Str("function"), n.Opt("article"), n.Map()));
                    break;
                case "placement":
                    _placements.Add(new ExPlacement(n.Req("id"), n.Req("folio"), n.Req("symbol"), new Point2(n.Dbl("x"), n.Dbl("y")), (Rotation90)n.Int("rotation", 0), n.Bool("mirror"),
                        n.Str("tag"), n.Opt("component"), n.Str("layer", "0"), n.Int("z", 0), n.Map()));
                    break;
                case "wire":
                    _wires.Add(new ExWire(n.Req("id"), n.Req("folio"), n.Children.Select(p => new Point2(p.Dbl("x"), p.Dbl("y"))).ToValueList(), n.Opt("type"), n.Opt("number"),
                        n.Bool("numberLocked"), n.Str("color"), n.Str("layer", "0"), n.Int("z", 0)));
                    break;
                case "strip":
                    _strips.Add(new ExStrip(n.Req("id"), n.Str("tag"), n.Enum("kind", TerminalStripKind.TerminalBlock), n.Str("location"), n.Str("description"), n.Str("firstNumber", "1"),
                        n.Enum("gender", ConnectorGender.None), n.Opt("mate"), n.Map()));
                    break;
                case "terminal":
                    var levels = n.Children.Where(c => c.Name == "level").Select(l => new ExLevel(l.Str("name"), l.Str("bridge"), l.Str("jumper"), l.Link("placement", "pin"))).ToList();
                    if (levels.Count == 0) levels.Add(new ExLevel("", "", "", null));
                    _terminals.Add(new ExTerminal(n.Req("id"), n.Req("strip"), n.Str("number"), n.Bool("numberLocked"), n.Int("order", 0), n.Enum("kind", TerminalKind.Feedthrough),
                        levels.ToValueList(), n.Bool("reserved"), n.Opt("article"), n.Map()));
                    break;
                case "cable":
                    _cables.Add(new ExCable(n.Req("id"), n.Str("tag"), n.Str("reference"), n.Str("type"), n.Int("coreCount", 1), n.Dbl("crossSection", 1.5), n.Bool("protective"),
                        n.Dbl("length", 0), n.Opt("from"), n.Opt("to"), n.Map()));
                    break;
                case "core":
                    _cores.Add(new ExCore(n.Req("id"), n.Req("cable"), n.Int("index", 1), n.Str("color"), n.Str("marking"), n.Dbl("crossSection", 0), n.Opt("wire"),
                        n.Link("from", "fromPin"), n.Link("to", "toPin")));
                    break;
                case "plc":
                    var d = PlcAddressFormat.Iec61131;
                    _plcs.Add(new ExPlc(n.Req("id"), n.Str("tag"), n.Str("family"), n.Str("manufacturer"), new PlcAddressFormat(n.Str("di", d.DigitalInput), n.Str("do", d.DigitalOutput),
                        n.Str("ai", d.AnalogInput), n.Str("ao", d.AnalogOutput), n.Int("bitsPerByte", d.BitsPerByte), n.Int("analogBytes", d.AnalogBytes)),
                        n.Int("inputStart", 0), n.Int("outputStart", 0), n.Map()));
                    break;
                case "module":
                    _modules.Add(new ExModule(n.Req("id"), n.Req("plc"), n.Int("rack", 0), n.Int("slot", 0), n.Str("tag"), n.Str("template"), n.Str("designation"),
                        n.Children.Select(b => new IoBlock(b.Enum("type", IoType.DI), b.Int("count", 0))).ToValueList(), n.OptInt("inputStart"), n.OptInt("outputStart")));
                    break;
                case "io":
                    _io.Add(new ExIoPoint(n.Req("id"), n.Req("module"), n.Enum("type", IoType.DI), n.Int("channel", 0), n.Str("address"), n.Bool("addressLocked"), n.Str("signal"),
                        n.Str("comment"), n.Link("placement", "pin")));
                    break;
                case "connection":
                    _connections.Add(new ExConnection(n.Req("id"), n.Req("from"), n.Req("fromPin"), n.Req("to"), n.Req("toPin")));
                    break;
                case "potential":
                    var name = n.Opt("name");
                    Extras.Add(new ConversionItem(ItemOutcome.Converted, "potential", Cut(n.Opt("id") ?? name ?? ""), "potentiel ignoré : recalculé d'après la géométrie"));
                    break;
            }
        }
    }

    /// <summary>
    /// Borne la distance entre deux « &lt; » et la longueur d'un bloc CDATA AVANT l'analyse : l'analyseur XML matérialise d'un coup une balise, un texte ou un CDATA,
    /// un seul nœud de 50 Mio coûterait plusieurs centaines de Mio.
    /// </summary>
    private sealed class GuardedStream : Stream
    {
        private const int MaxRun = 256 * 1024, MaxCData = 4 * MaxValue;
        private static readonly byte[] CDataStart = Encoding.ASCII.GetBytes("<![CDATA[");
        private readonly Stream _s;
        private int _run, _match, _cdata = -1, _close;

        public GuardedStream(Stream s) => _s = s;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int n = _s.Read(buffer);
            foreach (var b in buffer[..n])
            {
                _run = b == '<' ? 0 : _run + 1;
                if (_run > MaxRun) throw new InvalidDataException($"balise, texte ou commentaire de plus de {MaxRun / 1024} Kio : refusé");
                if (_cdata >= 0)
                {
                    if (++_cdata > MaxCData) throw new InvalidDataException("bloc CDATA trop long : refusé");
                    if (b == '>' && _close >= 2) _cdata = -1;
                    _close = b == ']' ? _close + 1 : 0;
                    continue;
                }
                _match = b == CDataStart[_match] ? _match + 1 : b == '<' ? 1 : 0;
                if (_match == CDataStart.Length) (_match, _cdata, _close) = (0, 0, 0);
            }
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
