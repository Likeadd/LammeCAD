using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

public enum LayoutIssueKind
{
    MissingEnclosure, InvalidEnclosure, InvalidItem, MissingTarget, InvalidTarget, UnknownSize,
    OutsideFace, Overlap, GapViolation, EdgeMarginViolation, DepthExceeded, MissingRail, NotOnRail,
    DuplicatePlacement, LocationConflict, DuplicateEnclosureLocation, DuplicateTag, Unplaced, MissingBoard,
    /// <summary>Taux de remplissage d'une goulotte au-dessus du seuil (<see cref="DuctFillReport"/>) ; ajouté en dernier : l'ordre des anomalies ne change pas.</summary>
    DuctFillExceeded,
    /// <summary>Fil rattaché à une goulotte par son identifiant de liaison (« @ ») qui ne désigne plus aucune liaison (fil numéroté depuis, broches changées) ; ajouté en dernier.</summary>
    DuctWireOrphan,
    /// <summary>Deux portes placées (position ou dimensions propres) dont les rectangles se recouvrent ; sujet = armoire, autre = nul ; ajouté en dernier.</summary>
    DoorOverlap,
    /// <summary>
    /// Poignée en porte dont le sectionneur est absent, n'est pas sur une plaque, ou dont l'axe reporté en porte s'écarte de plus de
    /// <see cref="LayoutAccessories.HandleTolerance"/> du centre de la poignée ; sujet = poignée, autre = sectionneur ; ajouté en dernier.
    /// </summary>
    HandleMisaligned,
}

/// <summary>Anomalie d'implantation. <see cref="Other"/> : second sujet (paire, rail, cible, armoire), nul sinon.</summary>
public sealed record LayoutIssue(LayoutIssueKind Kind, EntityId Subject, EntityId? Other, string Detail);

/// <summary>Anomalies triées (type, sujet, autre, détail ordinal). Contrôle géométrique sur des seuils saisis : aucune conformité normative.</summary>
public sealed record LayoutReport(ValueList<LayoutIssue> Issues)
{
    public const string Disclaimer = "Contrôle géométrique indicatif sur paramètres saisis — ne vaut ni vérification IEC 61439 ni distance d'isolement.";
}

/// <summary>
/// Contrôles géométriques d'implantation (spec phase 8 § 3.2). Fonction pure, déterministe, indépendante de l'ordre de l'entrée, des vues
/// et de l'échelle. Une incohérence est signalée, jamais levée. Seuils saisis par l'utilisateur (<see cref="LayoutRules"/>), sans source normative.
/// </summary>
public static class LayoutChecker
{
    /// <summary>Tolérance de toutes les comparaisons de longueur (mm).</summary>
    public const double Eps = 1e-6;

    /// <param name="ctx">Instantané de l'implantation.</param>
    /// <param name="enclosure">Armoire à contrôler (nul = toutes) ; les anomalies de ses éléments, de ses vues et de ses cotes sont rendues.</param>
    /// <param name="fill">Taux de remplissage des goulottes déjà calculé (<see cref="DuctFill.Compute"/>), nul = non contrôlé.</param>
    public static LayoutReport Check(LayoutContext ctx, EntityId? enclosure = null, DuctFillReport? fill = null) => Run(ctx, enclosure, false, fill);

    /// <summary>Même résultat par recherche exhaustive des paires O(n²) (version de référence des tests de propriété).</summary>
    public static LayoutReport CheckExhaustive(LayoutContext ctx, EntityId? enclosure = null) => Run(ctx, enclosure, true, null);

    private sealed record Elem(LayoutItem Item, Enclosure Enc, ResolvedSize Size, Rect2 Rect)
    {
        public EntityId Id => Item.Id;
    }

    private static LayoutReport Run(LayoutContext ctx, EntityId? only, bool exhaustive, DuctFillReport? fill)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var all = new List<(EntityId? Enc, LayoutIssue Issue)>();
        void Add(EntityId? enc, LayoutIssueKind k, EntityId subject, EntityId? other, string detail) => all.Add((enc, new LayoutIssue(k, subject, other, detail)));

        // ---- armoires ----
        var valid = new Dictionary<EntityId, Enclosure>();
        foreach (var e in ctx.Enclosures)
        {
            if (e.Error() is { } err) { Add(e.Id, LayoutIssueKind.InvalidEnclosure, e.Id, null, err); continue; }
            valid[e.Id] = e;
            if (e.BoardId is { } b && ctx.Entities.GetValueOrDefault(b) is not Board) Add(e.Id, LayoutIssueKind.MissingBoard, e.Id, b, b.ToString());
        }
        foreach (var g in valid.Values.Select(e => (E: e, L: LayoutText.NormalizeLocation(e.Location))).Where(x => x.L.Length > 0).GroupBy(x => x.L, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var x in g)
                Add(x.E.Id, LayoutIssueKind.DuplicateEnclosureLocation, x.E.Id, g.Where(o => o.E.Id != x.E.Id).Min(o => o.E.Id.Value) is var m ? new EntityId(m) : null, x.L);
        foreach (var e in valid.Values)
            foreach (var (a, b, ox, oy) in e.DoorOverlaps())
                Add(e.Id, LayoutIssueKind.DoorOverlap, e.Id, null, $"porte {a} / porte {b} : {LayoutText.Num(ox, 1)} × {LayoutText.Num(oy, 1)} mm");
        foreach (var v in ctx.Views)
            if (ctx.Entities.GetValueOrDefault(v.EnclosureId) is not Enclosure) Add(null, LayoutIssueKind.MissingEnclosure, v.Id, v.EnclosureId, v.EnclosureId.ToString());
        foreach (var d in ctx.Dimensions)
            if (ctx.Entities.GetValueOrDefault(d.EnclosureId) is not Enclosure) Add(null, LayoutIssueKind.MissingEnclosure, d.Id, d.EnclosureId, d.EnclosureId.ToString());

        // ---- éléments : intégrité, rattachement, cible, encombrement ----
        var live = new List<(LayoutItem Item, Enclosure Enc)>();
        foreach (var it in ctx.Items)
        {
            if (it.Error() is { } ie) { Add(it.EnclosureId, LayoutIssueKind.InvalidItem, it.Id, null, ie); continue; }
            if (ctx.Entities.GetValueOrDefault(it.EnclosureId) is not Enclosure enc) { Add(null, LayoutIssueKind.MissingEnclosure, it.Id, it.EnclosureId, it.EnclosureId.ToString()); continue; }
            if (!valid.ContainsKey(enc.Id)) continue;   // armoire invalide : déjà signalée
            if (it.Sheet > enc.SheetCount(it.Face))
            {
                Add(enc.Id, LayoutIssueKind.InvalidItem, it.Id, null, $"{(it.Face == LayoutFace.Front ? "porte" : "plaque")} {it.Sheet} absente de l'armoire ({enc.SheetCount(it.Face)})");
                continue;
            }
            live.Add((it, enc));
        }

        var elems = new List<Elem>();
        var zones = new List<Elem>();
        var placed = new List<(LayoutItem Item, Enclosure Enc, LayoutTargetInfo Info)>();
        foreach (var (it, enc) in live)
        {
            var size = LayoutSizes.Resolve(it, ctx);
            if (!it.IsOwn)
            {
                var info = ctx.Target(it);
                if (!info.Valid)
                {
                    var kind = info.Status == LayoutTargetStatus.Missing ? LayoutIssueKind.MissingTarget : LayoutIssueKind.InvalidTarget;
                    Add(enc.Id, kind, it.Id, it.Target, it.Target.ToString()!);
                }
                else
                {
                    placed.Add((it, enc, info));
                    if (!size.IsKnown) Add(enc.Id, LayoutIssueKind.UnknownSize, it.Id, it.Target, size.Detail);
                }
            }
            // Une zone est un repère de dessin : ni chevauchement, ni écart, ni rail ; seul son dépassement de la face est signalé.
            if (size.IsKnown) (it.Kind == LayoutItemKind.Zone ? zones : elems).Add(new Elem(it, enc, size, LayoutSizes.Footprint(it, size)));
        }
        foreach (var z in zones)
        {
            double zw = z.Enc.FaceWidth(z.Item.Face, z.Item.Sheet), zh = z.Enc.FaceHeight(z.Item.Face, z.Item.Sheet);
            double zover = Math.Max(Math.Max(-z.Rect.X, z.Rect.Right - zw), Math.Max(-z.Rect.Y, z.Rect.Bottom - zh));
            if (zover > Eps) Add(z.Enc.Id, LayoutIssueKind.OutsideFace, z.Id, null, LayoutText.Fixed(zover, 1));
        }

        // ---- cohérence de placement ----
        foreach (var g in placed.GroupBy(p => p.Info.DeviceId!.Value).Where(g => g.Count() > 1))
            foreach (var p in g)
                Add(p.Enc.Id, LayoutIssueKind.DuplicatePlacement, p.Item.Id, g.Where(o => o.Item.Id != p.Item.Id).Min(o => o.Item.Id.Value) is var m ? new EntityId(m) : null, p.Info.Tag);
        foreach (var (it, enc, info) in placed)
        {
            var loc = LayoutText.NormalizeLocation(info.Location);
            var el = LayoutText.NormalizeLocation(enc.Location);
            if (loc.Length > 0 && !string.Equals(loc, el, StringComparison.Ordinal))
                Add(enc.Id, LayoutIssueKind.LocationConflict, it.Id, enc.Id, $"{info.Tag} : +{loc} ≠ +{el}");
        }
        foreach (var byEnc in placed.GroupBy(p => p.Enc.Id))
            foreach (var g in byEnc.Where(p => p.Info.Tag.Trim().Length > 0).GroupBy(p => p.Info.Tag.Trim(), StringComparer.Ordinal)
                         .Where(g => g.Select(p => p.Info.DeviceId).Distinct().Count() > 1))
                foreach (var p in g)
                    Add(byEnc.Key, LayoutIssueKind.DuplicateTag, p.Item.Id, g.Where(o => o.Info.DeviceId != p.Info.DeviceId).Min(o => o.Item.Id.Value) is var m ? new EntityId(m) : null, g.Key);
        if (ctx.Enclosures.Count > 0)
        {
            var placedDevices = placed.Select(p => p.Info.DeviceId!.Value).ToHashSet();
            foreach (var pl in ctx.RawPlaceables)
            {
                if (placedDevices.Contains(pl.DeviceId)) continue;
                var loc = LayoutText.NormalizeLocation(pl.Location);
                if (loc.Length == 0) continue;
                var home = valid.Values.Where(e => LayoutText.NormalizeLocation(e.Location) == loc).OrderBy(e => e.Id.Value).FirstOrDefault();
                if (home != null) Add(home.Id, LayoutIssueKind.Unplaced, pl.DeviceId, home.Id, $"{pl.Tag} : +{loc}");
            }
        }

        // ---- géométrie, par armoire et par face ----
        // ---- poignées de sectionneur : la porte suit la plaque ----
        var byId = elems.ToDictionary(e => e.Id);
        foreach (var h in elems.Where(e => LayoutAccessories.IsHandle(e.Item)))
        {
            var target = LayoutAccessories.HandleTarget(h.Item);
            if (target is not { } tid || !byId.TryGetValue(tid, out var dev) || dev.Enc.Id != h.Enc.Id || dev.Item.Face != LayoutFace.MountingPlate || h.Item.Face != LayoutFace.Front)
            {
                Add(h.Enc.Id, LayoutIssueKind.HandleMisaligned, h.Id, target, h.Item.Label.Trim() + " : sectionneur absent de la plaque");
                continue;
            }
            var axis = LayoutAccessories.PlateToDoor(h.Enc, dev.Item.Sheet, h.Item.Sheet, new Point2(dev.Rect.X + (dev.Rect.Width / 2), dev.Rect.Y + (dev.Rect.Height / 2)));
            double dx = h.Rect.X + (h.Rect.Width / 2) - axis.X, dy = h.Rect.Y + (h.Rect.Height / 2) - axis.Y;
            if (Math.Sqrt((dx * dx) + (dy * dy)) > LayoutAccessories.HandleTolerance)
                Add(h.Enc.Id, LayoutIssueKind.HandleMisaligned, h.Id, dev.Id, $"{h.Item.Label.Trim()} : décalage {LayoutText.Num(dx, 1)} ; {LayoutText.Num(dy, 1)} mm");
        }

        var rails = elems.Where(e => e.Item.Kind == LayoutItemKind.Rail).ToDictionary(e => e.Id);
        var liveRails = live.Where(l => l.Item.Kind == LayoutItemKind.Rail).ToDictionary(l => l.Item.Id, l => l.Item);
        foreach (var (it, enc) in live)
        {
            if (it.MountedOn is not { } rid) continue;
            if (!(liveRails.TryGetValue(rid, out var rail) && rail.EnclosureId == it.EnclosureId && rail.Face == it.Face && rail.Sheet == it.Sheet))
                Add(enc.Id, LayoutIssueKind.MissingRail, it.Id, rid, rid.ToString());
        }
        foreach (var grp in elems.GroupBy(e => (e.Enc.Id, e.Item.Face, e.Item.Sheet)))
        {
            var enc = grp.First().Enc;
            var face = grp.Key.Face;
            double fw = enc.FaceWidth(face, grp.Key.Sheet), fh = enc.FaceHeight(face, grp.Key.Sheet);
            // Balayage sur l'axe de plus grande étendue des éléments de la face (colonne d'éléments empilés : Y, pas X).
            bool alongY = grp.Max(e => e.Rect.Y + (e.Rect.Height / 2)) - grp.Min(e => e.Rect.Y + (e.Rect.Height / 2))
                > grp.Max(e => e.Rect.X + (e.Rect.Width / 2)) - grp.Min(e => e.Rect.X + (e.Rect.Width / 2));
            var list = (alongY ? grp.OrderBy(e => e.Rect.Y) : grp.OrderBy(e => e.Rect.X)).ThenBy(e => e.Id.Value).ToList();
            double margin = enc.Rules.EdgeMargin, gap = enc.Rules.MinGap;
            foreach (var e in list)
            {
                var r = e.Rect;
                double over = Math.Max(Math.Max(-r.X, r.Right - fw), Math.Max(-r.Y, r.Bottom - fh));
                if (over > LayoutChecker.Eps) Add(enc.Id, LayoutIssueKind.OutsideFace, e.Id, null, LayoutText.Fixed(over, 1));
                else if (margin > 0)
                {
                    double d = Math.Min(Math.Min(r.X, fw - r.Right), Math.Min(r.Y, fh - r.Bottom));
                    if (d < margin - Eps) Add(enc.Id, LayoutIssueKind.EdgeMarginViolation, e.Id, null, LayoutText.Fixed(d, 3));
                }
                if (face == LayoutFace.MountingPlate && enc.UsableDepth > 0)
                {
                    double total = e.Size.Depth;
                    if (e.Item.MountedOn is { } mid && rails.TryGetValue(mid, out var rl) && rl.Item.EnclosureId == e.Item.EnclosureId && rl.Item.Face == face && rl.Item.Sheet == e.Item.Sheet) total += rl.Size.Depth;
                    if (total > enc.UsableDepth + Eps) Add(enc.Id, LayoutIssueKind.DepthExceeded, e.Id, null, $"{LayoutText.Num(total, 3)} > {LayoutText.Num(enc.UsableDepth, 3)}");
                }
                if (e.Item.MountedOn is { } rid && rails.TryGetValue(rid, out var rail) && rail.Item.EnclosureId == e.Item.EnclosureId && rail.Item.Face == face && rail.Item.Sheet == e.Item.Sheet
                    && NotOnRail(e.Rect, rail.Rect, rail.Item.Rotation))
                    Add(enc.Id, LayoutIssueKind.NotOnRail, e.Id, rid, "l'appareil n'est pas sur l'axe du rail ou dépasse ses extrémités");
            }
            Pairs(list, gap, exhaustive, alongY, (a, b) =>
            {
                var (lo, hi) = a.Id.Value.CompareTo(b.Id.Value) <= 0 ? (a, b) : (b, a);
                bool own = a.Item.MountedOn == b.Id || b.Item.MountedOn == a.Id;
                double ix = Math.Min(a.Rect.Right, b.Rect.Right) - Math.Max(a.Rect.X, b.Rect.X);
                double iy = Math.Min(a.Rect.Bottom, b.Rect.Bottom) - Math.Max(a.Rect.Y, b.Rect.Y);
                if (ix > Eps && iy > Eps)
                {
                    if (!own) Add(enc.Id, LayoutIssueKind.Overlap, lo.Id, hi.Id, $"{LayoutText.Num(ix, 3)} × {LayoutText.Num(iy, 3)}");
                    return;
                }
                if (gap <= 0 || own || (a.Item.MountedOn != null && a.Item.MountedOn == b.Item.MountedOn)) return;
                double dx = Math.Max(0, Math.Max(a.Rect.X - b.Rect.Right, b.Rect.X - a.Rect.Right));
                double dy = Math.Max(0, Math.Max(a.Rect.Y - b.Rect.Bottom, b.Rect.Y - a.Rect.Bottom));
                double dist = Math.Sqrt((dx * dx) + (dy * dy));
                if (dist < gap - Eps) Add(enc.Id, LayoutIssueKind.GapViolation, lo.Id, hi.Id, LayoutText.Fixed(dist, 3));
            });
        }

        // ---- taux de remplissage des goulottes (calculé hors du contrôleur : il faut les listes de raccordement) ----
        if (fill != null)
            foreach (var d in fill.Ducts.Where(d => d.Exceeded && valid.ContainsKey(d.Enclosure)))
                Add(d.Enclosure, LayoutIssueKind.DuctFillExceeded, d.Duct, null, $"{LayoutText.Fixed(d.Ratio * 100, 1)} % > {LayoutText.Fixed(fill.MaxRatio * 100, 1)} %");
        if (fill?.Orphans is { } orphans)
            foreach (var o in orphans.Where(o => valid.ContainsKey(o.Enclosure)))
                Add(o.Enclosure, LayoutIssueKind.DuctWireOrphan, o.Duct, null, o.Key);

        var issues = all.Where(x => only == null || x.Enc == only).Select(x => x.Issue).ToList();
        issues.Sort(Compare);
        return new LayoutReport(issues.ToValueList());
    }

    /// <summary>
    /// Rail horizontal (rotation 0/180) : l'axe Y du rail doit traverser l'appareil et l'intervalle X de l'appareil être inclus dans celui du
    /// rail ; rail vertical : idem en échangeant X et Y.
    /// </summary>
    public static bool IsOnRail(Rect2 item, Rect2 rail, Rotation90 rotation) => !NotOnRail(item, rail, rotation);

    private static bool NotOnRail(Rect2 item, Rect2 rail, Rotation90 rotation)
    {
        bool horizontal = rotation is Rotation90.R0 or Rotation90.R180;
        if (horizontal)
        {
            double axis = rail.Y + (rail.Height / 2);
            return !(axis >= item.Y - Eps && axis <= item.Bottom + Eps && item.X >= rail.X - Eps && item.Right <= rail.Right + Eps);
        }
        double axisX = rail.X + (rail.Width / 2);
        return !(axisX >= item.X - Eps && axisX <= item.Right + Eps && item.Y >= rail.Y - Eps && item.Bottom <= rail.Bottom + Eps);
    }

    /// <summary>Paires d'éléments à moins de <paramref name="reach"/> l'un de l'autre, par balayage trié sur l'axe X (ou Y si <paramref name="alongY"/>), ou exhaustif.</summary>
    private static void Pairs(List<Elem> sorted, double reach, bool exhaustive, bool alongY, Action<Elem, Elem> visit)
    {
        for (int i = 0; i < sorted.Count; i++)
        {
            var a = sorted[i];
            double limit = (alongY ? a.Rect.Bottom : a.Rect.Right) + Math.Max(reach, 0) + Eps;
            for (int j = i + 1; j < sorted.Count; j++)
            {
                var b = sorted[j];
                if (!exhaustive && (alongY ? b.Rect.Y : b.Rect.X) > limit) break;
                visit(a, b);
            }
        }
    }

    private static int Compare(LayoutIssue a, LayoutIssue b)
    {
        int c = a.Kind.CompareTo(b.Kind);
        if (c == 0) c = a.Subject.Value.CompareTo(b.Subject.Value);
        if (c == 0) c = (a.Other?.Value ?? Guid.Empty).CompareTo(b.Other?.Value ?? Guid.Empty);
        if (c == 0 && a.Other is null != b.Other is null) c = a.Other is null ? -1 : 1;
        return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
    }
}
