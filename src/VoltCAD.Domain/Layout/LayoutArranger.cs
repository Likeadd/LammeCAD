using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Layout;

/// <summary>Ordre de la disposition automatique : repère naturel (K1, K2, K10…) ou regroupement par lettre de fonction (K…, Q…, X…) puis repère.</summary>
public enum ArrangeOrder { Tag, Function }

/// <summary>
/// Paramètres de la disposition automatique (mm). Aucune dimension n'est inventée : l'appelant fournit la section du rail
/// (<see cref="RailHeight"/> × <see cref="RailDepth"/>) et, s'il veut des goulottes entre les rangées, leur section.
/// <see cref="Gap"/> : écart entre appareils et entre rangées ; l'écart minimal de l'armoire (<see cref="LayoutRules.MinGap"/>) est toujours respecté.
/// </summary>
public sealed record ArrangeOptions
{
    public double Gap { get; init; }
    public double RailHeight { get; init; }
    public double RailDepth { get; init; }
    public string? RailArticle { get; init; }
    public string RailLabel { get; init; } = "Rail";
    /// <summary>0 = aucune goulotte.</summary>
    public double DuctHeight { get; init; }
    public double DuctDepth { get; init; }
    public string? DuctArticle { get; init; }
    public string DuctLabel { get; init; } = "Goulotte";
    public ArrangeOrder Order { get; init; }
    /// <summary>Zone (élément <see cref="LayoutItemKind.Zone"/> de la plaque) qui borne la disposition ; nul : toute la plaque.</summary>
    public EntityId? Zone { get; init; }
    /// <summary>Objets à placer (<see cref="LayoutPlaceable.DeviceId"/>) ; nul : tous ceux de la liste « À placer ».</summary>
    public IReadOnlySet<EntityId>? Only { get; init; }

    /// <summary>Message d'erreur, ou nul si les paramètres sont valides.</summary>
    public string? Error() =>
        LayoutLimits.Finite(Gap, 0, LayoutLimits.MaxRule, "espacement")
        ?? LayoutLimits.Finite(RailHeight, 0, LayoutLimits.MaxSize, "hauteur du rail", true)
        ?? LayoutLimits.Finite(RailDepth, 0, LayoutLimits.MaxSize, "profondeur du rail", true)
        ?? LayoutLimits.Finite(DuctHeight, 0, LayoutLimits.MaxSize, "hauteur de la goulotte")
        ?? (DuctHeight > 0 ? LayoutLimits.Finite(DuctDepth, 0, LayoutLimits.MaxSize, "profondeur de la goulotte", true) : null)
        ?? LayoutLimits.Text(RailLabel, "libellé du rail") ?? LayoutLimits.Text(DuctLabel, "libellé de la goulotte");
}

public enum ArrangeReason { UnknownSize, TooWide, TooTall, TooDeep, NoRoom }

/// <summary>Objet que la disposition n'a pas pu placer, avec la raison (jamais ignoré en silence).</summary>
public sealed record ArrangeNotPlaced(LayoutPlaceable Placeable, ArrangeReason Reason, string Detail);

/// <summary>Rail à créer : <see cref="Position"/> = coin haut-gauche, rail horizontal de longueur <see cref="Length"/>.</summary>
public sealed record ArrangedRail(int Index, Point2 Position, double Length);

public sealed record ArrangedDuct(Point2 Position, double Length);

/// <summary>Appareil à placer : sur un rail à créer (<see cref="NewRail"/> = indice) ou sur un rail existant (<see cref="ExistingRail"/>).</summary>
public sealed record ArrangedDevice(LayoutPlaceable Placeable, Point2 Position, Dimensions Size, int? NewRail, EntityId? ExistingRail);

/// <summary>
/// Résultat (sans effet sur le document) de la disposition automatique : ce qui serait créé et ce qui n'a pas tenu.
/// Sert d'aperçu avant application (<c>LayoutCommands.AutoArrange</c>).
/// </summary>
public sealed record ArrangePlan(IReadOnlyList<ArrangedRail> Rails, IReadOnlyList<ArrangedDuct> Ducts, IReadOnlyList<ArrangedDevice> Devices, IReadOnlyList<ArrangeNotPlaced> NotPlaced)
{
    public bool IsEmpty => Devices.Count == 0;
}

/// <summary>
/// Disposition automatique des appareils « À placer » sur la plaque de montage d'une armoire. Fonction pure et déterministe.
/// Méthode : (1) les rails horizontaux existants sont complétés après leur dernier appareil ; (2) le reste est rangé en rangées sous tout
/// l'existant (ou dans la zone), chaque rangée portant un rail neuf centré sur l'axe des appareils, une goulotte pleine largeur avant la première
/// rangée et après chacune. Ordre : <see cref="ArrangeOptions.Order"/> ; appareils jointifs à <see cref="ArrangeOptions.Gap"/> ; une nouvelle rangée
/// s'ouvre quand le rail est plein ; un appareil d'encombrement inconnu, trop large, trop haut, trop profond ou sans place est rendu avec sa raison.
/// Disposition indicative : aucun contrôle thermique ni normatif (le contrôle d'implantation reste géométrique).
/// </summary>
public static class LayoutArranger
{
    public static ArrangePlan Plan(LayoutContext ctx, EntityId enclosure, ArrangeOptions options)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Error() is { } oe) throw new ArgumentException("disposition invalide : " + oe);
        if (ctx.Entities.GetValueOrDefault(enclosure) is not Enclosure enc) throw new InvalidOperationException("armoire introuvable");
        if (enc.Error() is { } ee) throw new InvalidOperationException("armoire invalide : " + ee);

        const LayoutFace face = LayoutFace.MountingPlate;
        double margin = enc.Rules.EdgeMargin, gap = Math.Max(options.Gap, enc.Rules.MinGap);
        var area = new Rect2(margin, margin, Math.Max(0, enc.PlateWidth - (2 * margin)), Math.Max(0, enc.PlateHeight - (2 * margin)));

        var onFace = ctx.Items.Where(i => i.EnclosureId == enclosure && i.Face == face && i.Error() == null).ToList();
        if (options.Zone is { } zid)
        {
            var zone = onFace.FirstOrDefault(i => i.Id == zid && i.Kind == LayoutItemKind.Zone) ?? throw new InvalidOperationException("zone introuvable sur la plaque de cette armoire");
            var zr = LayoutSizes.Footprint(zone, LayoutSizes.Resolve(zone, ctx));
            double x0 = Math.Max(area.X, zr.X), y0 = Math.Max(area.Y, zr.Y), x1 = Math.Min(area.Right, zr.Right), y1 = Math.Min(area.Bottom, zr.Bottom);
            area = x1 > x0 && y1 > y0 ? new Rect2(x0, y0, x1 - x0, y1 - y0) : new Rect2(x0, y0, 0, 0);
        }

        // obstacles : tout ce qui est déjà sur la plaque (hors zones) ; chaque rang d'objets planifiés s'y ajoute
        var obstacles = new List<(LayoutItem Item, Rect2 Rect)>();
        foreach (var it in onFace)
        {
            if (it.Kind == LayoutItemKind.Zone) continue;
            var size = LayoutSizes.Resolve(it, ctx);
            if (size.IsKnown) obstacles.Add((it, LayoutSizes.Footprint(it, size)));
        }

        // objets à placer
        var placedIds = ctx.Items.Where(i => !i.IsOwn && i.Error() == null).Select(i => ctx.Target(i).DeviceId).Where(d => d != null).Select(d => d!.Value).ToHashSet();
        var candidates = ctx.Placeables.Where(p => !placedIds.Contains(p.DeviceId) && (options.Only == null || options.Only.Contains(p.DeviceId))).ToList();
        if (options.Order == ArrangeOrder.Function)
            candidates = candidates.Select((p, i) => (p, i)).OrderBy(x => FunctionKey(x.p.Tag), StringComparer.Ordinal).ThenBy(x => x.i).Select(x => x.p).ToList();

        var notPlaced = new List<ArrangeNotPlaced>();
        var queue = new List<(LayoutPlaceable P, ResolvedSize Size)>();
        foreach (var p in candidates)
        {
            var probe = new LayoutItem { Id = default, EnclosureId = enclosure, Face = face, Kind = p.Kind, Target = p.Target };
            var size = LayoutSizes.Resolve(probe, ctx);
            if (!size.IsKnown) { notPlaced.Add(new(p, ArrangeReason.UnknownSize, size.Detail)); continue; }
            if (size.Width > area.Width + LayoutChecker.Eps) { notPlaced.Add(new(p, ArrangeReason.TooWide, $"{LayoutText.Num(size.Width)} > {LayoutText.Num(area.Width)}")); continue; }
            if (size.Height > area.Height + LayoutChecker.Eps) { notPlaced.Add(new(p, ArrangeReason.TooTall, $"{LayoutText.Num(size.Height)} > {LayoutText.Num(area.Height)}")); continue; }
            queue.Add((p, size));
        }

        var devices = new List<ArrangedDevice>();
        var rails = new List<ArrangedRail>();
        var ducts = new List<ArrangedDuct>();
        int next = 0;
        bool Deep(ResolvedSize s, double railDepth) => enc.UsableDepth > 0 && s.Depth + railDepth > enc.UsableDepth + LayoutChecker.Eps;

        // (1) rails horizontaux existants, par Y puis X
        foreach (var rail in obstacles.Where(o => o.Item.Kind == LayoutItemKind.Rail && o.Item.Rotation is Rotation90.R0 or Rotation90.R180).OrderBy(o => o.Rect.Y).ThenBy(o => o.Rect.X).ThenBy(o => o.Item.Id.Value).ToList())
        {
            if (next >= queue.Count) break;
            var mounted = obstacles.Where(o => o.Item.MountedOn == rail.Item.Id).ToList();
            if (ctx.Items.Any(i => i.MountedOn == rail.Item.Id && i.Error() == null && !LayoutSizes.Resolve(i, ctx).IsKnown)) continue;   // appareil d'encombrement inconnu : emprise incertaine
            double cursor = mounted.Count == 0 ? rail.Rect.X : mounted.Max(m => m.Rect.Right) + gap;
            double axis = rail.Rect.Y + (rail.Rect.Height / 2);
            double railDepth = LayoutSizes.Resolve(rail.Item, ctx).Depth;
            while (next < queue.Count)
            {
                var (p, size) = queue[next];
                if (Deep(size, railDepth)) { notPlaced.Add(new(p, ArrangeReason.TooDeep, $"{LayoutText.Num(size.Depth + railDepth, 3)} > {LayoutText.Num(enc.UsableDepth, 3)}")); next++; continue; }
                var rect = new Rect2(cursor, axis - (size.Height / 2), size.Width, size.Height);
                if (rect.Right > rail.Rect.Right + LayoutChecker.Eps) break;                       // rail plein
                if (rect.X < area.X - LayoutChecker.Eps || rect.Right > area.Right + LayoutChecker.Eps || rect.Y < area.Y - LayoutChecker.Eps || rect.Bottom > area.Bottom + LayoutChecker.Eps) break;
                if (Collides(rect, obstacles, rail.Item.Id, gap)) break;
                devices.Add(new ArrangedDevice(p, new Point2(rect.X, rect.Y), new Dimensions(size.Width, size.Height, size.Depth), null, rail.Item.Id));
                obstacles.Add((new LayoutItem { Id = default, EnclosureId = enclosure, MountedOn = rail.Item.Id, Kind = p.Kind, Target = p.Target }, rect));
                cursor = rect.Right + gap;
                next++;
            }
        }

        // (2) rangées neuves sous tout l'existant
        double top = area.Y;
        foreach (var o in obstacles) if (o.Rect.Bottom + gap > top && o.Rect.Intersects(area)) top = Math.Max(top, o.Rect.Bottom + gap);
        bool ductOn = options.DuctHeight > 0;
        double y = top;
        bool first = true;
        while (next < queue.Count)
        {
            // appareils de la rangée : au plus ce qui tient sur la largeur
            var row = new List<(LayoutPlaceable P, ResolvedSize Size)>();
            double x = area.X;
            while (next < queue.Count)
            {
                var (p, size) = queue[next];
                if (Deep(size, options.RailDepth)) { notPlaced.Add(new(p, ArrangeReason.TooDeep, $"{LayoutText.Num(size.Depth + options.RailDepth, 3)} > {LayoutText.Num(enc.UsableDepth, 3)}")); next++; continue; }
                if (row.Count > 0 && x + size.Width > area.Right + LayoutChecker.Eps) break;
                row.Add((p, size));
                x += size.Width + gap;
                next++;
            }
            if (row.Count == 0) break;
            double band = Math.Max(row.Max(r => r.Size.Height), options.RailHeight);
            double need = (first && ductOn ? options.DuctHeight + gap : 0) + band + (ductOn ? gap + options.DuctHeight : 0);
            if (y + need > area.Bottom + LayoutChecker.Eps)
            {
                foreach (var r in row) notPlaced.Add(new(r.P, ArrangeReason.NoRoom, "plus de place sur la plaque"));
                break;
            }
            if (first && ductOn)
            {
                ducts.Add(new ArrangedDuct(new Point2(area.X, y), area.Width));
                y += options.DuctHeight + gap;
            }
            first = false;
            double axis = y + (band / 2), cursor = area.X;
            int railIndex = rails.Count;
            foreach (var (p, size) in row)
            {
                devices.Add(new ArrangedDevice(p, new Point2(cursor, axis - (size.Height / 2)), new Dimensions(size.Width, size.Height, size.Depth), railIndex, null));
                cursor += size.Width + gap;
            }
            rails.Add(new ArrangedRail(railIndex, new Point2(area.X, axis - (options.RailHeight / 2)), cursor - gap - area.X));
            y += band + gap;
            if (ductOn)
            {
                ducts.Add(new ArrangedDuct(new Point2(area.X, y), area.Width));
                y += options.DuctHeight + gap;
            }
        }
        for (; next < queue.Count; next++) notPlaced.Add(new(queue[next].P, ArrangeReason.NoRoom, "plus de place sur la plaque"));
        return new ArrangePlan(rails, ducts, devices, notPlaced);
    }

    /// <summary>Vrai si <paramref name="rect"/> (élargi de l'écart) chevauche un obstacle, hors le rail qui porte l'appareil.</summary>
    private static bool Collides(Rect2 rect, List<(LayoutItem Item, Rect2 Rect)> obstacles, EntityId rail, double gap)
    {
        foreach (var (item, r) in obstacles)
        {
            if (item.Id == rail) continue;
            double dx = Math.Max(0, Math.Max(rect.X - r.Right, r.X - rect.Right));
            double dy = Math.Max(0, Math.Max(rect.Y - r.Bottom, r.Y - rect.Bottom));
            bool overlap = Math.Min(rect.Right, r.Right) - Math.Max(rect.X, r.X) > LayoutChecker.Eps && Math.Min(rect.Bottom, r.Bottom) - Math.Max(rect.Y, r.Y) > LayoutChecker.Eps;
            if (overlap) return true;
            if (gap > 0 && item.MountedOn != rail && Math.Sqrt((dx * dx) + (dy * dy)) < gap - LayoutChecker.Eps) return true;
        }
        return false;
    }

    /// <summary>Lettres de fonction d'un repère (« -KM12 » → « KM »), « ~ » (après toutes les lettres) si le repère n'en a pas.</summary>
    private static string FunctionKey(string tag)
    {
        var t = (tag ?? "").Trim().TrimStart('-', '=', '+', ' ');
        int n = 0;
        while (n < t.Length && char.IsAsciiLetter(t[n])) n++;
        return n == 0 ? "~" : t[..n].ToUpperInvariant();
    }
}
