using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Plc;

public enum PlcIssueKind
{
    /// <summary>Carte dont l'automate est absent.</summary>
    MissingPlc,
    /// <summary>Voie dont la carte est absente.</summary>
    MissingModule,
    DuplicatePlcTag,
    InvalidAddressFormat,
    /// <summary>Même (carte, type, canal) deux fois.</summary>
    DuplicateChannel,
    /// <summary>Canal au-delà de la capacité des blocs de la carte.</summary>
    ChannelOutOfRange,
    /// <summary>Plages d'octets de deux cartes qui se recouvrent dans une zone.</summary>
    ModuleOverlap,
    DuplicateAddress,
    Unaddressed,
    /// <summary>Voie non affectée (sans symbole).</summary>
    Unassigned,
    MissingSymbol,
    WrongSymbolRole,
    /// <summary>Entrée sur un symbole de sortie ou l'inverse.</summary>
    TypeMismatch,
    SymbolLinkedTwice,
    /// <summary>Symbole PlcInput / PlcOutput désigné par aucune voie.</summary>
    UnlinkedPlcSymbol,
}

public enum IoZone { Input, Output }

/// <summary>Plage d'octets d'une carte dans une zone ; <c>LastByte &lt; FirstByte</c> = carte sans voie dans la zone. <c>Imposed</c> : début imposé sur la carte.</summary>
public sealed record ModuleRange(EntityId Plc, EntityId Module, IoZone Zone, int FirstByte, int LastByte, bool Imposed);

public sealed record PlcIssue(PlcIssueKind Kind, EntityId Subject, string Detail);

public sealed record IoAddressChange(EntityId Point, string OldAddress, string NewAddress);

/// <summary>Plan d'adressage. <see cref="Issues"/> décrivent l'état obtenu après application.</summary>
public sealed record IoAddressPlan(ValueList<IoAddressChange> Changes, ValueList<PlcIssue> Issues)
{
    public bool IsEmpty => Changes.Count == 0;

    public static IoPoint Apply(IoPoint p, IoAddressChange c) =>
        p.Id == c.Point ? p with { Address = c.NewAddress } : throw new ArgumentException($"le changement vise {c.Point}, pas {p.Id}", nameof(c));

    public IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities)
    {
        var map = Changes.ToDictionary(c => c.Point);
        return entities.Select(e => e is IoPoint p && map.TryGetValue(p.Id, out var c) ? Apply(p, c) : e);
    }
}

/// <summary>Adressage automatique des E/S par automate et carte (spec phase 5 § Adressage, ADR-0006 § 8-9). Fonctions pures.</summary>
public static class PlcAddressing
{
    public static IoAddressPlan Plan(IEnumerable<Entity> entities, ISymbolCatalog? catalog = null)
    {
        var all = Snapshot.Index(entities);
        var (final, issues) = Run(all, catalog, assign: true, null);
        var changes = final.Where(kv => ((IoPoint)all[kv.Key]).Address != kv.Value)
            .Select(kv => new IoAddressChange(kv.Key, ((IoPoint)all[kv.Key]).Address, kv.Value))
            .OrderBy(c => c.Point.Value).ToValueList();
        return new IoAddressPlan(changes, issues.ToValueList());
    }

    /// <summary>
    /// Plages d'octets de chaque carte et zone, calculées par la même routine que <see cref="Plan"/> (aucun second algorithme).
    /// Ordre : automate (repère, Id), zone (entrée puis sortie), carte (Rack, Slot, Id). <c>LastByte &lt; FirstByte</c> : carte sans voie dans la zone.
    /// </summary>
    public static IReadOnlyList<ModuleRange> Ranges(IEnumerable<Entity> entities, ISymbolCatalog? catalog = null)
    {
        var all = Snapshot.Index(entities);
        var ranges = new List<ModuleRange>();
        Run(all, catalog, assign: false, ranges);
        string TagOf(EntityId id) => ((PlcDevice)all[id]).Tag;
        return ranges.OrderBy(r => TagOf(r.Plc), StringComparer.Ordinal).ThenBy(r => r.Plc.Value).ThenBy(r => r.Zone)
            .ThenBy(r => ((IoModule)all[r.Module]).Rack).ThenBy(r => ((IoModule)all[r.Module]).Slot).ThenBy(r => r.Module.Value).ToList().AsReadOnly();
    }

    /// <summary>Anomalies de l'état courant (adresses telles qu'elles sont).</summary>
    public static IReadOnlyList<PlcIssue> Check(IEnumerable<Entity> entities, ISymbolCatalog? catalog = null) =>
        Run(Snapshot.Index(entities), catalog, assign: false, null).Issues.AsReadOnly();

    /// <summary>Canal maximal admis (64 blocs × 4 096 voies − 1) ; au-delà : <see cref="PlcIssueKind.ChannelOutOfRange"/>, hors capacité.</summary>
    public const int MaxChannel = (64 * 4096) - 1;

    /// <summary>
    /// Rend le gabarit du type : <c>{B}</c> octet, <c>{b}</c> bit, <c>{N}</c> index (TOR : octet × bpb + bit ; ANA : octet / AnalogBytes).
    /// Format invalide, octet négatif ou bit hors [0, BitsPerByte) : <see cref="ArgumentException"/>.
    /// </summary>
    public static string Format(PlcAddressFormat f, IoType t, int byteAddress, int bit)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Error() is { } err) throw new ArgumentException($"format d'adresse invalide : {err}", nameof(f));
        ArgumentOutOfRangeException.ThrowIfNegative(byteAddress);
        if (bit < 0 || bit >= f.BitsPerByte) throw new ArgumentOutOfRangeException(nameof(bit), bit, $"bit hors [0, {f.BitsPerByte})");
        long n = PlcAddressFormat.IsDigital(t) ? ((long)byteAddress * f.BitsPerByte) + bit : byteAddress / f.AnalogBytes;
        return f.Pattern(t)
            .Replace("{B}", byteAddress.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{b}", bit.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{N}", n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>Adresse d'une voie par sa position : <c>{R}</c> rack, <c>{M}</c> emplacement de la carte, <c>{C}</c> voie. Format non positionnel : <see cref="ArgumentException"/>.</summary>
    public static string FormatPosition(PlcAddressFormat f, IoType t, int rack, int slot, int channel)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (!f.IsPositional || f.Error() != null) throw new ArgumentException("format d'adresse par position attendu", nameof(f));
        return f.Pattern(t)
            .Replace("{R}", rack.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{M}", slot.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{C}", channel.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    /// <summary>
    /// Numéro de voie écrit dans une adresse par position. Sur une carte mixte dont plusieurs types partagent le même gabarit, les voies sont numérotées
    /// à la suite dans l'ordre des blocs (8 DI puis 8 DO : DO 0 → 8), pour que deux voies n'aient jamais la même adresse.
    /// </summary>
    public static int PositionChannel(PlcAddressFormat f, IoModule m, IoType t, int channel)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(m);
        long offset = 0;
        var seen = new HashSet<IoType>();
        foreach (var b in m.Blocks)
        {
            if (b.Type == t) break;
            if (seen.Add(b.Type) && f.Pattern(b.Type) == f.Pattern(t))
                offset += m.Blocks.Where(x => x.Type == b.Type).Sum(x => (long)Math.Max(0, x.Count));
        }
        return (int)Math.Min(int.MaxValue, offset + channel);
    }

    /// <summary>Cartes d'un automate dans l'ordre (Rack, Slot, Id).</summary>
    internal static List<IoModule> ModulesOf(Dictionary<EntityId, Entity> all, EntityId plc) =>
        all.Values.OfType<IoModule>().Where(m => m.PlcId == plc).OrderBy(m => m.Rack).ThenBy(m => m.Slot).ThenBy(m => m.Id.Value).ToList();

    internal static string ModuleLabel(IoModule m) =>
        m.Tag.Trim().Length > 0 ? m.Tag.Trim() : string.Create(CultureInfo.InvariantCulture, $"{m.Rack}.{m.Slot}");

    private static (Dictionary<EntityId, string> Final, List<PlcIssue> Issues) Run(Dictionary<EntityId, Entity> all, ISymbolCatalog? catalog, bool assign, List<ModuleRange>? moduleRanges)
    {
        var issues = new List<PlcIssue>();
        var final = new Dictionary<EntityId, string>();
        var points = all.Values.OfType<IoPoint>().ToList();
        var byModule = points.GroupBy(p => p.ModuleId).ToDictionary(g => g.Key, g => g.ToList());
        string Keep(IoPoint p) => !assign || Locked(p) ? p.Address : "";

        foreach (var p in points.Where(p => all.GetValueOrDefault(p.ModuleId) is not IoModule))
        {
            issues.Add(new(PlcIssueKind.MissingModule, p.Id, p.ModuleId.ToString()));
            final[p.Id] = Keep(p);
        }
        foreach (var m in all.Values.OfType<IoModule>().Where(m => all.GetValueOrDefault(m.PlcId) is not PlcDevice))
        {
            issues.Add(new(PlcIssueKind.MissingPlc, m.Id, m.PlcId.ToString()));
            foreach (var p in byModule.GetValueOrDefault(m.Id) ?? new()) final[p.Id] = Keep(p);
        }
        foreach (var g in all.Values.OfType<PlcDevice>().Where(d => d.Tag.Trim().Length > 0).GroupBy(d => d.Tag.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var d in g) issues.Add(new(PlcIssueKind.DuplicatePlcTag, d.Id, g.Key));

        foreach (var plc in all.Values.OfType<PlcDevice>())
        {
            var fmt = plc.Addressing;
            var err = fmt == null ? "format nul" : fmt.Error();
            if (err != null) issues.Add(new(PlcIssueKind.InvalidAddressFormat, plc.Id, err));
            long inCur = plc.InputStart, outCur = plc.OutputStart;
            var ranges = new List<(bool Input, long Start, long End, IoModule M)>();
            foreach (var m in ModulesOf(all, plc.Id))
            {
                var pts = byModule.GetValueOrDefault(m.Id) ?? new();
                var cap = Enum.GetValues<IoType>().ToDictionary(t => t, t => m.Blocks.Count > 0
                    ? m.Blocks.Where(b => b.Type == t).Sum(b => (long)b.Count)
                    : pts.Where(p => p.Type == t && p.Channel <= MaxChannel).Select(p => (long)p.Channel + 1).DefaultIfEmpty(0).Max());
                int bpb = err == null ? fmt!.BitsPerByte : 8, ab = err == null ? fmt!.AnalogBytes : 2;
                long DigBytes(IoType t) => (cap[t] + bpb - 1) / bpb;
                long inBytes = DigBytes(IoType.DI) + (cap[IoType.AI] * ab), outBytes = DigBytes(IoType.DO) + (cap[IoType.AO] * ab);
                long inStart = m.InputStart ?? inCur, outStart = m.OutputStart ?? outCur;
                inCur = Math.Max(inCur, inStart + inBytes);
                outCur = Math.Max(outCur, outStart + outBytes);
                moduleRanges?.Add(new ModuleRange(plc.Id, m.Id, IoZone.Input, ToInt(inStart), ToInt(inStart + inBytes - 1), m.InputStart != null));
                moduleRanges?.Add(new ModuleRange(plc.Id, m.Id, IoZone.Output, ToInt(outStart), ToInt(outStart + outBytes - 1), m.OutputStart != null));
                if (inBytes > 0) ranges.Add((true, inStart, inStart + inBytes, m));
                if (outBytes > 0) ranges.Add((false, outStart, outStart + outBytes, m));

                foreach (var g in pts.GroupBy(p => (p.Type, p.Channel)).Where(g => g.Count() > 1))
                    foreach (var p in g) issues.Add(new(PlcIssueKind.DuplicateChannel, p.Id, Name(plc, m, p)));
                foreach (var p in pts)
                {
                    bool outOfRange = p.Channel >= cap[p.Type] || p.Channel > MaxChannel;
                    if (outOfRange) issues.Add(new(PlcIssueKind.ChannelOutOfRange, p.Id, $"{Name(plc, m, p)} > {Math.Min(cap[p.Type], MaxChannel + 1L) - 1}"));
                    if (!assign || Locked(p)) { final[p.Id] = p.Address; continue; }
                    if (err != null || outOfRange) { final[p.Id] = ""; continue; }
                    if (fmt!.IsPositional) { final[p.Id] = FormatPosition(fmt, p.Type, m.Rack, m.Slot, PositionChannel(fmt, m, p.Type, p.Channel)); continue; }
                    bool dig = PlcAddressFormat.IsDigital(p.Type);
                    long start = PlcAddressFormat.IsInput(p.Type) ? inStart : outStart;
                    long by = dig ? start + (p.Channel / bpb) : start + DigBytes(PlcAddressFormat.IsInput(p.Type) ? IoType.DI : IoType.DO) + ((long)p.Channel * ab);
                    final[p.Id] = by > int.MaxValue ? "" : Format(fmt!, p.Type, (int)by, dig ? p.Channel % bpb : 0);
                }
            }
            // adresse par position : aucune zone d'octets, donc aucun recouvrement
            foreach (var area in ranges.Where(_ => fmt?.IsPositional != true).GroupBy(r => r.Input))
            {
                long end = long.MinValue;
                foreach (var r in area.OrderBy(r => r.Start).ThenBy(r => r.M.Rack).ThenBy(r => r.M.Slot).ThenBy(r => r.M.Id.Value))
                {
                    if (r.Start < end) issues.Add(new(PlcIssueKind.ModuleOverlap, r.M.Id, $"{plc.Tag}/{ModuleLabel(r.M)} : {(area.Key ? "entrées" : "sorties")} octet {r.Start}"));
                    end = Math.Max(end, r.End);
                }
            }
        }

        // anomalies d'adresses (état final)
        foreach (var plc in all.Values.OfType<PlcDevice>())
        {
            var mine = ModulesOf(all, plc.Id).SelectMany(m => byModule.GetValueOrDefault(m.Id) ?? new()).ToList();
            foreach (var p in mine.Where(p => final[p.Id].Trim().Length == 0)) issues.Add(new(PlcIssueKind.Unaddressed, p.Id, Name(plc, (IoModule)all[p.ModuleId], p)));
            foreach (var g in mine.Where(p => final[p.Id].Trim().Length > 0).GroupBy(p => final[p.Id].Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
                foreach (var p in g) issues.Add(new(PlcIssueKind.DuplicateAddress, p.Id, $"{plc.Tag} {g.Key}"));
        }
        if (catalog != null) CheckLinks(all, catalog, issues);
        issues.Sort((a, b) =>
        {
            int c = a.Kind.CompareTo(b.Kind);
            if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
            return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
        });
        return (final, issues);
    }

    private static int ToInt(long v) => (int)Math.Clamp(v, int.MinValue, int.MaxValue);

    private static bool Locked(IoPoint p) => p.AddressLocked && p.Address.Trim().Length > 0;

    internal static string Name(PlcDevice? plc, IoModule? m, IoPoint p) =>
        string.Create(CultureInfo.InvariantCulture, $"{plc?.Tag ?? "?"}/{(m == null ? "?" : ModuleLabel(m))} {p.Type}{p.Channel}");

    private static void CheckLinks(Dictionary<EntityId, Entity> all, ISymbolCatalog catalog, List<PlcIssue> issues)
    {
        var claimed = new HashSet<NodeRef>();
        var points = all.Values.OfType<IoPoint>().OrderBy(p => p.Id.Value);
        foreach (var p in points)
        {
            var m = all.GetValueOrDefault(p.ModuleId) as IoModule;
            var plc = m == null ? null : all.GetValueOrDefault(m.PlcId) as PlcDevice;
            var name = Name(plc, m, p);
            if (p.Symbol is not { } link)
            {
                // configurateur : voie sans mnémonique = réserve dessinée comme telle
                if (!(PlcConfiguration.IsManaged(plc) && p.Signal.Trim().Length == 0)) issues.Add(new(PlcIssueKind.Unassigned, p.Id, name));
                continue;
            }
            var target = Links.Resolve(link, all, catalog, out var err);
            if (target == null) { issues.Add(new(PlcIssueKind.MissingSymbol, p.Id, $"{name} : {err}")); continue; }
            var role = target.Definition.Role;
            if (role is not (SymbolRole.PlcInput or SymbolRole.PlcOutput or SymbolRole.PlcModule))
                issues.Add(new(PlcIssueKind.WrongSymbolRole, p.Id, $"{name} : {role}"));
            else if ((role == SymbolRole.PlcOutput && PlcAddressFormat.IsInput(p.Type)) || (role == SymbolRole.PlcInput && !PlcAddressFormat.IsInput(p.Type)))
                issues.Add(new(PlcIssueKind.TypeMismatch, p.Id, $"{name} : {role}"));
            var nodes = target.Pins.Select(pin => new NodeRef(target.Symbol.Id, pin)).ToList();
            if (nodes.Any(claimed.Contains)) { issues.Add(new(PlcIssueKind.SymbolLinkedTwice, p.Id, $"{name} : {target.Symbol.Id}")); continue; }
            claimed.UnionWith(nodes);
        }
        var linked = claimed.Select(n => n.Entity).ToHashSet();
        foreach (var s in all.Values.OfType<SymbolInstance>())
            if (!linked.Contains(s.Id) && catalog.Find(s.SymbolKey)?.Role is SymbolRole.PlcInput or SymbolRole.PlcOutput)
                issues.Add(new(PlcIssueKind.UnlinkedPlcSymbol, s.Id, s.Tag));
    }
}
