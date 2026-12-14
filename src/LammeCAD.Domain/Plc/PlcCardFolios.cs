using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

/// <summary>
/// Folios d'automate dessinés (configurateur) : un folio de configuration (châssis + tableau des cartes) puis, par carte, des folios
/// de voies (16 au plus par folio). Chaque voie qui porte un mnémonique reçoit un symbole de voie (une broche côté terrain) lié à la voie :
/// on y raccorde capteurs et actionneurs. Régénération idempotente sur le calque <see cref="LayerOf"/> : le câblage ajouté par
/// l'utilisateur (autre calque) est conservé, un folio qui en porte n'est jamais supprimé.
/// Les symboles de voie ne sont PAS du contenu généré : posés sur le calque courant « 0 » et marqués <see cref="OwnerKey"/>, ils sont
/// vus par la vérification, les rapports et la recherche, et l'utilisateur peut les déplacer (position conservée tant que la voie reste sur le même folio).
/// </summary>
public static class PlcCardFolios
{
    public const string InputSymbol = "iec.elec.plc_channel_in", OutputSymbol = "iec.elec.plc_channel_out";
    public const int ChannelsPerFolio = 16;
    /// <summary>Pas des colonnes de voies, abscisse de la première, ordonnées du cadre de carte et de la broche (mm, folio A3).</summary>
    public const double Pitch = 20, FirstX = 60, FrameTop = 175, FrameBottom = 205, PinY = 170, SymbolY = 180;
    private const int MaxRackColumns = 11;
    // repère « A1 » porté par le cadre de carte : pas répété sur chaque voie
    private static readonly ValueMap HiddenTag = ValueMap.Empty.With(LammeCAD.Domain.Drawing.DrawPlacement.HideTagKey, "1");

    /// <summary>Attribut d'un symbole de voie : identifiant de l'automate qui l'a posé (le configurateur le gère, l'ajoute et le retire).</summary>
    public const string OwnerKey = "plc.channel.owner";

    /// <summary>Calque des symboles de voie : calque utilisateur par défaut.</summary>
    public const string SymbolLayer = "0";

    /// <summary>Vrai si <paramref name="s"/> est un symbole de voie posé pour l'automate <paramref name="plc"/> (ancien calque généré compris).</summary>
    public static bool IsChannelSymbolOf(SymbolInstance s, EntityId plc) =>
        s.Layer == LayerOf(plc) || (s.Attributes.TryGetValue(OwnerKey, out var o) && o == plc.ToString());

    public static string LayerOf(EntityId plc) => $"gen.plccards.{plc}";

    /// <summary>Propriétaire des identifiants dérivés (distinct de celui des folios « liste d'E/S » du même automate).</summary>
    public static EntityId OwnerOf(EntityId plc) => DerivedId.Of(plc, "cards");

    /// <summary>Identifiant stable du symbole de la voie <paramref name="point"/>.</summary>
    public static EntityId ChannelSymbolId(EntityId plc, EntityId point) => DerivedId.Of(OwnerOf(plc), $"ch/{point}");

    public static string ChannelName(IoPoint p) => p.Type switch
    {
        IoType.DI => "I", IoType.DO => "Q", IoType.AI => "IW", _ => "QW",
    } + p.Channel.ToString(CultureInfo.InvariantCulture);

    /// <summary>Repère de carte affiché : repère saisi, sinon « automate.emplacement » (châssis 0) ou « automate.châssis.emplacement ».</summary>
    public static string CardTag(PlcDevice plc, IoModule m) => m.Tag.Trim().Length > 0 ? m.Tag.Trim()
        : m.Rack == 0 ? string.Create(CultureInfo.InvariantCulture, $"{plc.Tag}.{m.Slot}") : string.Create(CultureInfo.InvariantCulture, $"{plc.Tag}.{m.Rack}.{m.Slot}");

    /// <summary>Plan des folios (ajouts, mises à jour, retraits) y compris les liens voie → symbole à poser ou à lever.</summary>
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId plcId, GeneratedFolioOptions? options = null)
    {
        var all = Snapshot.Index(entities);
        var owner = OwnerOf(plcId);
        var b = new PageBuilder(owner, LayerOf(plcId), FolioKind.Plc, options ?? new GeneratedFolioOptions());
        b.TitlesLike(t => t.StartsWith("Automate ", StringComparison.Ordinal) && (t.Contains(" — Configuration", StringComparison.Ordinal) || t.Contains(" — Carte ", StringComparison.Ordinal)));
        if (all.GetValueOrDefault(plcId) is not PlcDevice plc) return b.Diff(all);

        var modules = all.Values.OfType<IoModule>().Where(m => m.PlcId == plcId).OrderBy(m => m.Rack).ThenBy(m => m.Slot).ThenBy(m => m.Id.Value).ToList();
        var pointsOf = all.Values.OfType<IoPoint>().GroupBy(p => p.ModuleId)
            .ToDictionary(g => g.Key, g => g.OrderBy(p => p.Type).ThenBy(p => p.Channel).ThenBy(p => p.Id.Value).ToList());
        List<IoPoint> Points(IoModule m) => pointsOf.GetValueOrDefault(m.Id) ?? new List<IoPoint>();

        Configuration(b, plc, modules, Points);
        var links = new List<Entity>();
        var symbols = new List<SymbolInstance>();
        foreach (var m in modules) Card(b, all, plc, m, Points(m), links, symbols);
        return Merge(b, all, plcId, symbols, links);
    }

    /// <summary>Retire tous les symboles de voie de l'automate (automate supprimé) et ses folios dessinés sans contenu utilisateur.</summary>
    public static GeneratedFolioPlan PlanRemoval(IEnumerable<Entity> entities, EntityId plcId)
    {
        var all = Snapshot.Index(entities);
        var b = new PageBuilder(OwnerOf(plcId), LayerOf(plcId), FolioKind.Plc, new GeneratedFolioOptions());
        var unlinks = all.Values.OfType<IoPoint>().Where(p => p.Symbol is { } l && all.GetValueOrDefault(l.Symbol) is SymbolInstance s && IsChannelSymbolOf(s, plcId))
            .Select(p => (Entity)(p with { Symbol = null })).ToList();
        return Merge(b, all, plcId, new List<SymbolInstance>(), unlinks);
    }

    /// <summary>
    /// Symboles voulus (hors calque généré) fusionnés à l'existant : un symbole resté sur son folio garde position et calque ; les symboles
    /// de l'automate qui ne sont plus voulus sont retirés avant le diff des folios, pour qu'une page vidée puisse disparaître.
    /// </summary>
    private static GeneratedFolioPlan Merge(PageBuilder b, Dictionary<EntityId, Entity> all, EntityId plcId, List<SymbolInstance> wanted, List<Entity> links)
    {
        var ours = all.Values.OfType<SymbolInstance>().Where(s => IsChannelSymbolOf(s, plcId)).ToDictionary(s => s.Id);
        var after = new Dictionary<EntityId, Entity>(all);
        var added = new List<Entity>();
        var updated = new List<Entity>();
        foreach (var w in wanted)
        {
            SymbolInstance next = all.GetValueOrDefault(w.Id) is SymbolInstance ex
                ? (ex.FolioId == w.FolioId && ex.Layer != LayerOf(plcId)
                    ? ex with { SymbolKey = w.SymbolKey, Tag = w.Tag, Attributes = Merged(ex.Attributes, w.Attributes) }
                    : ex with { FolioId = w.FolioId, Position = w.Position, Layer = SymbolLayer, SymbolKey = w.SymbolKey, Tag = w.Tag, Attributes = Merged(ex.Attributes, w.Attributes) })
                : w;
            if (!all.ContainsKey(w.Id)) added.Add(next);
            else if (!all[w.Id].Equals(next)) updated.Add(next);
            after[w.Id] = next;
        }
        var keep = wanted.Select(w => w.Id).ToHashSet();
        var gone = ours.Keys.Where(id => !keep.Contains(id)).OrderBy(id => id.Value).ToList();
        foreach (var id in gone) after.Remove(id);
        var diff = b.Diff(after);
        return new GeneratedFolioPlan(diff.Added.Concat(added).ToValueList(), diff.Updated.Concat(updated).Concat(links).ToValueList(),
            gone.Concat(diff.Removed).Distinct().ToValueList());
    }

    private static ValueMap Merged(ValueMap existing, ValueMap wanted)
    {
        var m = existing;
        foreach (var (k, v) in wanted) m = m.With(k, v);
        return m;
    }

    private static string Reference(IoModule m) => m.ArticleRef?.Trim() ?? "";

    private static string Range(PlcDevice plc, IEnumerable<IoPoint> pts)
    {
        var parts = pts.Where(p => p.Address.Length > 0).GroupBy(p => p.Type).OrderBy(g => g.Key)
            .Select(g => g.Count() == 1 ? g.First().Address : $"{g.First().Address} … {g.Last().Address}");
        return string.Join("  ", parts);
    }

    private static void Configuration(PageBuilder b, PlcDevice plc, List<IoModule> modules, Func<IoModule, List<IoPoint>> points)
    {
        double m0 = FolioFrame.InnerMargin;
        var f = b.NewPage($"{plc.Tag} configuration", $"Automate {plc.Tag} — Configuration");
        string cpu = plc.Attributes.TryGetValue(PlcConfiguration.CpuReferenceKey, out var r) ? r.Trim() : "";
        b.Text(f, "h", "title", m0 + 5, m0 + 8, $"Automate {plc.Tag}{(cpu.Length > 0 ? "  —  " + cpu : "")}", 5);
        b.Text(f, "h", "sub", m0 + 5, m0 + 15, $"{plc.Manufacturer} {plc.Family}  ·  adressage {plc.Addressing.DigitalInput.Replace("{B}", "0").Replace("{b}", "0")}…".Trim(), 2.5);

        // châssis : l'UC puis une case par carte, 11 par rangée
        var boxes = new List<(string Slot, string Kind, string Ref, string Slotted)>
        {
            ("UC", "CPU", cpu, ""),
        };
        foreach (var m in modules)
            boxes.Add((m.Rack == 0 ? m.Slot.ToString(CultureInfo.InvariantCulture) : $"{m.Rack}.{m.Slot}", Kind(m, points(m)), Reference(m), CardTag(plc, m)));
        const double bw = 30, bh = 62, top = 40;
        for (int i = 0; i < boxes.Count; i++)
        {
            int row = i / MaxRackColumns, col = i % MaxRackColumns;
            double x = m0 + 10 + (col * (bw + 2)), y = top + (row * (bh + 12));
            var (slot, kind, reference, tag) = boxes[i];
            var s = $"rack{i}";
            b.Shape(f, s, "box", ShapeKind.Rect, i == 0 ? new Stroke(0.5) : new Stroke(0.35), false, new Point2(x, y), new Point2(x + bw, y + bh));
            b.Shape(f, s, "head", ShapeKind.Line, 0, false, new Point2(x, y + 8), new Point2(x + bw, y + 8));
            b.Text(f, s, "slot", x + (bw / 2), y + 4, slot, 3, TextAnchor.Center);
            b.Text(f, s, "kind", x + (bw / 2), y + 13, kind, 2.5, TextAnchor.Center);
            b.Text(f, s, "tag", x + (bw / 2), y + 19, tag, 2.2, TextAnchor.Center);
            b.Text(f, s, "ref", x + (bw / 2), y + bh - 3, Clip(reference, 22), 2.2, TextAnchor.MiddleLeft, 270);
        }

        // tableau des cartes
        int rows = ((boxes.Count - 1) / MaxRackColumns) + 1;
        double ty = top + (rows * (bh + 12)) + 6, x0 = m0 + 10, w = Math.Min(b.UsableWidth - 20, 370);
        var heads = new[] { ("Empl.", 0.0), ("Repère", 0.07), ("Référence", 0.17), ("Désignation", 0.36), ("Voies", 0.66), ("Adresses", 0.78) };
        double X(double fr) => x0 + (fr * w);
        for (int c = 0; c < heads.Length; c++) b.Text(f, "t", $"h{c}", X(heads[c].Item2) + 1, ty, heads[c].Item1, 2.5);
        b.Shape(f, "t", "rule", ShapeKind.Line, 0, false, new Point2(x0, ty + 3), new Point2(x0 + w, ty + 3));
        int maxRows = (int)Math.Max(1, Math.Floor((b.Options.Height - m0 - 45 - (ty + 5)) / 5.5));
        for (int i = 0; i < modules.Count && i < maxRows; i++)
        {
            var m = modules[i];
            double y = ty + 7 + (i * 5.5);
            var s = $"r{i}";
            b.Text(f, s, "slot", X(0) + 1, y, m.Rack == 0 ? m.Slot.ToString(CultureInfo.InvariantCulture) : $"{m.Rack}.{m.Slot}");
            b.Text(f, s, "tag", X(0.07) + 1, y, CardTag(plc, m));
            b.Text(f, s, "ref", X(0.17) + 1, y, Clip(Reference(m), 30));
            b.Text(f, s, "des", X(0.36) + 1, y, Clip(m.Designation.Trim(), 48));
            b.Text(f, s, "ch", X(0.66) + 1, y, PlcChannelSpec.Format(Blocks(m, points(m))));
            b.Text(f, s, "addr", X(0.78) + 1, y, Clip(Range(plc, points(m)), 40));
        }
        if (modules.Count > maxRows) b.Text(f, "t", "more", x0 + 1, ty + 7 + (maxRows * 5.5), $"… {modules.Count - maxRows} carte(s) de plus : voir les folios de cartes", 2.5);
    }

    private static IEnumerable<IoBlock> Blocks(IoModule m, List<IoPoint> pts) =>
        m.Blocks.Count > 0 ? m.Blocks : pts.GroupBy(p => p.Type).OrderBy(g => g.Key).Select(g => new IoBlock(g.Key, g.Count()));

    private static string Kind(IoModule m, List<IoPoint> pts)
    {
        var s = PlcChannelSpec.Format(Blocks(m, pts));
        return s.Length > 0 ? s : "—";
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : string.Concat(s.AsSpan(0, max - 1), "…");

    private static void Card(PageBuilder b, Dictionary<EntityId, Entity> all, PlcDevice plc, IoModule m, List<IoPoint> pts, List<Entity> links, List<SymbolInstance> symbols)
    {
        double m0 = FolioFrame.InnerMargin;
        int pages = Math.Max(1, ((pts.Count - 1) / ChannelsPerFolio) + 1);
        string tag = CardTag(plc, m), reference = Reference(m), name = m.Designation.Trim();
        string slot = m.Rack == 0 ? m.Slot.ToString(CultureInfo.InvariantCulture) : $"{m.Rack}.{m.Slot}";
        for (int page = 0; page < pages; page++)
        {
            string suffix = pages > 1 ? $" ({page + 1}/{pages})" : "";
            string label = reference.Length > 0 ? reference : name.Length > 0 ? name : PlcChannelSpec.Format(Blocks(m, pts));
            var f = b.NewPage($"{tag}{suffix}", $"Automate {plc.Tag} — Carte {slot}{(label.Length > 0 ? " : " + label : "")}{suffix}");
            b.Text(f, "h", "title", m0 + 5, m0 + 8, $"Carte {tag}  —  emplacement {slot}{suffix}", 5);
            b.Text(f, "h", "sub", m0 + 5, m0 + 15, string.Join("  ·  ", new[] { reference, name, PlcChannelSpec.Format(Blocks(m, pts)) }.Where(s => s.Length > 0)), 2.5);
            var chunk = pts.Skip(page * ChannelsPerFolio).Take(ChannelsPerFolio).ToList();
            var commons = Commons(chunk);
            double right = FirstX + (Math.Max(chunk.Count, 1) - 1 + commons.Count) * Pitch + 12;
            b.Shape(f, "card", "frame", ShapeKind.Rect, new Stroke(0.5), false, new Point2(FirstX - 15, FrameTop), new Point2(right, FrameBottom));
            b.Text(f, "card", "tag", FirstX - 13, FrameBottom + 5, $"-{tag}  {reference}".TrimEnd(), 3);
            b.Text(f, "card", "plc", FirstX - 13, FrameBottom + 10, $"Automate {plc.Tag}", 2.2);
            if (chunk.Count == 0) b.Text(f, "card", "empty", FirstX - 10, (FrameTop + FrameBottom) / 2, "aucune voie (alimentation, communication…)", 2.5);
            for (int i = 0; i < chunk.Count; i++)
                Channel(b, all, plc, f, chunk[i], FirstX + (i * Pitch), $"c{i}", links, symbols);
            for (int k = 0; k < commons.Count; k++)
                Common(b, f, commons[k], FirstX + ((Math.Max(chunk.Count, 1) + k) * Pitch), $"k{k}");
        }
    }

    /// <summary>
    /// Bornes communes d'une page de carte, après les voies : « M » (commun des entrées TOR, logique positive) si la page porte des entrées
    /// TOR, « L+ » et « M » (alimentation des sorties) si elle porte des sorties TOR, « M ana » si elle porte des voies analogiques.
    /// Repérage générique IEC 61131-2 ; le brochage réel dépend de la carte (notice du fabricant).
    /// </summary>
    public static IReadOnlyList<(string Name, string Role)> Commons(IReadOnlyCollection<IoPoint> page)
    {
        var list = new List<(string, string)>();
        if (page.Any(p => p.Type == IoType.DI)) list.Add(("M", "commun entrées"));
        if (page.Any(p => p.Type == IoType.DO)) { list.Add(("L+", "alim. sorties")); list.Add(("M", "0 V sorties")); }
        if (page.Any(p => p.Type is IoType.AI or IoType.AO)) list.Add(("M ana", "commun analog."));
        return list;
    }

    private static void Common(PageBuilder b, EntityId f, (string Name, string Role) c, double x, string s)
    {
        b.Shape(f, s, "pin", ShapeKind.Line, new Stroke(0.35), false, new Point2(x, FrameTop), new Point2(x, PinY));
        b.Shape(f, s, "dot", ShapeKind.Circle, 0.8, false, new Point2(x, PinY));
        b.Text(f, s, "name", x, SymbolY, c.Name, 2.5, TextAnchor.Center);
        b.Text(f, s, "role", x - 2.5, PinY - 3, c.Role, 2.2, TextAnchor.MiddleLeft, 270, 0xFF505050);
    }

    private static void Channel(PageBuilder b, Dictionary<EntityId, Entity> all, PlcDevice plc, EntityId f, IoPoint p, double x, string s, List<Entity> links, List<SymbolInstance> symbols)
    {
        var symId = ChannelSymbolId(plc.Id, p.Id);
        string mnemonic = p.Signal.Trim();
        // une voie liée par l'utilisateur à un autre symbole garde ce lien : pas de second symbole
        bool linkedElsewhere = p.Symbol is { } l && l.Symbol != symId && all.ContainsKey(l.Symbol);
        bool input = PlcAddressFormat.IsInput(p.Type);
        if (mnemonic.Length > 0 && !linkedElsewhere)
        {
            symbols.Add(new SymbolInstance
            {
                Id = symId, FolioId = f, Layer = SymbolLayer, SymbolKey = input ? InputSymbol : OutputSymbol, Position = new Point2(x, SymbolY), Tag = plc.Tag,
                Attributes = HiddenTag.With(OwnerKey, plc.Id.ToString()),
            });
            var link = new SymbolLink(symId, "1");
            if (p.Symbol != link) links.Add(p with { Symbol = link });
        }
        else
        {
            if (p.Symbol is { } old && old.Symbol == symId) links.Add(p with { Symbol = null });
            b.Shape(f, s, "box", ShapeKind.Rect, new Stroke(0.25, 0xFF8C8C8C, DashStyle.Dash), false, new Point2(x - 6, SymbolY - 4), new Point2(x + 6, SymbolY + 4));
        }
        b.Text(f, s, "ch", x, SymbolY, ChannelName(p), 2.2, TextAnchor.Center);
        b.Text(f, s, "addr", x, SymbolY + 9, p.Address.Length > 0 ? p.Address : "?", 2.2, TextAnchor.Center);
        if (mnemonic.Length > 0) b.Text(f, s, "mn", x - 2.5, PinY - 3, Clip(mnemonic, 32), 2.5, TextAnchor.MiddleLeft, 270);
        else if (linkedElsewhere) b.Text(f, s, "mn", x - 2.5, PinY - 3, "→ symbole du schéma", 2.2, TextAnchor.MiddleLeft, 270, 0xFF6E6E6E);
        else b.Text(f, s, "mn", x - 2.5, PinY - 3, "réserve", 2.2, TextAnchor.MiddleLeft, 270, 0xFF8C8C8C);
        if (p.Comment.Trim().Length > 0) b.Text(f, s, "cm", x + 3, PinY - 3, Clip(p.Comment.Trim(), 40), 2, TextAnchor.MiddleLeft, 270, 0xFF505050);
    }
}

/// <summary>Clés d'attributs posées par le configurateur d'automate.</summary>
public static class PlcConfiguration
{
    /// <summary>Attribut de <see cref="PlcDevice"/> : référence commerciale de l'unité centrale.</summary>
    public const string CpuReferenceKey = "cpu.ref";

    /// <summary>Attribut de <see cref="PlcDevice"/> : automate géré par le configurateur ; une voie sans mnémonique y est une réserve voulue, pas une anomalie.</summary>
    public const string ManagedKey = "plc.configurator";

    public static bool IsManaged(PlcDevice? plc) => plc != null && plc.Attributes.TryGetValue(ManagedKey, out var v) && v == "1";
}
