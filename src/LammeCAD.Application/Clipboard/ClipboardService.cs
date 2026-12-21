using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Clipboard;

/// <summary>
/// Accès au presse-papiers du système (implémenté par l'interface : WPF <c>Clipboard</c>). Le contenu lu est une entrée non fiable.
/// </summary>
public interface IClipboardPort
{
    /// <summary>Écrit le fragment (format <see cref="ClipboardCodec.FormatName"/>) et le texte joint ; faux si l'écriture a échoué.</summary>
    bool Write(byte[] fragment, string text);

    /// <summary>Octets du format <see cref="ClipboardCodec.FormatName"/>, nul s'il est absent ou illisible.</summary>
    byte[]? Read();
}

/// <summary>Résultat d'un collage ; <see cref="Ok"/> faux = refus, document inchangé, aucun <c>ChangeSet</c>.</summary>
public sealed record PasteResult(bool Ok, string Message, IReadOnlyList<EntityId> Pasted, IReadOnlyList<(string Old, string New)> Renamed,
    int LostLinks, IReadOnlyList<string> Warnings)
{
    public static PasteResult Refused(string message) => new(false, message, Array.Empty<EntityId>(), Array.Empty<(string, string)>(), 0, Array.Empty<string>());
}

/// <summary>
/// Couper, copier, coller, coller en place, dupliquer (spec P12 § 3-4, ADR-0016). Chaque opération qui modifie le document = une
/// transaction ; un refus ne laisse aucun <c>ChangeSet</c> et ne touche pas le presse-papiers.
/// </summary>
public sealed class ClipboardService
{
    /// <summary>Préfixe des repères provisoires des équipements en conflit (jamais validé dans le document).</summary>
    private const string Placeholder = "⁠paste⁠";

    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly TaggingService _tagging;
    private readonly IClipboardPort _port;

    public ClipboardService(ProjectDocument doc, ISymbolCatalog catalog, TaggingService tagging, IClipboardPort port)
    {
        _doc = doc; _catalog = catalog; _tagging = tagging; _port = port;
    }

    /// <summary>Dernière copie (même objet que le fragment décodé) ; utilisée quand le presse-papiers porte son jeton.</summary>
    public ClipboardFragment? Internal { get; private set; }

    // ---------- copie ----------

    /// <summary>Fragment de la sélection du folio, ou motif du refus (rien de copiable, contenu généré, limites du format).</summary>
    public Result<ClipboardFragment, string> CreateFragment(EntityId folioId, IEnumerable<EntityId> ids)
    {
        var folio = _doc.Get<Folio>(folioId);
        var selected = ids.Select(_doc.Get).OfType<FolioEntity>().Where(e => e.FolioId == folioId).ToList();
        if (selected.Any(GeneratedContent.IsGenerated)) return Result<ClipboardFragment, string>.Fail(Text.Get("p12.copy.generated"));
        var f = ClipboardFragment.Create(selected, id => _doc.Get<Component>(id), _catalog, folio?.GridSpacing ?? 0, _doc.Info?.Id.ToString() ?? "", Guid.NewGuid());
        if (f.Items.Count == 0) return Result<ClipboardFragment, string>.Fail(Text.Get("p12.copy.nothing"));
        if (f.Items.Count > ClipboardCodec.MaxItems || f.Components.Count > ClipboardCodec.MaxComponents)
            return Result<ClipboardFragment, string>.Fail(Text.Format("p12.copy.toolarge", f.Items.Count, f.Components.Count));
        return Result<ClipboardFragment, string>.Ok(f);
    }

    /// <summary>Copie : aucun changement du document. Retourne le motif d'un refus, nul si copié.</summary>
    public string? Copy(EntityId folioId, IEnumerable<EntityId> ids)
    {
        var r = CreateFragment(folioId, ids);
        if (!r.IsOk) return r.Error;
        return Publish(r.Value!);
    }

    private string? Publish(ClipboardFragment f)
    {
        var bytes = ClipboardCodec.Encode(f);
        if (bytes.Length > ClipboardCodec.MaxBytes) return Text.Format("p12.copy.toolarge", f.Items.Count, f.Components.Count);
        bool ok;
        try { ok = _port.Write(bytes, f.PlainText()); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { ok = false; }
        if (!ok) return Text.Get("p12.clipboard.writefail");
        Internal = f;
        return null;
    }

    /// <summary>
    /// Couper : écrit le presse-papiers <b>puis</b> supprime la sélection copiée en une transaction ; si l'écriture échoue, rien n'est
    /// supprimé. Les composants laissés sans représentation (et non visés par un élément d'implantation) sont supprimés avec elle,
    /// pour que leur repère redevienne libre au collage.
    /// </summary>
    public string? Cut(EntityId folioId, IEnumerable<EntityId> ids)
    {
        var r = CreateFragment(folioId, ids);
        if (!r.IsOk) return r.Error;
        var f = r.Value!;
        if (Publish(f) is { } err) return err;
        using var tx = _doc.Begin(Text.Get("p12.tx.cut"));
        foreach (var e in f.Items) if (_doc.Contains(e.Id)) tx.Remove(e.Id);
        var targeted = _doc.All<LayoutItem>().Select(i => i.Target).Where(t => t != null).Select(t => t!.Value).ToHashSet();
        foreach (var c in f.Components)
            if (_doc.Contains(c.Id) && !_doc.SymbolsOf(c.Id).Any() && !targeted.Contains(c.Id)) tx.Remove(c.Id);
        tx.Commit();
        return null;
    }

    // ---------- lecture ----------

    /// <summary>Fragment du presse-papiers (copie interne si même jeton), ou motif du refus.</summary>
    public Result<ClipboardFragment, string> Read()
    {
        byte[]? bytes;
        try { bytes = _port.Read(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { bytes = null; }
        if (bytes == null) return Result<ClipboardFragment, string>.Fail(Text.Get("p12.clipboard.empty"));
        var r = ClipboardCodec.TryDecode(bytes);
        if (!r.IsOk) return Result<ClipboardFragment, string>.Fail(Text.Format("p12.clipboard.refused", r.Error));
        return Internal != null && Internal.Token == r.Value!.Token && r.Value.Token != Guid.Empty
            ? Result<ClipboardFragment, string>.Ok(Internal) : r;
    }

    // ---------- collage ----------

    /// <summary>Coller en place : mêmes coordonnées sur le folio ; avertissements (non bloquants) hors feuille et superposition exacte.</summary>
    public PasteResult PasteInPlace(ClipboardFragment f, EntityId folioId) =>
        Paste(f, folioId, default, 0, false, Text.Get("p12.tx.pasteinplace"), inPlace: true);

    /// <summary>Dupliquer : copie + collage décalé de 2 pas de grille (x et y) en une transaction ; le presse-papiers n'est pas modifié.</summary>
    public PasteResult Duplicate(EntityId folioId, IEnumerable<EntityId> ids)
    {
        var r = CreateFragment(folioId, ids);
        if (!r.IsOk) return PasteResult.Refused(r.Error!);
        double g = _doc.Get<Folio>(folioId)?.GridSpacing ?? 5;
        return Paste(r.Value!, folioId, new Vector2(2 * g, 2 * g), 0, false, Text.Get("p12.tx.duplicate"));
    }

    /// <summary>
    /// Colle le fragment sur le folio (miroir puis rotation autour de l'ancre, puis décalage) en une transaction <paramref name="name"/>.
    /// Les symboles collés forment de nouveaux équipements ; repère libre conservé, sinon recalculé dans la même transaction (ADR-0016 § 6).
    /// </summary>
    // allowNested : appelé depuis une transaction ouverte (duplication d'un folio) ; le collage est fusionné dans son étape d'annulation.
    public PasteResult Paste(ClipboardFragment f, EntityId folioId, Vector2 offset, int quarterTurns, bool mirror, string? name = null, bool inPlace = false, bool allowNested = false) =>
        PasteCore(f, folioId, new[] { offset }, quarterTurns, mirror, name, inPlace, allowNested);

    /// <summary>Plafond de copies d'une répétition (P23).</summary>
    public const int MaxRepeat = 200;
    /// <summary>Plafond d'éléments créés par une répétition (copies × éléments copiés) : au-delà, l'interface se figerait.</summary>
    public const int MaxRepeatItems = ClipboardCodec.MaxItems * 4;

    /// <summary>
    /// Répétition à pas constant (P23) : <paramref name="count"/> copies de la sélection, la k-ième décalée de k × <paramref name="step"/>, en UNE
    /// transaction « Répéter ». Les repères en conflit reçoivent les prochains numéros libres (-K1 devient -K2, -K3…), comme au collage.
    /// </summary>
    public PasteResult Repeat(EntityId folioId, IEnumerable<EntityId> ids, int count, Vector2 step)
    {
        if (count < 1 || count > MaxRepeat) return PasteResult.Refused(Text.Format("p23.repeat.count", MaxRepeat));
        if (!(double.IsFinite(step.X) && double.IsFinite(step.Y)) || (step.X == 0 && step.Y == 0)) return PasteResult.Refused(Text.Get("p23.repeat.step"));
        var r = CreateFragment(folioId, ids);
        if (!r.IsOk) return PasteResult.Refused(r.Error!);
        if ((long)count * r.Value!.Items.Count > MaxRepeatItems) return PasteResult.Refused(Text.Format("p23.repeat.toomany", MaxRepeatItems));
        var offsets = Enumerable.Range(1, count).Select(k => new Vector2(step.X * k, step.Y * k)).ToList();
        return PasteCore(r.Value!, folioId, offsets, 0, false, Text.Format("p23.tx.repeat", count), false, false, RepeatTerminals);
    }

    /// <summary>Complément de collage exécuté dans la transaction : avertissements et nombre de liens de bornes reproduits (retirés des liens perdus).</summary>
    private delegate (IReadOnlyList<string> Warnings, int Reproduced) PasteExtra(Transaction tx, ClipboardFragment fragment, IReadOnlyList<PastedContent> parts);

    /// <summary>
    /// Répétition (P24) : les bornes dont un niveau vise un symbole répété sont reproduites pour chaque copie, dans le même bornier, avec le numéro
    /// incrémenté (5 → 6, 7…, premier numéro libre du bornier ; « X-9 » → « X-10 »). Numéro sans chiffre final (PE, N) : copie sans numéro (à numéroter
    /// ensuite). Les niveaux visant un symbole hors de la répétition ne sont pas reproduits.
    /// </summary>
    private (IReadOnlyList<string>, int) RepeatTerminals(Transaction tx, ClipboardFragment f, IReadOnlyList<PastedContent> parts)
    {
        var originals = f.Items.OfType<SymbolInstance>().Select(s => s.Id).ToHashSet();
        var terms = _doc.All<Terminal>().Where(t => t.Levels.Any(l => l?.Symbol is { } s && originals.Contains(s.Symbol)))
            .OrderBy(t => t.StripId.Value).ThenBy(t => t.Order).ThenBy(t => t.Id.Value).ToList();
        var warnings = new List<string>();
        if (terms.Count == 0) return (warnings, 0);
        var used = new Dictionary<EntityId, HashSet<string>>();
        foreach (var t in _doc.All<Terminal>())
        {
            if (!used.TryGetValue(t.StripId, out var set)) used[t.StripId] = set = new HashSet<string>(StringComparer.Ordinal);
            if (t.Number.Length > 0) set.Add(t.Number);
        }
        int reproduced = 0, unnumbered = 0;
        foreach (var part in parts)
            foreach (var t in terms)
            {
                var levels = t.Levels.Select(l => l?.Symbol is { } s && part.IdMap.TryGetValue(s.Symbol, out var ns) ? l with { Symbol = s with { Symbol = ns } } : l! with { Symbol = null }).ToValueList();
                if (levels.All(l => l.Symbol == null)) continue;
                var number = NextTerminalNumber(t.Number, used[t.StripId]);
                if (number.Length == 0 && t.Number.Length > 0) unnumbered++;
                if (number.Length > 0) used[t.StripId].Add(number);
                tx.Add(t with { Id = EntityId.New(), Number = number, NumberLocked = number.Length > 0 && t.NumberLocked, Levels = levels });
                reproduced += levels.Count(l => l.Symbol != null);
            }
        if (unnumbered > 0) warnings.Add(Text.Format("p24.repeat.terminals.unnumbered", unnumbered));
        return (warnings, reproduced);
    }

    /// <summary>Numéro suivant libre : le nombre final de <paramref name="number"/> incrémenté jusqu'à un numéro absent de <paramref name="used"/> ; « » sans chiffre final.</summary>
    public static string NextTerminalNumber(string number, ISet<string> used)
    {
        number ??= "";
        int i = number.Length;
        while (i > 0 && char.IsAsciiDigit(number[i - 1])) i--;
        if (i == number.Length || number.Length - i > 6) return "";
        var prefix = number[..i];
        long n = long.Parse(number[i..], System.Globalization.CultureInfo.InvariantCulture);
        for (n++; ; n++)
        {
            var candidate = prefix + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!used.Contains(candidate)) return candidate;
        }
    }

    private PasteResult PasteCore(ClipboardFragment f, EntityId folioId, IReadOnlyList<Vector2> offsets, int quarterTurns, bool mirror, string? name, bool inPlace, bool allowNested,
        PasteExtra? extra = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        name ??= Text.Get("p12.tx.paste");
        var folio = _doc.Get<Folio>(folioId);
        if (folio == null || (_doc.InTransaction && !allowNested)) return PasteResult.Refused(Text.Format("p12.paste.invalid", "folio"));
        if (f.Items.Count == 0) return PasteResult.Refused(Text.Get("p12.clipboard.empty"));
        var current = _doc.Entities.ToList();
        var parts = offsets.Select(o => f.Instantiate(current, folioId, o, quarterTurns, mirror, EntityId.New)).ToList();
        var inst = parts.Count == 1 ? parts[0] : new PastedContent(parts.SelectMany(x => x.Items).ToValueList(), parts.SelectMany(x => x.Components).ToValueList(),
            parts.SelectMany(x => x.IdMap).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value));
        try { ProjectDocument.ValidateWhole(current.Concat(inst.Components).Concat(inst.Items).ToList()); }
        catch (InvalidDataException ex) { return PasteResult.Refused(Text.Format("p12.paste.invalid", ex.Message)); }

        // repères en conflit : repère provisoire unique par équipement collé (sinon il rejoindrait l'équipement existant), verrou levé
        var target = DeviceModel.Build(current, _catalog);
        var used = target.Devices.Where(d => d.Tag.Length > 0).Select(d => d.Tag)
            .Concat(target.UnusedComponents.Select(c => c.Tag.Trim()).Where(t => t.Length > 0)).ToHashSet(StringComparer.Ordinal);
        var rewrite = new Dictionary<EntityId, Entity>();
        var conflicts = new List<(string Old, string Temp, List<EntityId> Symbols, EntityId Key)>();
        int n = 0;
        // chaque copie est analysée seule : deux copies d'un même équipement sans composant ne forment pas un seul équipement
        foreach (var part in parts)
        {
            var pastedModel = DeviceModel.Build(part.Components.Cast<Entity>().Concat(part.Items), _catalog);
            // un repère collé conservé occupe sa place : un second équipement du fragment au même repère est en conflit
            foreach (var d in pastedModel.Devices.Where(d => d.Tag.Length > 0))
            {
                if (used.Add(d.Tag)) continue;
                var temp = Placeholder + (n++).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (d.Component is { } c) rewrite[c.Id] = c with { Tag = temp, Attributes = c.Attributes.Without(TagEngine.LockedAttribute) };
                foreach (var m in d.Members) rewrite[m.Symbol.Id] = m.Symbol with { Tag = temp, Attributes = m.Symbol.Attributes.Without(TagEngine.LockedAttribute) };
                conflicts.Add((d.Tag, temp, d.Members.Select(m => m.Symbol.Id).ToList(), d.Component?.Id ?? d.Members[0].Symbol.Id));
            }
            foreach (var c in pastedModel.UnusedComponents.Where(c => c.Tag.Trim().Length > 0))
            {
                if (used.Add(c.Tag.Trim())) continue;
                var temp = Placeholder + (n++).ToString(System.Globalization.CultureInfo.InvariantCulture);
                rewrite[c.Id] = c with { Tag = temp, Attributes = c.Attributes.Without(TagEngine.LockedAttribute) };
                conflicts.Add((c.Tag.Trim(), temp, new List<EntityId>(), c.Id));
            }
        }

        var warnings = new List<string>();
        var renamed = new List<(string, string)>();
        int reproduced = 0;
        try
        {
            using var tx = _doc.Begin(name);
            foreach (var c in inst.Components) tx.Add(rewrite.GetValueOrDefault(c.Id, c));
            foreach (var e in inst.Items) tx.Add(rewrite.GetValueOrDefault(e.Id, e));
            var conflictSymbols = conflicts.SelectMany(c => c.Symbols).ToList();
            if (conflictSymbols.Count > 0) _tagging.Apply(_tagging.PlanTags(true, conflictSymbols), name);   // imbriquée : fusionnée
            foreach (var (old, temp, syms, key) in conflicts)
            {
                var ents = syms.Select(_doc.Get).Append(_doc.Get(key)).Where(e => e != null).Distinct().ToList();
                if (ents.Any(e => TagOf(e!) == temp))
                {
                    foreach (var e in ents.Where(e => TagOf(e!) == temp))
                        tx.Update(e switch { Component k => k with { Tag = "" }, SymbolInstance s => s with { Tag = "" }, _ => e! });
                    warnings.Add(Text.Format("p12.paste.notag", old));
                }
                else renamed.Add((old, ents.Select(e => TagOf(e!)).FirstOrDefault(t => t.Length > 0) ?? ""));
            }
            if (extra != null)
            {
                var (extraWarnings, done) = extra(tx, f, parts);
                warnings.AddRange(extraWarnings);
                reproduced = done;
            }
            tx.Commit();
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            return PasteResult.Refused(Text.Format("p12.paste.invalid", ex.Message));
        }

        int lost = f.CountLostLinks(current);
        if (reproduced > 0)   // répétition : les niveaux de bornes sont reproduits pour chaque copie, ils ne sont pas perdus
        {
            var ids = f.Items.Select(i => i.Id).ToHashSet();
            lost -= current.OfType<Terminal>().Sum(t => t.Levels.Count(l => l?.Symbol is { } s && ids.Contains(s.Symbol)));
        }
        if (lost > 0) warnings.Add(Text.Format("p12.paste.lostlinks", lost));
        if (f.SourceProject.Length > 0 && _doc.Info is { } info && f.SourceProject != info.Id.ToString()) warnings.Add(Text.Get("p12.paste.otherproject"));
        if (inPlace) warnings.AddRange(InPlaceWarnings(inst, folio, current));
        var pasted = inst.Items.Select(i => i.Id).ToList();
        return new PasteResult(true, Text.Format("p12.paste.done", pasted.Count), pasted, renamed, lost, warnings);
    }

    private static string TagOf(Entity e) => e switch { Component c => c.Tag, SymbolInstance s => s.Tag, _ => "" };

    private IEnumerable<string> InPlaceWarnings(PastedContent inst, Folio folio, List<Entity> current)
    {
        var sheet = new Rect2(0, 0, folio.Width, folio.Height);
        if (inst.Items.Any(e => EntityGeometry.Bounds(e, _catalog) is { IsEmpty: false } b && !sheet.Contains(b))) yield return Text.Get("p12.paste.offsheet");
        var existing = current.OfType<FolioEntity>().Where(e => e.FolioId == folio.Id).Select(GeometryKey).ToHashSet();
        int overlaps = inst.Items.Count(e => existing.Contains(GeometryKey(e)));
        if (overlaps > 0) yield return Text.Format("p12.paste.overlap", overlaps);
    }

    /// <summary>Clé de superposition exacte : type et géométrie (symbole : clé, position, rotation, miroir).</summary>
    private static string GeometryKey(FolioEntity e) => e switch
    {
        SymbolInstance s => FormattableString.Invariant($"S|{s.SymbolKey}|{s.Position.X}|{s.Position.Y}|{s.Rotation}|{s.Mirror}"),
        Wire w => "W|" + string.Join(";", w.Points.Select(p => FormattableString.Invariant($"{p.X},{p.Y}"))),
        TextItem t => FormattableString.Invariant($"T|{t.Position.X}|{t.Position.Y}|{t.Text}"),
        GraphicShape g => FormattableString.Invariant($"G|{g.Kind}|{g.Radius}|{g.StartAngle}|{g.SweepAngle}|") + string.Join(";", g.Points.Select(p => FormattableString.Invariant($"{p.X},{p.Y}"))),
        _ => e.Id.ToString(),
    };
}
