using System.Globalization;
using System.Text;
using System.Xml;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Import.Adapters;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Résultat d'un export XML : <see cref="Notes"/> = ce qui n'est pas dans le périmètre du format (types et nombres) et ce que la relecture du fichier
/// par l'import ne reprendrait pas tel quel ; <see cref="HasLosses"/> : la relecture perd des éléments ou des relations (à annoncer avant d'écrire).
/// </summary>
public sealed record XmlExportResult(int Elements, IReadOnlyList<string> Notes, bool HasLosses = false);

/// <summary>
/// Écriture du XML d'échange version 1 : déterministe (ordre par identifiant), atomique, relu avant écriture — un fichier que LammeCAD refuserait n'est jamais écrit.
/// Périmètre : informations, folios, composants, symboles, fils, borniers, bornes, câbles, âmes, automates, cartes, voies et connexions calculées.
/// Le contenu généré, les formes, textes, calques, tableaux, implantations, cartouches et révisions ne sont pas exportés : comptés dans les notes.
/// </summary>
public static class XmlExchangeWriter
{
    /// <exception cref="InvalidDataException">Projet hors des bornes du format : rien n'est écrit.</exception>
    public static XmlExportResult Write(IReadOnlyCollection<Entity> entities, ISymbolCatalog symbols, IAtomicFileWriter writer, string path, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var (bytes, result) = Encode(entities, symbols);
        writer.Write(path, s => s.Write(bytes), overwrite);
        return result;
    }

    /// <summary>Contenu du fichier (UTF-8 sans BOM) et notes.</summary>
    public static (byte[] Bytes, XmlExportResult Result) Encode(IReadOnlyCollection<Entity> entities, ISymbolCatalog symbols)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(symbols);
        using var ms = new MemoryStream();
        XmlExportResult result;
        try
        {
            using var w = XmlWriter.Create(ms, new XmlWriterSettings
            {
                Encoding = new UTF8Encoding(false), Indent = true, IndentChars = " ", NewLineChars = "\n", NewLineHandling = NewLineHandling.Entitize, CheckCharacters = true,
            });
            result = new Body(w, entities, symbols).Run();
        }
        catch (ArgumentException ex) { throw new InvalidDataException("export impossible : texte non représentable en XML (caractère de contrôle) : " + ex.Message, ex); }
        ms.Position = 0;
        var check = XmlDataAdapter.Plan(ms, symbols, new Guid(1, 0, 0, new byte[8]), "export", CancellationToken.None);
        if (!check.IsOk) throw new InvalidDataException("export impossible : projet hors des limites du format : " + check.Error!.Items.First(i => i.Outcome == ItemOutcome.Error).Message);
        return (ms.ToArray(), V6Losses(ReadBack(result, check.Value!.Report), entities));
    }

    /// <summary>
    /// Réglages de bornier de l'ADR-0023 absents du format d'échange (ponts hors L1, rangs de pont, fils par côté, étages du bornier) :
    /// annoncés comme pertes.
    /// </summary>
    private static XmlExportResult V6Losses(XmlExportResult result, IEnumerable<Entity> entities)
    {
        var list = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
        int bridges = list.OfType<Terminal>().Count(t => t.Levels.Any(l => l.ExtraBridges.Count > 0));
        int capacity = list.OfType<Terminal>().Count(t => t.BridgeRanksLeft != 1 || t.BridgeRanksRight != 1 || t.MaxWiresPerSide != 0);
        int strips = list.OfType<TerminalStrip>().Count(s => (s.FirstLevel.Trim() is { Length: > 0 } f && f != "1") || s.LevelOrder != LevelOrder.PerTerminal);
        if (bridges + capacity + strips == 0) return result;
        var notes = result.Notes.ToList();
        if (bridges > 0) notes.Add($"perte : {bridges} borne(s) portent des ponts hors de l'emplacement gauche 1 (non exportés)");
        if (capacity > 0) notes.Add($"perte : {capacity} borne(s) ont des rangs de pont ou une limite de fils par côté (non exportés)");
        if (strips > 0) notes.Add($"perte : {strips} bornier(s) ont une numérotation d'étages propre (non exportée ; les noms d'étages le sont)");
        return result with { Notes = notes, HasLosses = true };
    }

    /// <summary>Ce que la relecture du fichier par l'import ne reprend pas tel quel : ajouté aux notes, avec un exemple par issue.</summary>
    private static XmlExportResult ReadBack(XmlExportResult result, ConversionReport report)
    {
        var notes = result.Notes.ToList();
        foreach (var outcome in new[] { ItemOutcome.Missing, ItemOutcome.Converted, ItemOutcome.Unrecognized })
        {
            var items = report.Items.Where(i => i.Outcome == outcome).ToList();
            if (items.Count == 0) continue;
            var word = outcome switch { ItemOutcome.Missing => "manquant(s)", ItemOutcome.Converted => "converti(s)", _ => "non reconnu(s)" };
            notes.Add($"relecture : {items.Count} élément(s) {word} à l'import, par exemple {items[0].Kind} « {items[0].SourceId} » : {items[0].Message}");
        }
        if (report.Lost.Count > 0) notes.Add($"relecture : {report.Lost.Count} relation(s) perdue(s) à l'import, par exemple {report.Lost[0].Kind} « {report.Lost[0].SourceId} » : {report.Lost[0].Message}");
        return result with { Notes = notes, HasLosses = report.HasLosses };
    }

    private sealed class Body
    {
        private readonly XmlWriter _w;
        private readonly List<Entity> _all;
        private readonly Dictionary<EntityId, Entity> _byId;
        private readonly ISymbolCatalog _symbols;
        private int _elements, _dropped;

        public Body(XmlWriter w, IReadOnlyCollection<Entity> entities, ISymbolCatalog symbols)
        {
            _w = w;
            _symbols = symbols;
            _all = entities.Where(e => InScope(e)).OrderBy(e => e.Id.Value).ToList();
            _byId = _all.ToDictionary(e => e.Id);
            var skipped = entities.Where(e => !InScope(e)).GroupBy(e => GeneratedContent.IsGenerated(e) ? "contenu généré" : e.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal);
            Notes = skipped.Select(g => $"{g.Key} × {g.Count()} non exporté").ToList();
        }

        private List<string> Notes { get; }

        private static bool InScope(Entity e) =>
            e is ProjectInfo or Folio or Component or SymbolInstance or Wire or TerminalStrip or Terminal or Cable or CableCore or PlcDevice or IoModule or IoPoint && !GeneratedContent.IsGenerated(e);

        public XmlExportResult Run()
        {
            _w.WriteStartDocument();
            _w.WriteStartElement(XmlDataAdapter.RootName, XmlDataAdapter.NamespaceUri);
            A("version", XmlDataAdapter.Version);
            var info = _all.OfType<ProjectInfo>().FirstOrDefault();
            Start("info");
            A("name", info?.Name ?? ""); A("client", info?.Client ?? ""); A("job", info?.Job ?? ""); A("standard", info?.Standard ?? "IEC"); A("language", info?.Language ?? "fr");
            End(info?.Settings ?? ValueMap.Empty);
            foreach (var f in _all.OfType<Folio>())
            {
                Start("folio", f.Id);
                A("name", f.Name); A("number", f.Number); A("title", f.Title); A("kind", f.Kind.ToString()); A("width", f.Width); A("height", f.Height); A("revision", f.Revision);
                A("gridSpacing", f.GridSpacing); A("columns", f.Columns); A("rows", f.Rows);
                End(f.Properties);
            }
            foreach (var c in _all.OfType<Component>())
            {
                Start("component", c.Id);
                A("tag", c.Tag); A("function", c.FunctionCode); A("article", c.ArticleRef);
                End(c.Attributes);
            }
            foreach (var s in _all.OfType<SymbolInstance>())
            {
                Start("placement", s.Id);
                A("folio", s.FolioId); A("symbol", s.SymbolKey); A("x", s.Position.X); A("y", s.Position.Y); A("rotation", (int)s.Rotation); B("mirror", s.Mirror); A("tag", s.Tag);
                A("component", s.ComponentId); A("layer", s.Layer); A("z", s.ZOrder);
                End(s.Attributes);
            }
            foreach (var x in _all.OfType<Wire>())
            {
                Start("wire", x.Id);
                A("folio", x.FolioId); A("type", x.WireType); A("number", x.Number); B("numberLocked", x.NumberLocked); A("color", x.Color); A("layer", x.Layer); A("z", x.ZOrder);
                foreach (var p in x.Points) { Start("point"); A("x", p.X); A("y", p.Y); End(); }
                End();
            }
            foreach (var s in _all.OfType<TerminalStrip>())
            {
                Start("strip", s.Id);
                A("tag", s.Tag); A("kind", s.Kind.ToString()); A("location", s.Location); A("description", s.Description); A("firstNumber", s.FirstNumber); A("gender", s.Gender.ToString());
                A("mate", Weak<TerminalStrip>(s.MateId));
                End(s.Attributes);
            }
            foreach (var t in _all.OfType<Terminal>())
            {
                Start("terminal", t.Id);
                A("strip", t.StripId); A("number", t.Number); B("numberLocked", t.NumberLocked); A("order", t.Order); A("kind", t.Kind.ToString()); B("reserved", t.Reserved); A("article", t.ArticleRef);
                foreach (var l in t.Levels) { Start("level"); A("name", l.Name); A("bridge", l.Bridge); A("jumper", l.Jumper); Link(l.Symbol, "placement", "pin"); End(); }
                End(t.Attributes);
            }
            foreach (var c in _all.OfType<Cable>())
            {
                Start("cable", c.Id);
                A("tag", c.Tag); A("reference", c.Reference); A("type", c.Type); A("coreCount", c.CoreCount); A("crossSection", c.CrossSection); B("protective", c.HasProtectiveCore); A("length", c.Length);
                A("from", CableEnd(c.From)); A("to", CableEnd(c.To));
                End(c.Attributes);
            }
            foreach (var k in _all.OfType<CableCore>())
            {
                Start("core", k.Id);
                A("cable", k.CableId); A("index", k.Index); A("color", k.Color); A("marking", k.Marking); A("crossSection", k.CrossSection); A("wire", Weak<Wire>(k.Wire));
                Link(k.From, "from", "fromPin"); Link(k.To, "to", "toPin");
                End();
            }
            foreach (var p in _all.OfType<PlcDevice>())
            {
                Start("plc", p.Id);
                A("tag", p.Tag); A("family", p.Family); A("manufacturer", p.Manufacturer); A("di", p.Addressing.DigitalInput); A("do", p.Addressing.DigitalOutput);
                A("ai", p.Addressing.AnalogInput); A("ao", p.Addressing.AnalogOutput); A("bitsPerByte", p.Addressing.BitsPerByte); A("analogBytes", p.Addressing.AnalogBytes);
                A("inputStart", p.InputStart); A("outputStart", p.OutputStart);
                End(p.Attributes);
            }
            foreach (var m in _all.OfType<IoModule>())
            {
                Start("module", m.Id);
                A("plc", m.PlcId); A("rack", m.Rack); A("slot", m.Slot); A("tag", m.Tag); A("template", m.TemplateKey); A("designation", m.Designation);
                if (m.InputStart is { } i) A("inputStart", i);
                if (m.OutputStart is { } o) A("outputStart", o);
                foreach (var b in m.Blocks) { Start("block"); A("type", b.Type.ToString()); A("count", b.Count); End(); }
                End();
            }
            foreach (var p in _all.OfType<IoPoint>())
            {
                Start("io", p.Id);
                A("module", p.ModuleId); A("type", p.Type.ToString()); A("channel", p.Channel); A("address", p.Address); B("addressLocked", p.AddressLocked); A("signal", p.Signal); A("comment", p.Comment);
                Link(p.Symbol, "placement", "pin");
                End();
            }
            int n = 0;
            foreach (var potential in new PotentialEngine(_symbols).Compute(_all.OfType<FolioEntity>()).Potentials)
            {
                var pins = potential.Members.Where(m => !m.IsWire).ToList();
                for (int i = 1; i < pins.Count; i++)
                {
                    Start("connection");
                    A("id", "c" + (++n).ToString(CultureInfo.InvariantCulture)); A("from", pins[i - 1].Entity); A("fromPin", pins[i - 1].Pin); A("to", pins[i].Entity); A("toPin", pins[i].Pin);
                    End();
                }
            }
            _w.WriteEndElement();
            _w.WriteEndDocument();
            if (_dropped > 0) Notes.Add($"lien vers un objet absent × {_dropped} non exporté");
            return new XmlExportResult(_elements, Notes);
        }

        private void Start(string name, EntityId? id = null)
        {
            _elements++;
            _w.WriteStartElement(name, XmlDataAdapter.NamespaceUri);
            if (id is { } i) A("id", i);
        }

        private void End() => _w.WriteEndElement();

        private void End(ValueMap attributes)
        {
            foreach (var (k, v) in attributes) { Start("attr"); A("name", k); A("value", v); End(); }
            End();
        }

        private void A(string name, string? value) { if (value != null) _w.WriteAttributeString(name, value); }
        private void A(string name, int value) => A(name, value.ToString(CultureInfo.InvariantCulture));
        private void A(string name, double value) => A(name, value.ToString("R", CultureInfo.InvariantCulture));
        private void A(string name, EntityId? value) => A(name, value?.ToString());
        private void B(string name, bool value) => A(name, value ? "true" : "false");

        /// <summary>Lien faible : une cible absente (ou non exportée) n'est pas écrite, elle est comptée.</summary>
        private EntityId? Weak<T>(EntityId? id) where T : Entity
        {
            if (id is not { } i || _byId.GetValueOrDefault(i) is T) return id;
            _dropped++;
            return null;
        }

        private EntityId? CableEnd(EntityId? id)
        {
            if (id is not { } i || _byId.GetValueOrDefault(i) is TerminalStrip or Component or PlcDevice) return id;
            _dropped++;
            return null;
        }

        private void Link(SymbolLink? link, string placement, string pin)
        {
            if (link == null || Weak<SymbolInstance>(link.Symbol) is not { } id) return;
            A(placement, id);
            A(pin, link.Pin);
        }
    }
}
