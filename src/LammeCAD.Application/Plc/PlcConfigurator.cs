using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Plc;

/// <summary>Ligne « carte » du configurateur : emplacement (0 = UC à E/S intégrées), référence, désignation, voies (« DI16 DO8 »).</summary>
public sealed class PlcCardRow
{
    public EntityId? ModuleId { get; init; }
    /// <summary>Châssis (0 = châssis principal, 1… = châssis d'extension).</summary>
    public int Rack { get; set; }
    public int Slot { get; set; }
    /// <summary>Position affichée : « emplacement » sur le châssis 0, sinon « châssis.emplacement ».</summary>
    public string Position => PlcConfigurator.PositionText(Rack, Slot);
    public string Reference { get; set; } = "";
    public string Designation { get; set; } = "";
    public string Channels { get; set; } = "";
}

/// <summary>Ligne « voie » : carte (emplacement), type, numéro, adresse calculée (lecture), mnémonique et commentaire saisis.</summary>
public sealed class PlcChannelRow
{
    public int Rack { get; init; }
    public required int Slot { get; init; }
    public required IoType Type { get; init; }
    public required int Channel { get; init; }
    public string Card { get; init; } = "";
    public string Name { get; init; } = "";
    public string Address { get; set; } = "";
    public string Mnemonic { get; set; } = "";
    public string Comment { get; set; } = "";
}

/// <summary>Ce qu'une référence a permis de retrouver (désignation, voies) et d'où.</summary>
public sealed record PlcCardLookup(string Designation, ValueList<IoBlock> Blocks, string Source);

/// <summary>
/// Configurateur d'automate (sans interface) : automate, cartes saisies par leur référence, mnémoniques des voies, puis génération du folio
/// de configuration et des folios de cartes. <see cref="Apply"/> écrit tout en UNE transaction (une étape d'annulation) ; une voie déjà
/// câblée garde son identifiant (liens et symboles conservés) tant que la carte garde son type et son numéro de voie.
/// </summary>
public sealed class PlcConfigurator
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly PlcTemplateLibrary _library;
    private readonly EntityId? _existing;
    /// <summary>Identifiant réservé d'un nouvel automate (aperçu et application identiques).</summary>
    private readonly EntityId _newId = EntityId.New();

    public PlcConfigurator(ProjectDocument doc, ISymbolCatalog symbols, Func<IArticleCatalog?> articles, PlcTemplateLibrary library, EntityId? plc = null)
    {
        _doc = doc; _symbols = symbols; _articles = articles; _library = library;
        if (plc is { } id && doc.Get<PlcDevice>(id) is { } p)
        {
            _existing = id;
            Tag = p.Tag; Manufacturer = p.Manufacturer; Family = p.Family; Format = p.Addressing;
            InputStart = p.InputStart; OutputStart = p.OutputStart;
            CpuReference = p.Attributes.TryGetValue(PlcConfiguration.CpuReferenceKey, out var r) ? r : "";
            foreach (var m in doc.All<IoModule>().Where(m => m.PlcId == id).OrderBy(m => m.Rack).ThenBy(m => m.Slot))
            {
                var pts = doc.All<IoPoint>().Where(x => x.ModuleId == m.Id).ToList();
                var blocks = m.Blocks.Count > 0 ? (IEnumerable<IoBlock>)m.Blocks : pts.GroupBy(x => x.Type).OrderBy(g => g.Key).Select(g => new IoBlock(g.Key, g.Count()));
                Cards.Add(new PlcCardRow { ModuleId = m.Id, Rack = m.Rack, Slot = m.Slot, Reference = m.ArticleRef ?? m.TemplateKey, Designation = m.Designation, Channels = PlcChannelSpec.Format(blocks) });
                foreach (var x in pts) _edits[(m.Rack, m.Slot, x.Type, x.Channel)] = (x.Signal, x.Comment);
            }
        }
        else
        {
            int n = 1;
            while (doc.All<PlcDevice>().Any(x => x.Tag.Trim() == $"A{n}")) n++;
            Tag = $"A{n}";
        }
        RefreshChannels();
    }

    private readonly Dictionary<(int Rack, int Slot, IoType Type, int Channel), (string Mnemonic, string Comment)> _edits = new();

    public bool IsNew => _existing == null;
    public EntityId? PlcId => _existing;
    public string Tag { get; set; }
    public string CpuReference { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Family { get; set; } = "";
    public PlcAddressFormat Format { get; set; } = PlcAddressFormat.Iec61131;
    public int InputStart { get; set; }
    public int OutputStart { get; set; }
    public List<PlcCardRow> Cards { get; } = new();
    public List<PlcChannelRow> Channels { get; } = new();

    /// <summary>« 3 » sur le châssis principal, « 1.3 » sur le châssis d'extension 1.</summary>
    public static string PositionText(int rack, int slot) =>
        rack == 0 ? slot.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{rack}.{slot}");

    /// <summary>Ajoute une carte à l'emplacement libre suivant et la complète par sa référence si elle est connue.</summary>
    public PlcCardRow AddCard(string reference = "")
    {
        int rack = Cards.Count == 0 ? 0 : Cards[^1].Rack;
        var row = new PlcCardRow { Rack = rack, Slot = Cards.Where(c => c.Rack == rack).Select(c => c.Slot + 1).DefaultIfEmpty(1).Max(), Reference = reference.Trim() };
        Cards.Add(row);
        Complete(row);
        return row;
    }

    /// <summary>
    /// Désignation et voies d'une référence : carte déjà utilisée dans le projet, article de la base (caractéristiques « Entrées TOR »…
    /// ou désignation « 16 entrées TOR »), modèle de carte de la bibliothèque (clé identique). Nul : inconnue, à saisir.
    /// </summary>
    public PlcCardLookup? Lookup(string reference)
    {
        var key = CatalogText.Key(reference);
        if (key.Length == 0) return null;
        if (_doc.All<IoModule>().FirstOrDefault(m => CatalogText.Key(m.ArticleRef) == key && m.Blocks.Count > 0) is { } used)
            return new PlcCardLookup(used.Designation, used.Blocks, "projet");
        if (_articles()?.Find(reference.Trim()) is { } a)
            return new PlcCardLookup(a.Designation.Trim(), PlcChannelSpec.FromArticle(a), "base d'articles");
        foreach (var f in _library.Files)
            if (f.Modules.FirstOrDefault(m => CatalogText.Key(m.Key) == key) is { } t) return new PlcCardLookup(t.Name, t.Blocks, "modèle " + f.Family);
        return null;
    }

    /// <summary>Complète désignation et voies vides d'une ligne depuis sa référence ; retourne la source, ou nul si la référence est inconnue.</summary>
    public string? Complete(PlcCardRow row)
    {
        if (Lookup(row.Reference) is not { } l) return null;
        if (row.Designation.Trim().Length == 0) row.Designation = l.Designation;
        if (row.Channels.Trim().Length == 0 && l.Blocks.Count > 0) row.Channels = PlcChannelSpec.Format(l.Blocks);
        return l.Source;
    }

    /// <summary>Recopie les mnémoniques saisis puis reconstruit la liste des voies depuis les cartes (saisies conservées par emplacement, type et numéro).</summary>
    public void RefreshChannels()
    {
        foreach (var c in Channels) _edits[(c.Rack, c.Slot, c.Type, c.Channel)] = (c.Mnemonic, c.Comment);
        Channels.Clear();
        foreach (var card in Cards.OrderBy(c => c.Rack).ThenBy(c => c.Slot))
        {
            var blocks = PlcChannelSpec.Parse(card.Channels, out var err);
            if (err != null) continue;
            var next = new Dictionary<IoType, int>();
            foreach (var b in blocks)
                for (int i = 0; i < b.Count; i++)
                {
                    int ch = next.GetValueOrDefault(b.Type);
                    next[b.Type] = ch + 1;
                    var e = _edits.GetValueOrDefault((card.Rack, card.Slot, b.Type, ch));
                    Channels.Add(new PlcChannelRow
                    {
                        Rack = card.Rack, Slot = card.Slot, Type = b.Type, Channel = ch, Card = $"{card.Position} {card.Reference}".Trim(),
                        Name = PlcCardFolios.ChannelName(new IoPoint { Id = default, ModuleId = default, Type = b.Type, Channel = ch }),
                        Mnemonic = e.Mnemonic ?? "", Comment = e.Comment ?? "",
                    });
                }
        }
        foreach (var (c, addr) in Channels.Zip(Addresses())) c.Address = addr;
    }

    /// <summary>Première erreur de saisie, ou nul.</summary>
    public string? Error
    {
        get
        {
            var tag = Tag?.Trim() ?? "";
            if (tag.Length == 0) return Text.Get("plccfg.err.tag");
            if (_doc.All<PlcDevice>().Any(p => p.Tag.Trim() == tag && p.Id != _existing)) return Text.Format("plccfg.err.exists", tag);
            if (InputStart is < 0 or > 1_000_000 || OutputStart is < 0 or > 1_000_000) return Text.Get("plccfg.err.start");
            if (Format.Error() is { } f) return Text.Format("plccfg.err.format", f);
            if (Cards.Count == 0) return Text.Get("plccfg.err.nocard");
            foreach (var c in Cards)
            {
                if (c.Rack is < 0 or > PlcEditPlans.MaxPosition) return Text.Format("plccfg.err.rack", c.Rack, PlcEditPlans.MaxPosition);
                if (c.Slot is < 0 or > PlcEditPlans.MaxPosition) return Text.Format("plccfg.err.slot", c.Slot, PlcEditPlans.MaxPosition);
                PlcChannelSpec.Parse(c.Channels, out var err);
                if (err != null) return Text.Format("plccfg.err.channels", c.Position, err);
            }
            if (Cards.GroupBy(c => (c.Rack, c.Slot)).FirstOrDefault(g => g.Count() > 1) is { } dup)
                return Text.Format("plccfg.err.slottwice", PositionText(dup.Key.Rack, dup.Key.Slot));
            if (Channels.GroupBy(c => c.Mnemonic.Trim()).FirstOrDefault(g => g.Key.Length > 0 && g.Count() > 1) is { } twice)
                return Text.Format("plccfg.err.mntwice", twice.Key);
            return null;
        }
    }

    private IEnumerable<string> Addresses()
    {
        var final = Build(out _).Final;
        var byKey = final.Values.OfType<IoPoint>().Join(final.Values.OfType<IoModule>(), p => p.ModuleId, m => m.Id, (p, m) => (m.Rack, m.Slot, p.Type, p.Channel, p.Address))
            .ToDictionary(x => (x.Rack, x.Slot, x.Type, x.Channel), x => x.Address);
        return Channels.Select(c => byKey.GetValueOrDefault((c.Rack, c.Slot, c.Type, c.Channel)) ?? "");
    }

    private sealed record Result(Dictionary<EntityId, Entity> Final, EntityId Plc);

    /// <summary>État du projet après configuration, adressage et génération des folios (rien n'est écrit).</summary>
    private Result Build(out string? error)
    {
        error = Error;
        var all = _doc.Entities.ToDictionary(e => e.Id);
        var plcId = _existing ?? _newId;
        var before = all.GetValueOrDefault(plcId) as PlcDevice;
        var plc = (before ?? new PlcDevice { Id = plcId }) with
        {
            Tag = Tag.Trim(), Manufacturer = Manufacturer.Trim(), Family = Family.Trim(), Addressing = Format,
            InputStart = InputStart, OutputStart = OutputStart,
            Attributes = (CpuReference.Trim().Length > 0
                ? (before?.Attributes ?? ValueMap.Empty).With(PlcConfiguration.CpuReferenceKey, CpuReference.Trim())
                : (before?.Attributes ?? ValueMap.Empty).Without(PlcConfiguration.CpuReferenceKey)).With(PlcConfiguration.ManagedKey, "1"),
        };
        all[plcId] = plc;

        var keep = Cards.Where(c => c.ModuleId != null).Select(c => c.ModuleId!.Value).ToHashSet();
        foreach (var m in all.Values.OfType<IoModule>().Where(m => m.PlcId == plcId && !keep.Contains(m.Id)).ToList())
        {
            foreach (var p in all.Values.OfType<IoPoint>().Where(p => p.ModuleId == m.Id).ToList()) all.Remove(p.Id);
            all.Remove(m.Id);
        }
        var mnemonics = Channels.ToDictionary(c => (c.Rack, c.Slot, c.Type, c.Channel));
        foreach (var card in Cards)
        {
            var blocks = PlcChannelSpec.Parse(card.Channels, out var err);
            if (err != null) continue;
            var module = (card.ModuleId is { } mid && all.GetValueOrDefault(mid) is IoModule ex ? ex : new IoModule { Id = EntityId.New(), PlcId = plcId }) with
            {
                Rack = card.Rack, Slot = card.Slot, ArticleRef = card.Reference.Trim().Length > 0 ? card.Reference.Trim() : null,
                Designation = card.Designation.Trim(), Blocks = blocks,
                TemplateKey = card.ModuleId is { } k2 && all.GetValueOrDefault(k2) is IoModule old ? old.TemplateKey : "",
            };
            all[module.Id] = module;
            var existing = all.Values.OfType<IoPoint>().Where(p => p.ModuleId == module.Id).GroupBy(p => (p.Type, p.Channel)).ToDictionary(g => g.Key, g => g.First());
            var wanted = new HashSet<(IoType, int)>();
            var next = new Dictionary<IoType, int>();
            foreach (var b in blocks)
                for (int i = 0; i < b.Count; i++)
                {
                    int ch = next.GetValueOrDefault(b.Type);
                    next[b.Type] = ch + 1;
                    wanted.Add((b.Type, ch));
                    var p = existing.GetValueOrDefault((b.Type, ch)) ?? new IoPoint { Id = EntityId.New(), ModuleId = module.Id, Type = b.Type, Channel = ch };
                    if (mnemonics.GetValueOrDefault((card.Rack, card.Slot, b.Type, ch)) is { } row) p = p with { Signal = row.Mnemonic.Trim(), Comment = row.Comment.Trim() };
                    all[p.Id] = p;
                }
            foreach (var (key, p) in existing) if (!wanted.Contains(key)) all.Remove(p.Id);
        }

        var plan = PlcAddressing.Plan(all.Values, _symbols);
        foreach (var e in plan.ApplyTo(all.Values.ToList()).OfType<IoPoint>()) all[e.Id] = e;
        var folios = PlcCardFolios.Plan(all.Values, plcId);
        foreach (var id in folios.Removed) all.Remove(id);
        foreach (var e in folios.Added.Concat(folios.Updated)) all[e.Id] = e;
        return new Result(all, plcId);
    }

    /// <summary>Applique la configuration et génère les folios en UNE transaction ; retourne l'automate.</summary>
    public PlcDevice Apply()
    {
        RefreshChannels();
        var r = Build(out var error);
        if (error != null) throw new InvalidOperationException(error);
        var plcId = r.Plc;

        var before = _doc.Entities.ToDictionary(e => e.Id);
        var after = r.Final;
        static int Rank(Entity e) => e switch { Folio => 0, PlcDevice => 1, IoModule => 2, FolioEntity => 3, IoPoint => 4, _ => 5 };
        using var tx = _doc.Begin(Text.Get("plccfg.title"));
        foreach (var e in before.Values.Where(e => !after.ContainsKey(e.Id)).OrderByDescending(Rank)) tx.Remove(e.Id);
        foreach (var e in after.Values.Where(e => !before.ContainsKey(e.Id)).OrderBy(Rank)) tx.Add(e);
        foreach (var e in after.Values.Where(e => before.TryGetValue(e.Id, out var b) && !b.Equals(e)).OrderBy(Rank)) tx.Update(e);
        tx.Commit();
        return _doc.Get<PlcDevice>(plcId)!;
    }
}
