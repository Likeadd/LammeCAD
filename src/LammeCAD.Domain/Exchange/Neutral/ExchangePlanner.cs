using System.Runtime.InteropServices;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Exchange.Neutral;

/// <summary>
/// Modèle neutre → entités d'un nouveau projet (spec 18 § 8), PUR et déterministe (identifiants dérivés de la graine). Toute donnée invalide refuse le projet
/// en entier (identifiants, références, coordonnées, fils, énumérations, bornes). Ce qui ne peut pas être reconstitué n'est jamais deviné : il est compté.
/// Les potentiels ne sont jamais lus : ils résultent de la géométrie.
/// </summary>
public static class ExchangePlanner
{
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> annulé (vérifié entre les étapes et pendant le contrôle d'admission).</exception>
    public static Result<ExchangePlan, ConversionReport> Plan(ExchangeProject p, ISymbolCatalog symbols, Guid seed, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(symbols);
        return new Builder(p, symbols, seed, cancel).Run();
    }

    private sealed class Builder
    {
        private readonly ExchangeProject _p;
        private readonly ISymbolCatalog _symbols;
        private readonly EntityId _seed;
        private readonly List<Entity> _entities = new();
        private readonly List<ConversionItem> _items = new();
        private readonly List<LostRelation> _lost = new();
        private readonly Dictionary<string, string> _kinds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ExPlacement> _placements = new(StringComparer.Ordinal);
        private readonly HashSet<string> _duplicates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string?> _layers = new(StringComparer.Ordinal);
        /// <summary>Fils et symboles créés, avec l'indice de leur ligne de rapport (contrôle d'admission).</summary>
        private readonly List<(int Item, FolioEntity Entity)> _drawn = new();
        private readonly CancellationToken _cancel;
        private bool _error;

        public Builder(ExchangeProject p, ISymbolCatalog symbols, Guid seed, CancellationToken cancel) { _p = p; _symbols = symbols; _seed = new EntityId(seed); _cancel = cancel; }

        public Result<ExchangePlan, ConversionReport> Run()
        {
            Declare("folio", _p.Folios.Select(x => x.Id));
            Declare("component", _p.Components.Select(x => x.Id));
            Declare("placement", _p.Placements.Select(x => x.Id));
            Declare("wire", _p.Wires.Select(x => x.Id));
            Declare("strip", _p.Strips.Select(x => x.Id));
            Declare("terminal", _p.Terminals.Select(x => x.Id));
            Declare("cable", _p.Cables.Select(x => x.Id));
            Declare("core", _p.Cores.Select(x => x.Id));
            Declare("plc", _p.Plcs.Select(x => x.Id));
            Declare("module", _p.Modules.Select(x => x.Id));
            Declare("io", _p.IoPoints.Select(x => x.Id));
            Declare("connection", _p.Connections.Select(x => x.Id));
            foreach (var x in _p.Placements) _placements.TryAdd(x.Id, x);

            _cancel.ThrowIfCancellationRequested();
            Drawing();
            _cancel.ThrowIfCancellationRequested();
            Admission();
            _cancel.ThrowIfCancellationRequested();
            Terminals();
            Plcs();
            _cancel.ThrowIfCancellationRequested();
            Connections();

            // refus intégral : rien n'est repris, chaque élément sain est « manquant »
            if (_error)
                return Result<ExchangePlan, ConversionReport>.Fail(ConversionReport.Of("", "", "", _items.Select(i => i.Outcome == ItemOutcome.Error ? i
                    : i with { Outcome = ItemOutcome.Missing, Message = "non repris : projet refusé en entier" }), _lost));
            return Result<ExchangePlan, ConversionReport>.Ok(new ExchangePlan(_entities.ToValueList(), ConversionReport.Of("", "", "", _items, _lost)));
        }

        // ---------- éléments ----------

        private void Drawing()
        {
            var info = _p.Info;
            Item("info", "info", false, Text(info.Name) ?? Text(info.Client) ?? Text(info.Job) ?? Text(info.Standard) ?? Text(info.Language) ?? Map(info.Settings)
                ?? (_p.Folios.Count > ExchangeLimits.MaxFolios ? $"plus de {ExchangeLimits.MaxFolios} folios" : null)
                ?? (_p.ItemCount > ExchangeLimits.MaxItems ? $"plus de {ExchangeLimits.MaxItems} éléments" : null),
                () => new ProjectInfo
                {
                    Id = DerivedId.Of(_seed, "info"), Name = info.Name, Client = info.Client, Job = info.Job, Standard = info.Standard, Language = info.Language, Settings = info.Settings,
                });
            foreach (var f in _p.Folios)
                Item("folio", f.Id, true, Enum(f.Kind) ?? Number(f.Width) ?? Number(f.Height) ?? Number(f.GridSpacing)
                    ?? (f.Width > 0 && f.Height > 0 && f.GridSpacing > 0 ? null : "format ou pas de grille non positif")
                    ?? (f.Columns is >= 1 and <= 1000 && f.Rows is >= 1 and <= 1000 ? null : "découpage de folio hors [1, 1000]")
                    ?? Text(f.Name) ?? Text(f.Title) ?? Text(f.Revision) ?? Map(f.Properties),
                    () => new Folio
                    {
                        Id = Id(f.Id), Name = f.Name, Number = f.Number, Title = f.Title, Kind = f.Kind, Width = f.Width, Height = f.Height, Revision = f.Revision,
                        GridSpacing = f.GridSpacing, Columns = f.Columns, Rows = f.Rows, Properties = f.Properties,
                    });
            foreach (var c in _p.Components)
                Item("component", c.Id, true, Text(c.Tag) ?? Text(c.FunctionCode) ?? Text(c.ArticleRef) ?? Map(c.Attributes),
                    () => new Component { Id = Id(c.Id), Tag = c.Tag, FunctionCode = c.FunctionCode, ArticleRef = c.ArticleRef, Attributes = c.Attributes });
            foreach (var s in _p.Placements) Placement(s);
            foreach (var w in _p.Wires)
                Item("wire", w.Id, true, Ref(w.Folio, "folio") ?? Points(w.Points) ?? Text(w.WireType) ?? Text(w.Number) ?? Text(w.Color) ?? Text(w.Layer),
                    () => new Wire
                    {
                        Id = Id(w.Id), FolioId = Id(w.Folio), Points = w.Points, WireType = w.WireType, Number = w.Number, NumberLocked = w.NumberLocked, Color = w.Color,
                        Layer = LayerOf(w.Layer), ZOrder = w.ZOrder,
                    }, LayerNote(w.Layer));
        }

        private void Placement(ExPlacement s)
        {
            var error = IdError(s.Id) ?? Ref(s.Folio, "folio") ?? (s.Component == null ? null : Ref(s.Component, "component")) ?? Number(s.Position.X) ?? Number(s.Position.Y)
                ?? Enum(s.Rotation) ?? (s.Symbol.Length == 0 ? "clé de symbole vide" : null) ?? Text(s.Symbol) ?? Text(s.Tag) ?? Text(s.Layer) ?? Map(s.Attributes);
            if (error == null && _symbols.Find(s.Symbol) == null)
            {
                _items.Add(new ConversionItem(ItemOutcome.Missing, "placement", s.Id, $"symbole « {Cut(s.Symbol)} » absent du catalogue : non placé"));
                return;
            }
            Item("placement", s.Id, false, error, () => new SymbolInstance
            {
                Id = Id(s.Id), FolioId = Id(s.Folio), SymbolKey = s.Symbol, Position = s.Position, Rotation = s.Rotation, Mirror = s.Mirror, Tag = s.Tag,
                ComponentId = s.Component == null ? null : Id(s.Component), Layer = LayerOf(s.Layer), ZOrder = s.ZOrder, Attributes = s.Attributes,
            }, LayerNote(s.Layer));
        }

        private void Terminals()
        {
            foreach (var s in _p.Strips)
                Item("strip", s.Id, true, Enum(s.Kind) ?? Enum(s.Gender) ?? (s.Mate == null ? null : s.Mate == s.Id ? "connecteur apparié à lui-même" : Ref(s.Mate, "strip"))
                    ?? Text(s.Tag) ?? Text(s.Location) ?? Text(s.Description) ?? Text(s.FirstNumber) ?? Map(s.Attributes),
                    () => new TerminalStrip
                    {
                        Id = Id(s.Id), Tag = s.Tag, Kind = s.Kind, Location = s.Location, Description = s.Description, FirstNumber = s.FirstNumber, Gender = s.Gender,
                        MateId = s.Mate == null ? null : Id(s.Mate), Attributes = s.Attributes,
                    });
            foreach (var t in _p.Terminals)
            {
                string? error = Ref(t.Strip, "strip") ?? Enum(t.Kind) ?? Text(t.Number) ?? Text(t.ArticleRef) ?? Map(t.Attributes), note = null;
                var levels = new List<TerminalLevel>();
                foreach (var l in t.Levels)
                {
                    var link = Link(l.Link, "terminal", t.Id);
                    error ??= Text(l.Name) ?? Text(l.Bridge) ?? Text(l.Jumper) ?? link.Error;
                    note ??= link.Note;
                    levels.Add(new TerminalLevel { Name = l.Name, Bridge = l.Bridge, Jumper = l.Jumper, Symbol = link.Link });
                }
                Item("terminal", t.Id, true, error, () => new Terminal
                {
                    Id = Id(t.Id), StripId = Id(t.Strip), Number = t.Number, NumberLocked = t.NumberLocked, Order = t.Order, Kind = t.Kind, Levels = levels.ToValueList(),
                    Reserved = t.Reserved, ArticleRef = t.ArticleRef, Attributes = t.Attributes,
                }, note);
            }
            foreach (var c in _p.Cables)
                Item("cable", c.Id, true, Number(c.CrossSection) ?? Number(c.Length) ?? End(c.From) ?? End(c.To) ?? Text(c.Tag) ?? Text(c.Reference) ?? Text(c.Type) ?? Map(c.Attributes),
                    () => new Cable
                    {
                        Id = Id(c.Id), Tag = c.Tag, Reference = c.Reference, Type = c.Type, CoreCount = c.CoreCount, CrossSection = c.CrossSection,
                        HasProtectiveCore = c.HasProtectiveCore, Length = c.Length, From = c.From == null ? null : Id(c.From), To = c.To == null ? null : Id(c.To), Attributes = c.Attributes,
                    });
            foreach (var k in _p.Cores)
            {
                var (from, to) = (Link(k.From, "core", k.Id), Link(k.To, "core", k.Id));
                Item("core", k.Id, true, Ref(k.Cable, "cable") ?? (k.Wire == null ? null : Ref(k.Wire, "wire")) ?? from.Error ?? to.Error ?? Number(k.CrossSection) ?? Text(k.Color) ?? Text(k.Marking),
                    () => new CableCore
                    {
                        Id = Id(k.Id), CableId = Id(k.Cable), Index = k.Index, Color = k.Color, Marking = k.Marking, CrossSection = k.CrossSection,
                        Wire = k.Wire == null ? null : Id(k.Wire), From = from.Link, To = to.Link,
                    }, from.Note ?? to.Note);
            }
        }

        private void Plcs()
        {
            foreach (var d in _p.Plcs)
                Item("plc", d.Id, true, Text(d.Tag) ?? Text(d.Family) ?? Text(d.Manufacturer) ?? d.Addressing.Error() ?? Map(d.Attributes),
                    () => new PlcDevice
                    {
                        Id = Id(d.Id), Tag = d.Tag, Family = d.Family, Manufacturer = d.Manufacturer, Addressing = d.Addressing, InputStart = d.InputStart, OutputStart = d.OutputStart, Attributes = d.Attributes,
                    });
            foreach (var m in _p.Modules)
                Item("module", m.Id, true, Ref(m.Plc, "plc") ?? m.Blocks.Select(b => Enum(b.Type)).FirstOrDefault(e => e != null) ?? Text(m.Tag) ?? Text(m.TemplateKey) ?? Text(m.Designation),
                    () => new IoModule
                    {
                        Id = Id(m.Id), PlcId = Id(m.Plc), Rack = m.Rack, Slot = m.Slot, Tag = m.Tag, TemplateKey = m.TemplateKey, Designation = m.Designation, Blocks = m.Blocks,
                        InputStart = m.InputStart, OutputStart = m.OutputStart,
                    });
            foreach (var i in _p.IoPoints)
            {
                var l = Link(i.Link, "io", i.Id);
                Item("io", i.Id, true, Ref(i.Module, "module") ?? Enum(i.Type) ?? l.Error ?? Text(i.Address) ?? Text(i.Signal) ?? Text(i.Comment),
                    () => new IoPoint
                    {
                        Id = Id(i.Id), ModuleId = Id(i.Module), Type = i.Type, Channel = i.Channel, Address = i.Address, AddressLocked = i.AddressLocked, Signal = i.Signal, Comment = i.Comment, Symbol = l.Link,
                    }, l.Note);
            }
        }

        private void Connections()
        {
            PotentialResult? result = null;
            foreach (var c in _p.Connections)
            {
                var error = IdError(c.Id) ?? Ref(c.From, "placement") ?? Ref(c.To, "placement") ?? Text(c.FromPin) ?? Text(c.ToPin);
                if (error != null) { Item("connection", c.Id, false, error, null); continue; }
                // un projet déjà refusé n'est pas calculé : sa géométrie peut être invalide
                if (_error) { _items.Add(new ConversionItem(ItemOutcome.Missing, "connection", c.Id, "non repris : projet refusé en entier")); continue; }
                var lost = PinError(c.From, c.FromPin) ?? PinError(c.To, c.ToPin);
                if (lost == null)
                {
                    result ??= new PotentialEngine(_symbols).Compute(_entities.OfType<FolioEntity>());
                    var a = result.OfPin(Id(c.From), c.FromPin);
                    var b = result.OfPin(Id(c.To), c.ToPin);
                    if (a == null || b == null || a.Id != b.Id) lost = "contredite par la géométrie : la géométrie prime";
                }
                _items.Add(new ConversionItem(lost == null ? ItemOutcome.Imported : ItemOutcome.Missing, "connection", c.Id, lost ?? "confirmée par la géométrie"));
                if (lost != null) _lost.Add(new LostRelation("connection", c.Id, lost));
            }
        }

        private void Item(string kind, string id, bool checkId, string? error, Func<Entity>? make, string? note = null)
        {
            if (checkId) error = IdError(id) ?? error;
            if (error != null)
            {
                _error = true;
                _items.Add(new ConversionItem(ItemOutcome.Error, kind, Cut(id), error));
                return;
            }
            if (make != null)
            {
                var e = make();
                _entities.Add(e);
                if (e is Wire or SymbolInstance) _drawn.Add((_items.Count, (FolioEntity)e));
            }
            _items.Add(new ConversionItem(note == null ? ItemOutcome.Imported : ItemOutcome.Converted, kind, id, note ?? ""));
        }

        // ---------- identifiants et références ----------

        private void Declare(string kind, IEnumerable<string> ids)
        {
            foreach (var id in ids)
                if (ExchangeLimits.IsId(id) && !_kinds.TryAdd(id, kind)) _duplicates.Add(id);
        }

        private string? IdError(string id) => !ExchangeLimits.IsId(id) ? "identifiant absent ou invalide ([A-Za-z0-9_.-], 1 à 64 caractères)"
            : _duplicates.Contains(id) ? "identifiant en double" : null;

        private string? Ref(string id, string kind) => _kinds.TryGetValue(id, out var k) && k == kind ? null : $"référence {kind} introuvable : « {Cut(id)} »";

        /// <summary>Extrémité de câble : bornier, composant ou automate.</summary>
        private string? End(string? id) => id == null || (_kinds.TryGetValue(id, out var k) && k is "strip" or "component" or "plc") ? null : $"extrémité de câble introuvable : « {Cut(id)} »";

        private EntityId Id(string id) => DerivedId.Of(_seed, "x/" + id);

        private string? PinError(string placement, string pin) =>
            _symbols.Find(_placements[placement].Symbol) is not { } def ? $"symbole de « {placement} » absent du catalogue"
            : def.Pin(pin) == null ? $"broche « {Cut(pin)} » inconnue sur « {placement} »" : null;

        private (SymbolLink? Link, string? Error, string? Note) Link(ExLink? l, string kind, string id)
        {
            if (l == null) return default;
            if ((Ref(l.Placement, "placement") ?? Text(l.Pin)) is { } e) return (null, e, null);
            var lost = l.Pin.Length == 0 && _symbols.Find(_placements[l.Placement].Symbol) != null ? null : PinError(l.Placement, l.Pin);
            if (lost == null) return (new SymbolLink(Id(l.Placement), l.Pin), null, null);
            lost += " : lien non repris";
            _lost.Add(new LostRelation(kind, Cut(id), lost));
            return (null, null, lost);
        }

        // ---------- valeurs ----------

        private static string? Text(string? s) => s is { Length: > ExchangeLimits.MaxText } ? $"texte de plus de {ExchangeLimits.MaxText} caractères" : null;

        private static string? Map(ValueMap m)
        {
            foreach (var (k, v) in m)
                if ((Text(k) ?? Text(v)) is { } e) return e;
            return null;
        }

        private static string? Number(double v) => double.IsFinite(v) && Math.Abs(v) <= ExchangeLimits.MaxCoordinate ? null : "valeur non finie ou hors de ±1e6";

        private static string? Points(ValueList<Point2> pts)
        {
            foreach (var p in pts)
                if ((Number(p.X) ?? Number(p.Y)) is { } e) return e;
            return Wire.IsOrthogonal(pts) ? null : "fil de moins de 2 points ou non orthogonal";
        }

        // ---------- admission : coût du calcul de potentiels ----------

        /// <summary>
        /// Coût borné du calcul de potentiels (anti-« milliard de coïncidences »), mesuré sur l'index EXACT du moteur (<see cref="SpatialCells"/> : tolérance,
        /// cases de bord, niveaux des segments longs, broches à leur position réelle). Trois bornes, deux causes distinctes :
        /// « trop étendu » — cases d'index par folio et au total, décomptées arithmétiquement AVANT toute allocation ;
        /// « trop dense » — entrées par case, puis travail des requêtes ponctuelles (extrémités de fil et broches : candidats lus).
        /// </summary>
        private void Admission()
        {
            if (_error) return;
            double tol = new PotentialOptions().Tolerance, size = SpatialCells.SizeOf(tol);
            long total = 0, step = 0;
            var perFolio = new Dictionary<EntityId, long>();
            foreach (var (item, e) in _drawn)
            {
                foreach (var (a, b, _) in Boxes(e))
                {
                    if ((++step & 1023) == 0) _cancel.ThrowIfCancellationRequested();
                    long n = SpatialCells.Locate(a, b, size, tol).Count;
                    long folio = perFolio[e.FolioId] = perFolio.GetValueOrDefault(e.FolioId) + n;
                    total += n;
                    if (folio > ExchangeLimits.MaxFolioCells)
                    {
                        Fail(item, $"dessin trop étendu : plus de {ExchangeLimits.MaxFolioCells} cases d'index des potentiels sur un folio (fils trop longs ou trop découpés)");
                        return;
                    }
                    if (total > ExchangeLimits.MaxCells)
                    {
                        Fail(0, $"dessin trop étendu : plus de {ExchangeLimits.MaxCells} cases d'index des potentiels au total");
                        return;
                    }
                }
            }

            long work = 0;
            // capacité connue (décompte ci-dessus) : aucune réallocation ; un seul grand index réutilisé pour les grands folios (pas de déchets de plusieurs
            // dizaines de Mio par folio) ; clé compacte (coordonnées admises par le moteur ≤ 1e9 mm : |case| ≤ 1e8 < 2^28)
            const int big = 1 << 16;
            Dictionary<long, int>? shared = null;
            foreach (var folio in _drawn.GroupBy(d => d.Entity.FolioId))
            {
                int expected = (int)perFolio[folio.Key];
                var cells = expected > big ? shared ??= new Dictionary<long, int>((int)perFolio.Values.Max()) : new Dictionary<long, int>(expected);
                cells.Clear();
                long layers = 0;
                foreach (var (item, e) in folio)
                {
                    foreach (var (a, b, _) in Boxes(e))
                    {
                        var s = SpatialCells.Locate(a, b, size, tol);
                        layers |= 1L << s.Layer;
                        for (long v = s.V0; v <= s.V1; v++)
                        {
                            for (long u = s.U0; u <= s.U1; u++)
                            {
                                if ((++step & 4095) == 0) _cancel.ThrowIfCancellationRequested();
                                ref int count = ref CollectionsMarshal.GetValueRefOrAddDefault(cells, Pack(s.Layer, v, u), out _);
                                if (++count <= ExchangeLimits.MaxDensity) continue;
                                Fail(item, $"dessin trop dense : plus de {ExchangeLimits.MaxDensity} éléments (broches, extrémités, segments) dans une même case de {size:0.##} mm");
                                return;
                            }
                        }
                    }
                }
                foreach (var (_, e) in folio)
                {
                    foreach (var (a, _, query) in Boxes(e))
                    {
                        if (!query) continue;
                        for (int layer = 0; layer < 64; layer++)
                            if ((layers & (1L << layer)) != 0 && SpatialCells.KeyAt(layer, a, size) is var k) work += cells.GetValueOrDefault(Pack(k.Layer, k.Across, k.Along));
                    }
                }
                if (work > ExchangeLimits.MaxNeighbours)
                {
                    Fail(0, "dessin trop dense : trop d'éléments superposés pour un calcul de potentiels borné");
                    return;
                }
            }

            static long Pack(int layer, long v, long u) => ((long)layer << 58) | ((v & 0x1FFF_FFFF) << 29) | (u & 0x1FFF_FFFF);

            void Fail(int item, string message)
            {
                _error = true;
                _items[item] = _items[item] with { Outcome = ItemOutcome.Error, Message = message };
            }
        }

        /// <summary>Inscriptions du moteur pour une entité : extrémités et segments d'un fil, broches d'un symbole (requête = point interrogé par le moteur).</summary>
        private IEnumerable<(Point2 A, Point2 B, bool Query)> Boxes(FolioEntity e)
        {
            if (e is Wire w)
            {
                var pts = w.Points;
                yield return (pts[0], pts[0], true);
                yield return (pts[^1], pts[^1], true);
                for (int k = 1; k < pts.Count; k++) yield return (pts[k - 1], pts[k], false);
                yield break;
            }
            if (e is not SymbolInstance s || _symbols.Find(s.SymbolKey) is not { } def) yield break;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cp in def.ConnectionPoints)
            {
                // mêmes broches que le moteur : identifiant non vide et unique, position finie
                if (string.IsNullOrEmpty(cp.Id) || !seen.Add(cp.Id) || !double.IsFinite(cp.Position.X) || !double.IsFinite(cp.Position.Y)) continue;
                var pos = s.Transform.Apply(cp.Position);
                yield return (pos, pos, true);
            }
        }

        private static string? Enum<T>(T v) where T : struct, System.Enum => System.Enum.IsDefined(v) ? null : $"valeur inconnue de {typeof(T).Name}";

        /// <summary>Calque réservé ou non conforme : calque « 0 » (l'élément est « converti »).</summary>
        private string? LayerNote(string layer)
        {
            if (layer == LayerTable.Default) return null;
            if (!_layers.TryGetValue(layer, out var note)) _layers[layer] = note = LayerTable.CheckName(layer) is { } bad ? $"calque ramené à « 0 » : {bad}" : null;
            return note;
        }

        private string LayerOf(string layer) => LayerNote(layer) == null ? layer : LayerTable.Default;

        private static string Cut(string s) => s.Length > ExchangeLimits.MaxId ? s[..ExchangeLimits.MaxId] + "…" : s;
    }
}
