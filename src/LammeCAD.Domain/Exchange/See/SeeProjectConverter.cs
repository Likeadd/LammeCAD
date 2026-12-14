using LammeCAD.Domain.Projects;
using System.Globalization;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Exchange.See;

/// <summary>
/// Projet SEE de l'utilisateur → entités d'un nouveau projet LammeCAD (ADR-0022). Pur et déterministe. Le modèle neutre et <see cref="ExchangePlanner"/> font
/// les contrôles ; chaque potentiel d'origine est ensuite comparé à celui que LammeCAD calcule, et tout écart est listé. Rien n'est deviné en silence.
/// </summary>
public static partial class SeeProjectConverter
{
    public const string AdapterId = "seexpprj", Format = "SEE Electrical Expert";

    public static Result<ExchangePlan, ConversionReport> Convert(SeeProjectData data, ISymbolCatalog symbols, Guid seed, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(symbols);
        CheckIds(data);
        return new Builder(data, symbols, seed, cancel).Run();
    }

    /// <summary>Identifiants en double dans une base altérée : <see cref="InvalidDataException"/> (refus net, comme un fichier endommagé).</summary>
    private static void CheckIds(SeeProjectData d)
    {
        void One<T>(string table, IEnumerable<T> rows, Func<T, long> id)
        {
            if (rows.GroupBy(id).FirstOrDefault(g => g.Count() > 1) is { } dup)
                throw new InvalidDataException($"données incohérentes : identifiant {dup.Key} en double ({table})");
        }
        One("folios", d.Sheets, s => s.Id);
        One("potentiels", d.Nets, n => n.Id);
        One("symboles", d.Symbols, s => s.Id);
        One("broches", d.Pins, p => p.Id);
        One("segments", d.Segments, s => s.Id);
        One("renvois", d.References, r => r.Id);
        One("borniers", d.Strips, s => s.Id);
        One("bornes", d.Terminals, t => t.Id);
        One("câbles", d.Cables, c => c.Id);
        One("âmes", d.Cores, k => k.Id);
    }

    [GeneratedRegex(@"(?<![A-Za-z])(FO|OM[1-5]|OS[12])(?![A-Za-z])|fibre|fiber", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 100)]
    private static partial Regex FiberRx();

    [GeneratedRegex(@"^\s*(\d{1,6})\s*:\s*(\d{1,6})\s*:\s*(\d{1,6})\s*:\s*(\d{1,6})\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PositionRx();

    private sealed class Catalog(ISymbolCatalog inner) : ISymbolCatalog
    {
        public readonly Dictionary<string, SymbolDefinition> Drawn = new(StringComparer.Ordinal);
        public SymbolDefinition? Find(string key) => Drawn.GetValueOrDefault(key) ?? inner.Find(key);
        public IEnumerable<SymbolDefinition> All => inner.All.Concat(Drawn.Values);
    }

    private sealed class Builder
    {
        /// <summary>Plus grande cote d'un symbole tracé ; au-delà il est découpé (limite du document : 60 mm).</summary>
        private const double MaxSide = 50;
        /// <summary>Nombre maximal de parties d'un grand équipement (au-delà : encombrement aberrant).</summary>
        private const int MaxParts = 64;
        private const double Height = 297, Width = 420, Bottom = 22;
        private static readonly string[] CommentKeys = { "COMMENT1", "COMMENT2", "NOTE" };

        private readonly SeeProjectData _d;
        private readonly Catalog _catalog;
        private readonly EntityId _seed;
        private readonly CancellationToken _cancel;
        private readonly Dictionary<long, SeeSheet> _sheets;
        private readonly Dictionary<long, SeeNet> _nets;
        private readonly Dictionary<long, SeeSymbol> _symbolsById;
        private readonly Dictionary<long, List<SeePin>> _pinsOf;
        private readonly Dictionary<long, List<SeeArticle>> _articlesOf;
        private readonly Dictionary<long, SeeTerminal> _terminalOf = new();
        private readonly ILookup<long, SeeSymbol> _headers;
        private readonly Dictionary<long, SeeSymbol?> _cardOf = new();
        private readonly Dictionary<long, SeeStrip> _stripsById;
        private readonly HashSet<long> _marks;
        private readonly Dictionary<long, (bool In, string Label)> _flags = new();

        /// <summary>Broche d'origine → symbole placé et broche LammeCAD.</summary>
        private readonly Dictionary<long, (string Placement, string Pin, Point2 At)> _placed = new();
        private readonly Dictionary<long, string> _placementOf = new(), _wireOf = new();
        private readonly Dictionary<string, string> _wireClass = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ValueList<Point2>> _wirePoints = new(StringComparer.Ordinal);
        private readonly HashSet<(string Folio, Point2 At)> _pinPoints = new();
        private readonly Dictionary<long, double> _down = new();
        private readonly HashSet<long> _fiberNets;

        private readonly List<ExFolio> _folios = new();
        private readonly List<ExComponent> _components = new();
        private readonly Dictionary<string, int> _componentOf = new(StringComparer.Ordinal);
        private readonly List<ExPlacement> _placements = new();
        private readonly List<ExWire> _wires = new();
        private readonly List<ExStrip> _strips = new();
        private readonly List<ExTerminal> _terminals = new();
        private readonly List<ExCable> _cables = new();
        private readonly List<ExCore> _cores = new();
        private readonly List<ExPlc> _plcs = new();
        private readonly List<ExModule> _modules = new();
        private readonly List<ExIoPoint> _io = new();
        private readonly List<Entity> _extras = new();
        private readonly Dictionary<string, ValueMap> _glossary = new(StringComparer.Ordinal);
        private readonly List<ConversionItem> _items = new();
        private readonly List<LostRelation> _lost = new();

        public Builder(SeeProjectData d, ISymbolCatalog symbols, Guid seed, CancellationToken cancel)
        {
            _d = d; _catalog = new Catalog(symbols); _seed = new EntityId(seed); _cancel = cancel;
            _sheets = d.Sheets.Where(s => s.Type is SeeSheet.Drawing or SeeSheet.Layout).ToDictionary(s => s.Id);
            _nets = d.Nets.ToDictionary(n => n.Id);
            _symbolsById = d.Symbols.ToDictionary(s => s.Id);
            _stripsById = d.Strips.ToDictionary(s => s.Id);
            _pinsOf = d.Pins.GroupBy(p => p.SymbolId).ToDictionary(g => g.Key, g => g.OrderBy(p => p.Id).ToList());
            _articlesOf = d.Articles.GroupBy(a => a.SymbolId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var t in d.Terminals.Where(IsReal)) if (t.SymbolId is { } s) _terminalOf.TryAdd(s, t);
            _headers = d.Symbols.Where(s => s.Function == SeeSymbol.CardHeader).OrderBy(s => s.Id).ToLookup(s => s.SheetId);
            _marks = d.Cores.Where(c => c.MarkId != null).Select(c => c.MarkId!.Value).ToHashSet();
            _fiberNets = FiberNets();
        }

        public Result<ExchangePlan, ConversionReport> Run()
        {
            Folios();
            Center();
            References();
            foreach (var s in _d.Symbols.OrderBy(s => s.Id))
            {
                _cancel.ThrowIfCancellationRequested();
                if (!_sheets.TryGetValue(s.SheetId, out var sheet)) continue;
                if (s.Angle % 90 != 0) Add(ItemOutcome.Converted, "symbol-angle", Id(s), $"{Name(s)} : angle de {N(s.Angle)}° non multiple de 90°, dessiné à 0°, à vérifier");
                Symbol(s, sheet);
            }
            Wires();
            Strips();
            Cables();
            Plcs();
            Notes();
            _cancel.ThrowIfCancellationRequested();

            var name = One(_d.Name);
            var (client, job, settings) = TitleBlock();
            settings = Voltages(settings);
            var language = ProjectKeys.Languages.Contains(_d.Language) ? _d.Language : "fr";
            var project = new ExchangeProject(new ExInfo(name.Length == 0 ? "Projet importé" : name, client, job, "IEC", language, settings), _folios.ToValueList(), _components.ToValueList(),
                _placements.ToValueList(), _wires.ToValueList(), _strips.ToValueList(), _terminals.ToValueList(), _cables.ToValueList(), _cores.ToValueList(), _plcs.ToValueList(),
                _modules.ToValueList(), _io.ToValueList(), Connections().ToValueList());
            var plan = ExchangePlanner.Plan(project, _catalog, _seed.Value, _cancel);
            if (!plan.IsOk) return Result<ExchangePlan, ConversionReport>.Fail(plan.Error!.With(AdapterId, Format, _d.Version, _items));

            var classes = _wireClass.ToDictionary(kv => Id(kv.Key), kv => kv.Value);
            var revisions = Revisions();
            var used = plan.Value!.Entities.OfType<SymbolInstance>().Select(s => s.SymbolKey).ToHashSet(StringComparer.Ordinal);
            var entities = plan.Value.Entities.Select(e => e switch
                {
                    Wire w when classes.TryGetValue(w.Id, out var c) => w with { Class = c },
                    ProjectInfo i => i with { Revisions = revisions },
                    _ => e,
                })
                .Concat(_catalog.Drawn.Values.Where(x => used.Contains(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal)
                    .Select(x => (Entity)new EmbeddedSymbol { Id = DerivedId.Of(_seed, "symbol/" + x.Key), Definition = x }))
                .Concat(_extras).ToValueList();
            Merged(entities);
            var report = plan.Value.Report.With(AdapterId, Format, _d.Version, _items);
            return Result<ExchangePlan, ConversionReport>.Ok(new ExchangePlan(entities, report with { Lost = report.Lost.Concat(_lost).ToValueList() }));
        }

        // ---------- folios ----------

        /// <summary>Signataires et dates du folio ; l'émetteur SEE est lu comme approbateur (correspondance À VALIDER, signalée).</summary>
        private ValueMap Signatures(SeeSheet s, string id)
        {
            var m = ValueMap.Empty;
            void Set(string key, string value) { if (Line(value) is { Length: > 0 } v) m = m.With(key, Cut(v, FolioSignatures.MaxLength)); }
            Set(FolioSignatures.DrawnBy, s.DrawnBy);
            Set(FolioSignatures.DrawnDate, s.DrawnDate);
            Set(FolioSignatures.CheckedBy, s.CheckedBy);
            Set(FolioSignatures.CheckedDate, s.CheckedDate);
            Set(FolioSignatures.ApprovedBy, s.ApprovedBy);
            Set(FolioSignatures.ApprovedDate, s.ApprovedDate);
            if (m.ContainsKey(FolioSignatures.ApprovedBy)) Add(ItemOutcome.Converted, "signatures", id, $"folio {One(s.Number)} : émetteur SEE « {Line(s.ApprovedBy)} » repris comme approbateur, à vérifier");
            return m;
        }

        private void Folios()
        {
            var main = _d.Sheets.Where(s => s.Type is SeeSheet.Drawing or SeeSheet.Layout).GroupBy(s => s.Group).OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).FirstOrDefault() ?? "";
            var taken = new HashSet<int>();
            foreach (var s in _d.Sheets.OrderBy(s => s.Group == main ? 0 : 1).ThenBy(s => s.Group, StringComparer.Ordinal).ThenBy(s => s.Order).ThenBy(s => s.Id))
            {
                var id = FolioId(s);
                var title = Line(s.Title);
                var what = $"folio {One(s.Number)} « {title} »";
                if (s.Type == SeeSheet.Internal) { Add(ItemOutcome.Missing, "folio", id, $"page interne de SEE {One(s.Number)} : non reprise"); continue; }
                if (s.Type == SeeSheet.Layout)
                {
                    int placed = _d.Symbols.Count(x => x.SheetId == s.Id);
                    if (placed == 0 && _d.Rails == 0) Add(ItemOutcome.Converted, "layout", id, what + " : folio d'implantation repris avec ses textes, traits et images (aucun appareil ni rail implanté dans SEE)");
                    else Add(ItemOutcome.Missing, "layout", id, what + $" : {placed} appareil(s) implanté(s), {_d.Rails} rail(s) dans le projet ; appareils repris comme symboles du folio, "
                        + "armoire, rails et implantation à refaire dans LammeCAD (structure de SEE non relevée faute de projet d'exemple)");
                }
                if (!_sheets.ContainsKey(s.Id)) { Add(ItemOutcome.Missing, "folio", id, what + " : liste générée par SEE, à régénérer dans LammeCAD"); continue; }
                bool own = int.TryParse(s.Number.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 99_999 && s.Group == main && taken.Add(n);
                if (!own)
                {
                    n = taken.Count == 0 ? 1 : taken.Max() + 1;
                    taken.Add(n);
                    Add(ItemOutcome.Converted, "folio-number", id, $"{what} : numéro d'ordre {n}");
                }
                var props = Signatures(s, id);
                if (s.Group != main && One(s.Group.Trim('\\', ' ')) is { Length: > 0 } section) props = props.With(FolioProps.Section, Cut(section, 64));
                if (!own && s.Group == main && One(s.Number) is { Length: > 0 and <= FolioNumbering.MaxLabel } label) props = props.With(FolioProps.Label, label);
                var kind = s.Type == SeeSheet.Layout ? FolioKind.Layout : _headers.Contains(s.Id) ? FolioKind.Plc
                    : title.Contains("page de garde", StringComparison.OrdinalIgnoreCase) ? FolioKind.Cover : FolioKind.Multiwire;
                _folios.Add(new ExFolio(id, title.Length == 0 ? "Folio " + N(n) : title, n, title, kind, Width, Height, One(s.Revision), 5, 20, 8, props));
            }
        }

        private Point2 At(SeeSheet s, double x, double y) => new(Math.Round(x * s.Step, 3), Math.Round(Height - Bottom - (y * s.Step) + _down.GetValueOrDefault(s.Id), 3));

        /// <summary>Descend un folio de quelques pas de grille quand son haut tombe dans le cadre de LammeCAD et que le bas a la place.</summary>
        private void Center()
        {
            const double top = 20, bottom = 252;
            var y = _d.Segments.SelectMany(g => new[] { (g.SheetId, Y: g.Y1), (g.SheetId, Y: g.Y2) })
                .Concat(_d.Texts.Select(t => (t.SheetId, t.Y))).Concat(_d.Graphics.Where(g => g.Type is 1 or 2).SelectMany(g => g.Values.Where((_, i) => i % 2 == 1).Select(v => (g.SheetId, Y: v))))
                .Where(v => _sheets.ContainsKey(v.SheetId)).Select(v => (v.SheetId, At(_sheets[v.SheetId], 0, v.Y).Y))
                .Concat(_d.Symbols.Where(s => _sheets.ContainsKey(s.SheetId)).SelectMany(s =>
                {
                    var (sheet, box) = (_sheets[s.SheetId], BoxOf(s, _sheets[s.SheetId].Step));
                    var origin = At(sheet, s.X, s.Y).Y;
                    return new[] { (s.SheetId, Y: origin + box.Y), (s.SheetId, Y: origin + box.Bottom) };
                }));
            foreach (var g in y.GroupBy(v => v.SheetId).ToList())
            {
                double need = Math.Ceiling((top - g.Min(v => v.Y)) / 5) * 5, room = Math.Floor((bottom - g.Max(v => v.Y)) / 5) * 5;
                if (Math.Min(need, room) is > 0 and <= 40 and var d) _down[g.Key] = d;
            }
        }

        // ---------- renvois ----------

        private void References()
        {
            var ends = _d.Symbols.Where(s => s.ReferenceId != null && _sheets.ContainsKey(s.SheetId)).GroupBy(s => s.ReferenceId!.Value);
            var tags = _d.References.ToDictionary(r => r.Id, r => One(r.Tag));
            // un même repère affiché sur deux potentiels distincts ne doit pas les réunir
            var shared = _nets.Values.Where(n => n.Label.Length > 0).GroupBy(n => n.Label, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var end in ends.OrderBy(e => e.Key))
            {
                var list = end.OrderBy(s => s.Id).ToList();
                var tag = tags.GetValueOrDefault(end.Key, "");
                if (tag.Length == 0 && list.Count == 1) continue;   // liaison vers l'extérieur du dossier : simple flèche
                var net = list.Select(NetOf).FirstOrDefault(n => n != null);
                var name = One(net?.Label ?? "");
                // plusieurs renvois d'un même potentiel gardent chacun leur repère : c'est le lien d'origine, pas le nom, qui fait foi
                var label = name.Length > 0 && !shared.Contains(net!.Label) ? name : (name.Length > 0 ? name + "-R" : "R") + (tag.Length > 0 ? tag : N(end.Key));
                if (list.Count == 1) _lost.Add(new LostRelation("reference", Id(list[0]), $"{Name(list[0])}, renvoi {tag} : aucun correspondant dans le projet SEE"));
                var inputs = list.Select(s => s.Function == SeeSymbol.In).ToArray();
                bool hasOut = list.Any(s => s.Function == SeeSymbol.Out);
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Function is SeeSymbol.In or SeeSymbol.Out) continue;
                    inputs[i] = hasOut;
                    hasOut = true;
                }
                if (list.Count > 1 && inputs.Distinct().Count() == 1) inputs[^1] = !inputs[^1];
                for (int i = 0; i < list.Count; i++) _flags[list[i].Id] = (inputs[i], Cut(label, 64));
            }
        }

        private SeeNet? NetOf(SeeSymbol s) => Pins(s).Select(p => p.NetId).FirstOrDefault(n => n != null) is { } n ? _nets.GetValueOrDefault(n) : null;

        private IReadOnlyList<SeePin> Pins(SeeSymbol s) => _pinsOf.TryGetValue(s.Id, out var l) ? l : Array.Empty<SeePin>();

        // ---------- symboles ----------

        private void Symbol(SeeSymbol s, SeeSheet sheet)
        {
            var id = Id(s);
            if (_marks.Contains(s.Id)) { Add(ItemOutcome.Converted, "cable-mark", id, "repère de câble : repris comme âme et texte"); return; }
            var origin = At(sheet, s.X, s.Y);
            var box = BoxOf(s, sheet.Step);
            if (s.Function == SeeSymbol.LocationFrame)
            {
                Frame(id, sheet, box, origin, One(s.Location) is { Length: > 0 } l ? l : null);
                Add(ItemOutcome.Imported, "location", id, One(s.Location));
                return;
            }
            var pins = KeptPins(s).Select(p => new ShapePin(p.Id, One(p.Name), Minus(At(sheet, p.X, p.Y), origin))).ToList();
            if (pins.Any(p => !SeeSymbolShapes.OnGrid(p.At)))
            {
                Add(ItemOutcome.Missing, "placement", id, $"{Name(s)} : raccordements hors de la grille de 5 mm, non placé");
                return;
            }
            var attributes = ValueMap.Empty;
            var tag = Line(s.Tag);
            string? component = null;
            ShapeMatch? shape;
            if (s.Function is SeeSymbol.In or SeeSymbol.Out or SeeSymbol.Through && pins.Count == 1)
            {
                var direction = new Point2(box.X + (box.Width / 2), box.Y + (box.Height / 2));
                if (_flags.TryGetValue(s.Id, out var flag))
                {
                    var key = flag.In ? "iec.term.flag_in" : "iec.flag.offpage_out";
                    if (_catalog.Find(key) is not { } def) { Add(ItemOutcome.Missing, "placement", id, $"symbole « {key} » absent du catalogue : renvoi non placé"); return; }
                    shape = new ShapeMatch(def, Point2.Origin, Toward(direction), false, new Dictionary<long, string> { [pins[0].Source] = def.ConnectionPoints[0].Id });
                    attributes = attributes.With(PotentialEngine.LabelAttribute, flag.Label);
                }
                else shape = SeeSymbolShapes.Arrow(pins[0].Source, direction);
                tag = "";
            }
            else if (_terminalOf.TryGetValue(s.Id, out var terminal))
            {
                tag = One(_stripsById.GetValueOrDefault(terminal.StripId)?.Tag ?? "");
                shape = Fit(pins, "iec.terminal.single") ?? SeeSymbolShapes.Draw(SymbolRole.Terminal, "X", "Borne", box, pins);
            }
            else if (IsChannel(s))
            {
                shape = SeeSymbolShapes.Draw(IsInput(s) ? SymbolRole.PlcInput : SymbolRole.PlcOutput, "", IsInput(s) ? "Voie d'entrée" : "Voie de sortie", box, pins);
            }
            else
            {
                var (role, letter, candidates) = Nature(s);
                if (tag.Length > 0 && s.TagType == 0) component = Component(s, tag);
                else tag = "";
                if (box.Width > MaxSide || box.Height > MaxSide) { Large(s, sheet, box, origin, pins, tag, component); return; }
                shape = Fit(pins, candidates);
                if (shape == null)
                {
                    if (pins.Count == 0) role = SymbolRole.Generic;
                    shape = SeeSymbolShapes.Draw(role, letter, pins.Count <= 1 ? "Point de raccordement" : $"Équipement à {pins.Count} raccordements", box, pins);
                    if (pins.Count > 1) Add(ItemOutcome.Converted, "symbol", id, $"{Name(s)} : dessin simplifié, raccordements exacts ; remplaçable par un symbole de la bibliothèque");
                }
            }
            Place(id, s, sheet, origin, shape, tag, component, attributes);
            _placementOf[s.Id] = id;
        }

        private void Place(string id, SeeSymbol s, SeeSheet sheet, Point2 origin, ShapeMatch shape, string tag, string? component, ValueMap attributes)
        {
            if (shape.Definition.Key.StartsWith(SeeSymbolShapes.KeyPrefix, StringComparison.Ordinal)) _catalog.Drawn.TryAdd(shape.Definition.Key, shape.Definition);
            var at = new Point2(origin.X + shape.Offset.X, origin.Y + shape.Offset.Y);
            var folio = FolioId(sheet);
            _placements.Add(new ExPlacement(id, folio, shape.Definition.Key, at, shape.Rotation, shape.Mirror, tag, component, "0", 0, attributes));
            var t = new Transform2(at, shape.Rotation, shape.Mirror);
            foreach (var (source, pin) in shape.Pins)
            {
                var p = t.Apply(shape.Definition.ConnectionPoints.First(c => c.Id == pin).Position);
                p = new Point2(Math.Round(p.X, 3), Math.Round(p.Y, 3));
                _placed[source] = (id, pin, p);
                _pinPoints.Add((folio, p));
            }
        }

        /// <summary>Encombrement au-delà de la limite d'un symbole : découpé en parties contiguës, ou simple cadre si rien n'y est raccordé.</summary>
        private void Large(SeeSymbol s, SeeSheet sheet, Rect2 box, Point2 origin, List<ShapePin> pins, string tag, string? component)
        {
            var id = Id(s);
            if (!Pins(s).Any(p => p.NetId != null))
            {
                Frame(id, sheet, box, origin, null);
                if (tag.Length > 0) Note("tag/" + id, sheet, new Point2(origin.X + box.X + 1, origin.Y + box.Y + 4), tag, 2.5, 0);
                Add(ItemOutcome.Converted, "symbol", id, $"{Name(s)} : encombrement trop grand pour un symbole, repris comme cadre et texte");
                return;
            }
            double columnsD = Math.Ceiling(box.Width / MaxSide), rowsD = Math.Ceiling(box.Height / MaxSide);
            if (columnsD * rowsD > MaxParts)
            {
                // encombrement aberrant (base altérée) : cadre seul ; les broches raccordées non placées sont listées par Merged()
                Frame(id, sheet, box, origin, null);
                Add(ItemOutcome.Missing, "symbol", id, $"{Name(s)} : encombrement aberrant ({Math.Round(box.Width).ToString(CultureInfo.InvariantCulture)} × {Math.Round(box.Height).ToString(CultureInfo.InvariantCulture)} mm), repris comme cadre sans raccordement");
                return;
            }
            int columns = (int)columnsD, rows = (int)rowsD, count = 0;
            for (int row = 0; row < rows; row++)
                for (int col = 0; col < columns; col++)
                {
                    _cancel.ThrowIfCancellationRequested();
                    double x = box.X + (col * MaxSide), y = box.Y + (row * MaxSide);
                    var part = new Rect2(x, y, Math.Min(MaxSide, box.Right - x), Math.Min(MaxSide, box.Bottom - y));
                    var mine = pins.Where(p => (col == 0 || p.At.X >= x) && (col == columns - 1 || p.At.X < x + MaxSide) && (row == 0 || p.At.Y >= y) && (row == rows - 1 || p.At.Y < y + MaxSide)).ToList();
                    // partie intérieure sans raccordement : rien à tracer
                    if (mine.Count == 0 && col > 0 && col < columns - 1 && row > 0 && row < rows - 1) continue;
                    // point d'insertion ramené dans la partie, sur la grille
                    var shift = new Point2(Math.Round(x / 5) * 5, Math.Round(y / 5) * 5);
                    var shape = SeeSymbolShapes.Draw(SymbolRole.Generic, "", "Équipement (partie)", Moved(part), mine.Select(p => p with { At = Minus(p.At, shift) }).ToList(), Moved(box));
                    var attributes = count == 0 ? ValueMap.Empty : ValueMap.Empty.With(DrawPlacement.HideTagKey, "1");
                    Place(count == 0 ? id : $"{id}-{N(count + 1)}", s, sheet, new Point2(origin.X + shift.X, origin.Y + shift.Y), shape, tag, component, attributes);
                    count++;

                    Rect2 Moved(Rect2 r) => new(r.X - shift.X, r.Y - shift.Y, r.Width, r.Height);
                }
            _placementOf[s.Id] = id;
            Add(ItemOutcome.Converted, "symbol", id, $"{Name(s)} : dessin simplifié en {N(count)} parties, raccordements exacts");
        }

        /// <summary>Voies d'automate : raccordement extérieur seulement (ligne d'insertion), plus toute broche câblée. Autres symboles : toutes les broches.</summary>
        private IEnumerable<SeePin> KeptPins(SeeSymbol s)
        {
            IEnumerable<SeePin> all = Pins(s);
            if (IsChannel(s)) all = all.Where(p => p.NetId != null || Math.Abs(p.Y - s.Y) < 1e-6);
            return all.GroupBy(p => (p.X, p.Y)).Select(g => g.OrderBy(p => p.NetId == null ? 1 : 0).ThenBy(p => p.Name.Length == 0 ? 1 : 0).First());
        }

        private ShapeMatch? Fit(IReadOnlyList<ShapePin> pins, params string[] keys) =>
            SeeSymbolShapes.Fit(keys.Select(_catalog.Find).OfType<SymbolDefinition>(), pins);

        /// <summary>Nature d'un équipement d'après la classe de son matériel (donnée du projet).</summary>
        private (SymbolRole Role, string Letter, string[] Candidates) Nature(SeeSymbol s)
        {
            var c = _articlesOf.GetValueOrDefault(s.Id)?.Select(a => a.Class.ToUpperInvariant()).FirstOrDefault(x => x.Length > 0) ?? "";
            if (c.StartsWith("DISJ", StringComparison.Ordinal))
                return (SymbolRole.Protection, "Q", new[] { "iec.prot.breaker1pn", "iec.prot.breaker1p", "iec.prot.breaker2p", "iec.prot.breaker3p", "iec.prot.breaker4p" });
            if (c.StartsWith("INTER", StringComparison.Ordinal) || c.StartsWith("SECT", StringComparison.Ordinal))
                return (SymbolRole.Protection, "Q", new[] { "iec.prot.switch_disconnector1p", "iec.prot.switch_disconnector2p", "iec.prot.switch_disconnector3p", "iec.prot.switch_disconnector4p" });
            return c == "PC" ? (SymbolRole.Connector, "X", Array.Empty<string>())
                : c.StartsWith("ALIM", StringComparison.Ordinal) ? (SymbolRole.Source, "T", Array.Empty<string>())
                : (SymbolRole.Generic, "", Array.Empty<string>());
        }

        private string Component(SeeSymbol s, string tag)
        {
            if (!_componentOf.TryGetValue(tag, out var i))
            {
                _componentOf[tag] = i = _components.Count;
                var location = One(s.Location);
                _components.Add(new ExComponent("comp-" + N(s.Id), tag, "", null, location.Length == 0 ? ValueMap.Empty : ValueMap.Empty.With(TagEngine.LocationAttribute, location)));
            }
            var refs = (_components[i].ArticleRef ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            foreach (var a in _articlesOf.GetValueOrDefault(s.Id) ?? new())
            {
                var code = One(a.Code);
                if (code.Length == 0) continue;
                // « ; » et « * » séparent les entrées d'un champ de référence : une telle référence serait relue autrement
                if (code.Contains(';') || code.Contains('*')) { Add(ItemOutcome.Missing, "article", Id(s), $"{tag} : référence « {code} » non reprise (caractère « ; » ou « * »)"); continue; }
                var entry = a.Quantity > 1 ? $"{N(a.Quantity)}*{code}" : code;
                if (!refs.Contains(entry, StringComparer.Ordinal)) refs.Add(entry);
            }
            if (refs.Count > 0) _components[i] = _components[i] with { ArticleRef = string.Join("; ", refs) };
            return _components[i].Id;
        }

        /// <summary>
        /// Champs du cartouche de SEE → informations du projet. Correspondance relevée sur un projet de l'utilisateur (À VALIDER) : 01 désignation, 02 client,
        /// 03 affaire, 04 à 06 adresse du site, 09 société ; chaque reprise et chaque champ laissé de côté figurent au rapport.
        /// </summary>
        /// <summary>Tensions nommées des équipotentielles : rattachées au nom du potentiel ; sans nom ou en conflit : signalées.</summary>
        private ValueMap Voltages(ValueMap settings)
        {
            foreach (var n in _d.Nets.Where(n => Line(n.Voltage).Length > 0).OrderBy(n => n.Id))
            {
                var voltage = Line(n.Voltage);
                var id = "net-" + N(n.Id);
                var label = One(n.Label);
                if (label.Length == 0) { Add(ItemOutcome.Missing, "voltage", id, $"tension {voltage} sur une équipotentielle sans nom : à donner après avoir nommé le potentiel"); continue; }
                if (PotentialVoltages.Error(voltage).Length > 0) { Add(ItemOutcome.Missing, "voltage", id, $"{label} : tension « {Cut(voltage, 40)} » non valide, non reprise"); continue; }
                var key = PotentialVoltages.Prefix + label;
                if (settings.TryGetValue(key, out var known))
                {
                    if (known != voltage) Add(ItemOutcome.Converted, "voltage", id, $"{label} : tension {voltage} ignorée, {known} déjà retenue");
                    continue;
                }
                settings = settings.With(key, voltage);
                Add(ItemOutcome.Imported, "voltage", id, $"{label} : {voltage}");
            }
            return settings;
        }

        private (string Client, string Job, ValueMap Settings) TitleBlock()
        {
            string F(string k) => _d.Info.TryGetValue(k, out var v) ? Line(v) : "";
            var settings = ValueMap.Empty;
            var used = new List<string>();
            void Set(string key, string value, params string[] from)
            {
                if (value.Length == 0) return;
                settings = settings.With(key, Cut(value, 200));
                used.AddRange(from);
            }
            Set("project.description", F("01"), "01");
            Set("project.address", string.Join(", ", new[] { "04", "05", "06" }.Select(F).Where(v => v.Length > 0)), "04", "05", "06");
            Set("titleblock.company", F("09"), "09");
            var (client, job) = (Cut(F("02"), 200), Cut(F("03"), 200));
            if (client.Length > 0) used.Add("02");
            if (job.Length > 0) used.Add("03");
            foreach (var (k, v) in _d.Info.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (Line(v).Length > 0)
                    Add(used.Contains(k) ? ItemOutcome.Converted : ItemOutcome.Missing, "title-block", "info-" + Cut(k, 32), used.Contains(k)
                        ? $"champ de cartouche {k} « {Line(v)} » repris dans les informations du projet, à vérifier"
                        : $"champ de cartouche {k} « {Line(v)} » non repris : à saisir dans les informations du projet si besoin");
            return (client, job, settings);
        }

        private void Frame(string id, SeeSheet sheet, Rect2 box, Point2 origin, string? location) => _extras.Add(new GraphicShape
        {
            Id = DerivedId.Of(_seed, "rect/" + id), FolioId = Id(FolioId(sheet)), Kind = ShapeKind.Rect, Location = location,
            Points = ValueList.Of(new Point2(origin.X + box.X, origin.Y + box.Y), new Point2(origin.X + box.Right, origin.Y + box.Bottom)),
            Stroke = location == null ? new Stroke() : new Stroke(0.25, 0xFF000000, DashStyle.DashDot),
        });

        private static Rect2 BoxOf(SeeSymbol s, double step) => Rect2.Bounding(new[] { (s.Left, s.Bottom), (s.Right, s.Top) }.Select(c =>
        {
            double x = c.Item1 * s.SizeX, y = c.Item2 * s.SizeY;
            (x, y) = (((s.Angle % 360) + 360) % 360) switch { 90 => (-y, x), 180 => (-x, -y), 270 => (y, -x), _ => (x, y) };
            return new Point2(Math.Round(x * step, 2), Math.Round(-y * step, 2));
        }).ToArray());

        private static Rotation90 Toward(Point2 d) =>
            Math.Abs(d.X) >= Math.Abs(d.Y) ? (d.X >= 0 ? Rotation90.R0 : Rotation90.R180) : d.Y >= 0 ? Rotation90.R90 : Rotation90.R270;

        // ---------- fils ----------

        private void Wires()
        {
            foreach (var g in _d.Segments.Where(s => _sheets.ContainsKey(s.SheetId)).GroupBy(s => s.SheetId).OrderBy(g => g.Key))
            {
                _cancel.ThrowIfCancellationRequested();
                var sheet = _sheets[g.Key];
                var folio = FolioId(sheet);
                var segs = g.OrderBy(s => s.Id).Select(s => (S: s, A: At(sheet, s.X1, s.Y1), B: At(sheet, s.X2, s.Y2))).Where(s => !s.A.Near(s.B)).ToList();
                var at = new Dictionary<Point2, List<int>>();
                for (int i = 0; i < segs.Count; i++)
                    foreach (var p in new[] { segs[i].A, segs[i].B })
                    {
                        if (!at.TryGetValue(p, out var l)) at[p] = l = new();
                        l.Add(i);
                    }
                var done = new bool[segs.Count];
                for (int i = 0; i < segs.Count; i++)
                {
                    if (done[i]) continue;
                    done[i] = true;
                    var members = new List<int> { i };
                    var forward = Follow(i, segs[i].B, members);
                    var backward = Follow(i, segs[i].A, members);
                    backward.Reverse();
                    var pts = Straight(backward.Append(segs[i].A).Append(segs[i].B).Concat(forward));
                    var id = "wire-" + N(segs[i].S.Id);
                    var net = segs[i].S.NetId is { } k ? _nets.GetValueOrDefault(k) : null;
                    var label = One(net?.Label ?? "");
                    var gauge = Section(net?.Gauge ?? "");
                    _wirePoints[id] = pts;
                    _wires.Add(new ExWire(id, folio, pts, gauge is { } mm ? mm.ToString("0.###", CultureInfo.InvariantCulture) + " mm²" : null, label.Length == 0 ? null : label, label.Length > 0, "", "0", 0));
                    foreach (var m in members) _wireOf[segs[m].S.Id] = id;
                    if (ClassOf(net) is { Length: > 0 } c) _wireClass[id] = c;
                }

                // deux traits qui se suivent sans dérivation ni raccordement forment un seul fil
                List<Point2> Follow(int from, Point2 end, List<int> members)
                {
                    var r = new List<Point2>();
                    while (at[end] is { Count: 2 } two && !_pinPoints.Contains((folio, end)))
                    {
                        int n = two[0] == from ? two[1] : two[0];
                        if (done[n] || segs[n].S.NetId != segs[from].S.NetId) break;
                        done[n] = true;
                        members.Add(n);
                        end = segs[n].A == end ? segs[n].B : segs[n].A;
                        r.Add(end);
                        from = n;
                    }
                    return r;
                }
            }
        }

        private static ValueList<Point2> Straight(IEnumerable<Point2> points)
        {
            var r = new List<Point2>();
            foreach (var p in points)
            {
                if (r.Count >= 1 && p == r[^1]) continue;
                // fusion seulement d'un point aligné qui prolonge le segment dans le même sens (un aller-retour garde son point de retour)
                bool along = r.Count >= 2 && ((r[^1].X == r[^2].X && p.X == r[^1].X && Math.Sign(p.Y - r[^1].Y) == Math.Sign(r[^1].Y - r[^2].Y))
                    || (r[^1].Y == r[^2].Y && p.Y == r[^1].Y && Math.Sign(p.X - r[^1].X) == Math.Sign(r[^1].X - r[^2].X)));
                if (along) r[^1] = p;
                else r.Add(p);
            }
            return r.ToValueList();
        }

        // À VALIDER par un électricien/BE avant usage réel : nature des signaux relevée dans les projets de l'utilisateur (puissance, neutre, terre, réseau, commande ≤ 50 V).
        private string ClassOf(SeeNet? net) => net == null ? "" : _fiberNets.Contains(net.Id) ? "fiber"
            : net.Kind switch { 1 => "power", 5 => "neutral", 8 => "pe", 10 or 11 => "network", 12 => "control-dc", _ => "" };

        /// <summary>Potentiels portés par un câble dont le type ou le repère désigne de la fibre optique (« FO », « fibre », « OM3 », « OS2 »…).</summary>
        private HashSet<long> FiberNets()
        {
            var fiber = _d.Cables.Where(c => FiberRx().IsMatch(c.Type + " " + c.Tag + " " + c.Gauge)).Select(c => c.Id).ToHashSet();
            var netOf = _d.Segments.Where(s => s.NetId != null).ToDictionary(s => s.Id, s => s.NetId!.Value);
            return _d.Cores.Where(k => fiber.Contains(k.CableId) && k.SegmentId is { } s && netOf.ContainsKey(s)).Select(k => netOf[k.SegmentId!.Value]).ToHashSet();
        }

        // ---------- bornes et câbles ----------

        /// <summary>Borne réelle ; les autres types sont des accessoires de bornier.</summary>
        private static bool IsReal(SeeTerminal t) => t.Type is 0 or 1;

        private void Strips()
        {
            var byStrip = _d.Terminals.ToLookup(t => t.StripId);
            foreach (var t in _d.Terminals.Where(t => !_stripsById.ContainsKey(t.StripId)).OrderBy(t => t.Id))
                Add(ItemOutcome.Missing, "terminal", "terminal-" + N(t.Id), $"borne {One(t.Number)} rattachée à un bornier absent du projet : non reprise");
            foreach (var s in _d.Strips.OrderBy(s => s.Id))
            {
                var id = "strip-" + N(s.Id);
                var tag = One(s.Tag);
                var all = byStrip[s.Id].OrderBy(t => t.Position).ThenBy(t => t.Id).ToList();
                var real = all.Where(IsReal).ToList();
                if (real.Count == 0) { Add(ItemOutcome.Missing, "strip", id, $"bornier {tag} déclaré sans aucune borne : non repris"); continue; }
                var location = real.Select(t => t.SymbolId is { } x ? One(_symbolsById.GetValueOrDefault(x)?.Location ?? "") : "").FirstOrDefault(l => l.Length > 0) ?? "";
                _strips.Add(new ExStrip(id, tag, default, location, "", "1", ConnectorGender.None, null, StopAttributes(s, id)));
                foreach (var t in real)
                {
                    var tid = "term-" + N(t.Id);
                    var symbol = t.SymbolId is { } x ? _symbolsById.GetValueOrDefault(x) : null;
                    var placement = symbol == null ? null : _placementOf.GetValueOrDefault(symbol.Id);
                    bool earth = symbol != null && Pins(symbol).Any(p => p.NetId is { } n && _nets.GetValueOrDefault(n)?.Kind == 8);
                    var number = One(t.Number);
                    if (number.Length == 0 && earth)
                    {
                        number = "PE";
                        Add(ItemOutcome.Converted, "terminal-number", tid, $"{tag} : borne de terre sans numéro, nommée PE");
                    }
                    if (placement == null) Add(ItemOutcome.Converted, "terminal-symbol", tid, $"{tag}:{number} : borne sans symbole de schéma dans SEE");
                    _terminals.Add(new ExTerminal(tid, id, number, number.Length > 0, t.Position, earth ? TerminalKind.Protective : TerminalKind.Feedthrough,
                        ValueList.Of(new ExLevel("", "", "", placement == null ? null : new ExLink(placement, ""))), false, null, ValueMap.Empty));
                }
                if (all.Count > real.Count) Add(ItemOutcome.Missing, "terminal-accessory", id, $"{tag} : {all.Count - real.Count} accessoires (butées, séparations) non repris");
            }
        }

        /// <summary>Butées d'arrêt du bornier en accessoires automatiques ; classe sans code d'article : signalée, non reprise.</summary>
        private ValueMap StopAttributes(SeeStrip s, string id)
        {
            if (s.Stops <= 0) return ValueMap.Empty;
            var code = One(s.StopCode);
            var text = code.Length == 0 ? "" : $"{N(s.Stops)}*{code}";
            if (text.Length > 0 && StripAccessories.Error(text).Length == 0)
            {
                Add(ItemOutcome.Imported, "strip-stops", id, $"{One(s.Tag)} : {text}");
                return ValueMap.Empty.With(StripAccessories.Attribute, text);
            }
            var what = One(s.StopClass) is { Length: > 0 } c ? $"classe {c}" : "sans classe";
            Add(ItemOutcome.Missing, "strip-stops", id, $"{One(s.Tag)} : {N(s.Stops)} butée(s) d'arrêt ({what}) sans code d'article exploitable : à saisir avec « Accessoires de bornier »");
            return ValueMap.Empty;
        }

        private void Cables()
        {
            var terminals = _d.Terminals.ToDictionary(t => t.Id);
            var strips = _strips.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            var byCable = _d.Cores.ToLookup(k => k.CableId);
            foreach (var c in _d.Cables.OrderBy(c => c.Id))
            {
                var id = "cable-" + N(c.Id);
                var tag = One(c.Tag);
                var cores = byCable[c.Id].OrderBy(k => k.Position).ThenBy(k => k.Id).ToList();
                var article = c.SymbolId is { } x ? _articlesOf.GetValueOrDefault(x)?.Select(a => One(a.Code)).FirstOrDefault(v => v.Length > 0) ?? "" : "";
                var strip = cores.Select(k => k.TerminalId is { } t && terminals.TryGetValue(t, out var tt) ? "strip-" + N(tt.StripId) : null).FirstOrDefault(v => v != null && strips.Contains(v));
                var construction = (c.Twisted, c.Shielded) switch
                {
                    (true, true) => CableConstruction.TwistedShielded, (true, false) => CableConstruction.Twisted, (false, true) => CableConstruction.Shielded, _ => CableConstruction.Standard,
                };
                var attributes = construction.Length == 0 ? ValueMap.Empty : ValueMap.Empty.With(CableConstruction.Attribute, construction);
                _cables.Add(new ExCable(id, tag, article, One(c.Type), Math.Max(1, cores.Count), Section(c.Gauge) ?? 0, cores.Any(k => k.Protective), Math.Max(0, c.Length), strip, null, attributes));
                if (c.Length <= 0) Add(ItemOutcome.Converted, "cable-length", id, $"{tag} : longueur absente du projet SEE");
                bool first = true;
                int index = 0;
                foreach (var k in cores)
                {
                    var wire = k.SegmentId is { } s ? _wireOf.GetValueOrDefault(s) : null;
                    var (color, marking) = (One(k.Color), One(k.Marking));
                    if (color != marking && IsColor(marking) && IsColor(color))
                        Add(ItemOutcome.Converted, "core", "core-" + N(k.Id), $"{tag} : âme repérée {marking} mais de couleur {color} dans SEE, à vérifier");
                    var (from, to) = Ends(k, wire, terminals);
                    _cores.Add(new ExCore("core-" + N(k.Id), id, ++index, color, marking == color ? "" : marking, Section(k.Gauge) ?? 0, wire, from, to));
                    if (k.MarkId is not { } m || !_symbolsById.TryGetValue(m, out var mark) || !_sheets.TryGetValue(mark.SheetId, out var sheet)) continue;
                    var p = At(sheet, mark.X, mark.Y);
                    if (color.Length > 0) Note("color/" + N(k.Id), sheet, new Point2(p.X + 0.8, p.Y - 0.8), color, 1.8, 0);
                    if (first) Note("cable/" + N(c.Id), sheet, new Point2(p.X + 12, p.Y - 3.5), string.Join("\n", new[] { tag, article }.Where(v => v.Length > 0)), 1.8, 0);
                    first = false;
                }
            }
        }

        /// <summary>Extrémités de l'âme sur des bornes (une à chaque bout au plus) ; une extrémité qu'aucun fil ne rejoint est signalée.</summary>
        private (ExLink? From, ExLink? To) Ends(SeeCore k, string? wire, Dictionary<long, SeeTerminal> terminals)
        {
            var ids = (k.TerminalId is { } first ? new[] { first } : Array.Empty<long>()).Concat(k.OtherTerminals).Distinct().ToList();
            var links = ids.Select(t => TerminalEnd(t, wire, terminals)).Where(l => l != null).Distinct().ToList();
            if (links.Count < ids.Count && _endsReported.Add(k.Id))
                Add(ItemOutcome.Missing, "core-end", "core-" + N(k.Id), $"âme {One(k.Marking)} : {ids.Count - links.Count} extrémité(s) sur borne non reprise(s) (fil absent ou borne non placée)");
            return (links.ElementAtOrDefault(0), links.ElementAtOrDefault(1));
        }

        private readonly HashSet<long> _endsReported = new();

        /// <summary>Côté de la borne où arrive le fil de l'âme.</summary>
        private ExLink? TerminalEnd(long t, string? wire, Dictionary<long, SeeTerminal> terminals)
        {
            if (wire == null || terminals.GetValueOrDefault(t)?.SymbolId is not { } s || !_placementOf.ContainsKey(s)) return null;
            var points = _wirePoints[wire];
            foreach (var p in _pinsOf.GetValueOrDefault(s) ?? new())
                if (_placed.TryGetValue(p.Id, out var at) && (at.At.Near(points[0]) || at.At.Near(points[^1]))) return new ExLink(at.Placement, at.Pin);
            return null;
        }

        private static bool IsColor(string s) => s.Length is 2 or 4 && s.All(char.IsAsciiLetterUpper);

        // ---------- automate ----------

        private static bool IsChannel(SeeSymbol s) => s.Function is SeeSymbol.DigitalIn or SeeSymbol.DigitalOut or SeeSymbol.Analog;

        private static string Attr(SeeSymbol s, string key) => s.Attributes.TryGetValue(key, out var v) ? One(v) : "";

        /// <summary>
        /// Carte d'une voie : seul en-tête de son folio ; s'il y en a plusieurs, celui dont rack et emplacement sont ceux de l'adresse de la voie,
        /// sinon le plus proche horizontalement (choix signalé).
        /// </summary>
        private SeeSymbol? CardOf(SeeSymbol channel)
        {
            if (_cardOf.TryGetValue(channel.Id, out var card)) return card;
            var headers = _headers[channel.SheetId].ToList();
            if (headers.Count <= 1) card = headers.FirstOrDefault();
            else
            {
                var m = PositionRx().Match(Attr(channel, "ADDRESS"));
                var same = m.Success ? headers.Where(h => Int(Attr(h, "RACK")) == Int(m.Groups[2].Value) && Int(Attr(h, "MODULE")) == Int(m.Groups[3].Value)).ToList() : new();
                card = same.Count == 1 ? same[0] : headers.OrderBy(h => Math.Abs(h.X - channel.X)).ThenBy(h => h.Id).First();
                if (same.Count != 1)
                    Add(ItemOutcome.Converted, "io-card", Id(channel), $"{Name(channel)} : plusieurs cartes sur le folio, rattachée à la plus proche ({One(card.Tag)}), à vérifier");
            }
            return _cardOf[channel.Id] = card;
        }

        /// <summary>Même carte : même position (station, rack, emplacement) si elle est renseignée, sinon même repère, sinon même en-tête.</summary>
        private static string CardKey(SeeSymbol h) =>
            Attr(h, "RACK").Length > 0 || Attr(h, "MODULE").Length > 0 ? $"pos|{Attr(h, "STATION")}|{Int(Attr(h, "RACK"))}|{Int(Attr(h, "MODULE"))}"
            : One(h.Tag) is { Length: > 0 } tag ? "tag|" + tag : "id|" + N(h.Id);

        private bool IsInput(SeeSymbol s) => s.Function switch
        {
            SeeSymbol.DigitalIn => true,
            SeeSymbol.DigitalOut => false,
            _ => !((CardOf(s) is { } c ? Attr(c, "CODE") + "|" + c.Tag : "") + "|" + s.Tag).Contains("AO", StringComparison.OrdinalIgnoreCase),
        };

        private void Plcs()
        {
            var channels = _d.Symbols.Where(s => IsChannel(s) && _placementOf.ContainsKey(s.Id)).OrderBy(s => s.Id).ToList();
            foreach (var orphan in channels.Where(s => CardOf(s) == null))
                _lost.Add(new LostRelation("io", Id(orphan), $"{Name(orphan)} : aucune carte d'automate sur ce folio"));
            var cards = channels.Where(s => CardOf(s) != null).GroupBy(s => CardKey(CardOf(s)!), StringComparer.Ordinal)
                .Select(g => (Header: g.Select(s => CardOf(s)!).MinBy(h => h.Id)!, Points: g.ToList())).ToList();
            foreach (var station in cards.GroupBy(c => Attr(c.Header, "STATION"), StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var plc = "plc-" + N(station.Min(c => c.Header.Id));
                // format « station : rack : carte : voie » seulement si toutes les adresses le suivent
                var positions = station.SelectMany(c => c.Points.Select(p => (Card: c.Header, M: PositionRx().Match(Attr(p, "ADDRESS"))))).ToList();
                var stations = positions.Select(p => p.M.Success ? p.M.Groups[1].Value : "").Distinct().ToList();
                bool positional = stations.Count == 1 && stations[0].Length > 0
                    && positions.All(p => Int(p.M.Groups[2].Value) == Int(Attr(p.Card, "RACK")) && Int(p.M.Groups[3].Value) == Int(Attr(p.Card, "MODULE")));
                var maker = station.Select(c => Attr(c.Header, "MANUFACT")).FirstOrDefault(v => v.Length > 0) ?? "";
                _plcs.Add(new ExPlc(plc, station.Key.Length == 0 ? "API" : station.Key, "", maker, positional ? PlcAddressFormat.ByPosition(stations[0]) : PlcAddressFormat.Iec61131, 0, 0, ValueMap.Empty));
                foreach (var (header, points) in station.OrderBy(c => Int(Attr(c.Header, "RACK"))).ThenBy(c => Int(Attr(c.Header, "MODULE"))).ThenBy(c => c.Header.Id)) Card(plc, header, points);
            }
        }

        private void Card(string plc, SeeSymbol header, List<SeeSymbol> points)
        {
            var id = "module-" + N(header.Id);
            var numbers = Channels(points, header);
            var blocks = points.Select((p, i) => (Type: TypeOf(p), Channel: numbers[i])).GroupBy(p => p.Type).OrderBy(g => g.Key).Select(g => new IoBlock(g.Key, g.Max(p => p.Channel) + 1)).ToValueList();
            _modules.Add(new ExModule(id, plc, Int(Attr(header, "RACK")) ?? 0, Int(Attr(header, "MODULE")) ?? 0, One(header.Tag), "", Attr(header, "CODE"), blocks, null, null));
            int blank = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                var comment = string.Join(" ", CommentKeys.Select(k => Line(Attr(p, k))).Where(v => v.Any(char.IsLetterOrDigit)));
                if (comment.Length == 0) blank++;
                var address = Attr(p, "ADDRESS");
                _io.Add(new ExIoPoint("io-" + N(p.Id), id, TypeOf(p), numbers[i], address, address.Length > 0, "", comment, new ExLink(_placementOf[p.Id], "")));
            }
            if (blank > 0) Add(ItemOutcome.Converted, "io-comment", id, $"{One(header.Tag)} : {blank} voies sans commentaire dans SEE");
        }

        private IoType TypeOf(SeeSymbol s) => s.Function == SeeSymbol.Analog ? (IsInput(s) ? IoType.AI : IoType.AO) : IsInput(s) ? IoType.DI : IoType.DO;

        /// <summary>Numéros de voie : dernier champ de l'adresse s'il est sans doublon, sinon attribut de voie, sinon ordre de pose. Tout écart est signalé.</summary>
        private int[] Channels(List<SeeSymbol> points, SeeSymbol header)
        {
            var own = points.Select(p => Int(Attr(p, "CHANNEL"))).ToArray();
            var address = points.Select(p => PositionRx().Match(Attr(p, "ADDRESS")) is { Success: true } m ? Int(m.Groups[4].Value) : null).ToArray();
            // voies numérotées par type (DI 0…, DO 0…) : unicité exigée par type
            var types = points.Select(TypeOf).ToArray();
            bool Good(int?[] v) => v.All(n => n is >= 0 and < 4096) && v.Select((n, i) => (types[i], n)).Distinct().Count() == v.Length;
            var counters = new Dictionary<IoType, int>();
            var order = types.Select(t => (int?)(counters[t] = counters.GetValueOrDefault(t, -1) + 1)).ToArray();
            var kept = Good(address) ? address : Good(own) ? own : order;
            for (int i = 0; i < points.Count; i++)
                if ((own[i] ?? kept[i]) != kept[i] || (address[i] ?? kept[i]) != kept[i])
                    Add(ItemOutcome.Converted, "io", "io-" + N(points[i].Id), $"{One(header.Tag)}, {One(points[i].Tag)} : voie {(own[i] is { } o ? N(o) : "absente")} et adresse « {Attr(points[i], "ADDRESS")} » se contredisent dans SEE, voie {N(kept[i]!.Value)} retenue");
            return kept.Select(n => n!.Value).ToArray();
        }

        // ---------- textes, traits, révisions ----------

        private void Notes()
        {
            foreach (var t in _d.Texts.OrderBy(t => t.Id))
            {
                if (!_sheets.TryGetValue(t.SheetId, out var sheet)) continue;
                var text = string.Join("\n", t.Value.Split('#').Select(One)).Trim('\n');
                if (text.Length == 0) continue;
                // hauteur : valeur estimée d'après l'aspect des folios d'origine (À VALIDER à l'écran)
                var source = Cut(text, 1000);
                Note("text/" + N(t.Id), sheet, At(sheet, t.X, t.Y), source, Math.Clamp(Math.Round(t.Size * 0.03, 2), 1.5, 10), (360 - (((t.Angle % 360) + 360) % 360)) % 360);
                Add(ItemOutcome.Imported, "text", "text-" + N(t.Id), "");
                var translations = ValueMap.Empty;
                foreach (var (lang, value) in t.Translations)
                    if (string.Join("\n", value.Split('#').Select(One)).Trim('\n') is { Length: > 0 } v) translations = translations.With(lang, Cut(v, TextGlossary.MaxText));
                if (translations.Count > 0 && source.Length <= TextGlossary.MaxText)
                {
                    if (!_glossary.TryGetValue(source, out var known)) _glossary[source] = translations;
                    else if (known != translations) Add(ItemOutcome.Converted, "translation", "text-" + N(t.Id), $"« {Cut(Line(source), 40)} » traduit différemment ailleurs : première traduction retenue");
                }
            }
            if (_glossary.Count > 0)
            {
                _extras.Add(new TextGlossary
                {
                    Id = DerivedId.Of(_seed, "glossary"),
                    Entries = _glossary.OrderBy(kv => kv.Key, StringComparer.Ordinal).Take(TextGlossary.MaxEntries).Select(kv => new GlossaryEntry(kv.Key, kv.Value)).ToValueList(),
                });
                Add(ItemOutcome.Imported, "translation", "glossary", $"{_glossary.Count} texte(s) traduit(s) dans d'autres langues");
            }
            foreach (var g in _d.Graphics.OrderBy(g => g.Id))
            {
                if (!_sheets.TryGetValue(g.SheetId, out var sheet)) continue;
                var id = "graphic-" + N(g.Id);
                // type 4 : deux points comme une ligne, relevé sur des traits très courts (pointes de flèche) ; À VALIDER sur d'autres projets
                if (g.Type == 16) { Picture(g, sheet, id); continue; }
                bool known = (g.Type is 1 or 4 && g.Values.Count == 4) || (g.Type == 2 && g.Values.Count == 8);
                if (!known || g.Values.Any(v => !double.IsFinite(v) || Math.Abs(v) > 10_000))
                {
                    Add(ItemOutcome.Unrecognized, "graphic", id, $"folio {One(sheet.Number)} : élément graphique de type {g.Type} non repris");
                    continue;
                }
                var pts = Enumerable.Range(0, g.Values.Count / 2).Select(i => At(sheet, g.Values[2 * i], g.Values[(2 * i) + 1])).ToList();
                if (pts.All(p => p.Near(pts[0]))) continue;
                if (g.Type == 2) pts.Add(pts[0]);
                _extras.Add(new GraphicShape { Id = DerivedId.Of(_seed, id), FolioId = Id(FolioId(sheet)), Kind = g.Type == 2 ? ShapeKind.Polyline : ShapeKind.Line, Points = pts.ToValueList() });
                Add(ItemOutcome.Imported, "graphic", id, "");
            }
        }

        /// <summary>Images du projet déjà créées (une seule par contenu), au plus <see cref="MaxPictures"/>.</summary>
        private readonly List<ImageAsset> _pictures = new();

        /// <summary>Images embarquées au plus dans un projet LammeCAD (ProjectDocument.MaxImages, couche Application).</summary>
        private const int MaxPictures = 8;

        /// <summary>
        /// Image posée sur un folio : cadre d'origine converti en mm (unités du plan ramenées au folio sur un plan d'implantation), image dessinée sans
        /// déformation, centrée dans ce cadre (SEE peut l'étirer). Correspondance relevée sur un seul projet : À VALIDER sur d'autres projets.
        /// </summary>
        private void Picture(SeeGraphic g, SeeSheet sheet, string id)
        {
            var where = $"folio {One(sheet.Number)}";
            if (_d.Images.FirstOrDefault(i => i.Id == g.Id) is not { } src)
            {
                Add(ItemOutcome.Unrecognized, "image", id, where + " : image illisible ou trop volumineuse, non reprise");
                return;
            }
            var created = ImageFormats.Create(src.Data, src.Name.Length > 0 ? src.Name : "image " + N(src.Id));
            if (!created.IsOk)
            {
                Add(ItemOutcome.Unrecognized, "image", id, $"{where} : image « {Line(src.Name)} » non reprise ({created.Error})");
                return;
            }
            var plan = _d.Plans.FirstOrDefault(p => p.SheetId == sheet.Id);
            var a = plan == null ? (src.X1, src.Y1) : plan.ToSheet(src.X1, src.Y1);
            var b = plan == null ? (src.X2, src.Y2) : plan.ToSheet(src.X2, src.Y2);
            var box = a is { } pa && b is { } pb ? Rect2.FromPoints(At(sheet, pa.X, pa.Y), At(sheet, pb.X, pb.Y)) : Rect2.Empty;
            if (!(box.Width > 0 && box.Height > 0 && box.Width <= 10_000 && box.Height <= 10_000 && Math.Abs(box.X) <= 100_000 && Math.Abs(box.Y) <= 100_000))
            {
                Add(ItemOutcome.Unrecognized, "image", id, $"{where} : image « {Line(src.Name)} » non reprise (cadre de placement illisible)");
                return;
            }
            var asset = _pictures.FirstOrDefault(p => p.Data.AsSpan().SequenceEqual(created.Value!.Data));
            if (asset == null)
            {
                if (_pictures.Count >= MaxPictures)
                {
                    Add(ItemOutcome.Missing, "image", id, $"{where} : image « {Line(src.Name)} » non reprise (plus de {MaxPictures} images différentes)");
                    return;
                }
                asset = created.Value! with { Id = DerivedId.Of(_seed, "image/" + N(src.Id)) };
                _pictures.Add(asset);
                _extras.Add(asset);
            }
            _extras.Add(new FolioImage { Id = DerivedId.Of(_seed, id), FolioId = Id(FolioId(sheet)), ImageId = asset.Id, Box = box });
            Add(ItemOutcome.Converted, "image", id, $"{where} : image « {Line(src.Name)} » reprise, proportions conservées ; position à vérifier");
        }

        private void Note(string key, SeeSheet sheet, Point2 at, string text, double height, double angle) => _extras.Add(new TextItem
        {
            Id = DerivedId.Of(_seed, "note/" + key), FolioId = Id(FolioId(sheet)), Position = at, Text = text, Height = height, Angle = angle,
        });

        private ValueList<DrawingRevision> Revisions()
        {
            var r = new List<DrawingRevision>();
            foreach (var x in _d.Revisions.GroupBy(x => One(x.Index)).Select(g => g.OrderByDescending(x => x.Date, StringComparer.Ordinal).First()).OrderBy(x => x.Order).ThenBy(x => x.Index, StringComparer.Ordinal))
            {
                var row = new DrawingRevision(One(x.Index), x.Date, Cut(One(x.Author), DrawingRevisions.MaxText), Cut(One(x.Label), DrawingRevisions.MaxText), ValueMap.Empty);
                var id = "revision-" + N(r.Count + 1);
                if (DrawingRevisions.Check(row) is { } e) Add(ItemOutcome.Missing, "revision", id, $"révision « {row.Index} » non reprise : {e}");
                else if (r.Count < DrawingRevisions.MaxRevisions) { r.Add(row); Add(ItemOutcome.Imported, "revision", id, $"{row.Index} du {row.Date}"); }
            }
            return r.ToValueList();
        }

        // ---------- contrôle des potentiels ----------

        private IEnumerable<(long Net, List<(string Placement, string Pin)> Pins)> Wired() =>
            _d.Pins.Where(p => p.NetId != null && _placed.ContainsKey(p.Id)).GroupBy(p => p.NetId!.Value).OrderBy(g => g.Key)
                .Select(g => (g.Key, g.OrderBy(p => p.Id).Select(p => (_placed[p.Id].Placement, _placed[p.Id].Pin)).Distinct().ToList()));

        /// <summary>Broches d'un même potentiel de SEE, deux à deux : le planificateur vérifie que LammeCAD les relie aussi.</summary>
        private IEnumerable<ExConnection> Connections()
        {
            foreach (var (net, pins) in Wired())
                for (int i = 1; i < pins.Count; i++)
                    yield return new ExConnection($"net-{N(net)}-{N(i)}", pins[0].Placement, pins[0].Pin, pins[i].Placement, pins[i].Pin);
        }

        /// <summary>Deux potentiels de SEE réunis par LammeCAD : signalé, jamais corrigé en silence.</summary>
        private void Merged(ValueList<Entity> entities)
        {
            var result = new PotentialEngine(_catalog).Compute(entities.OfType<FolioEntity>());
            var owner = new Dictionary<NodeRef, long>();
            var told = new HashSet<(long, long)>();
            string Label(long n) => _nets.TryGetValue(n, out var x) && One(x.Label).Length > 0 ? One(x.Label) : "n° " + N(n);
            foreach (var (net, pins) in Wired())
                foreach (var (placement, pin) in pins)
                {
                    if (result.OfPin(Id(placement), pin) is not { } p || owner.TryAdd(p.Id, net) || owner[p.Id] == net || !told.Add((owner[p.Id], net))) continue;
                    _lost.Add(new LostRelation("potential", "net-" + N(net), $"potentiels {Label(owner[p.Id])} et {Label(net)} distincts dans SEE, réunis dans LammeCAD"));
                }
            // broche câblée dont le symbole n'a pas pu être placé
            foreach (var g in _d.Pins.Where(p => p.NetId != null && !_marks.Contains(p.SymbolId)).GroupBy(p => p.SymbolId).OrderBy(g => g.Key))
            {
                if (!_symbolsById.TryGetValue(g.Key, out var s) || !_sheets.ContainsKey(s.SheetId)) continue;
                var kept = Pins(s).Where(p => _placed.ContainsKey(p.Id)).Select(p => (p.X, p.Y)).ToHashSet();
                if (g.Count(p => !kept.Contains((p.X, p.Y))) is > 0 and var n) _lost.Add(new LostRelation("pin", Id(s), $"{Name(s)} : {N(n)} raccordements non repris"));
            }
        }

        // ---------- valeurs ----------

        private void Add(ItemOutcome o, string kind, string id, string message) => _items.Add(new ConversionItem(o, kind, id, message));
        private EntityId Id(string id) => DerivedId.Of(_seed, "x/" + id);
        private static string Id(SeeSymbol s) => "sym-" + N(s.Id);
        private static string FolioId(SeeSheet s) => "folio-" + N(s.Id);
        private string Name(SeeSymbol s) => $"folio {One(_sheets[s.SheetId].Number)}, {(Line(s.Tag) is { Length: > 0 } t ? t : "symbole sans repère")}";
        private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);
        private static int? Int(string s) => int.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        private static Point2 Minus(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
        private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
        private static string One(string s) => new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        /// <summary>Texte sur une ligne : « # » est le saut de ligne de SEE.</summary>
        private static string Line(string s) => One(s.Replace('#', ' '));
        private static double? Section(string s) =>
            double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 2000 ? v : null;
    }
}
