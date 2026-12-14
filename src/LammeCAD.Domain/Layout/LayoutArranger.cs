using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Layout;

/// <summary>Ordre de la disposition automatique : repère naturel (K1, K2, K10…) ou regroupement par lettre de fonction (K…, Q…, X…) puis repère.</summary>
public enum ArrangeOrder { Tag, Function }

/// <summary>Sens des rails créés par la disposition automatique de la plaque : rails horizontaux (appareils côte à côte) ou verticaux (appareils empilés).</summary>
public enum ArrangeDirection { Horizontal, Vertical }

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
    /// <summary>Zone (élément <see cref="LayoutItemKind.Zone"/> de la face) qui borne la disposition ; nul : toute la face.</summary>
    public EntityId? Zone { get; init; }
    /// <summary>Objets à placer (<see cref="LayoutPlaceable.DeviceId"/>) ; nul : tous ceux de la liste « À placer » (sur la face avant : ceux de famille bouton, voyant ou IHM).</summary>
    public IReadOnlySet<EntityId>? Only { get; init; }
    /// <summary>Indice (1 à n) de la plaque de montage ou, avec <see cref="FrontPanel"/>, de la porte.</summary>
    public int Sheet { get; init; } = 1;
    /// <summary>Rails horizontaux (défaut) ou verticaux. Sans effet sur la face avant.</summary>
    public ArrangeDirection Direction { get; init; }
    /// <summary>Avec <see cref="Zone"/> : ne dispose que les objets affectés à la zone (<see cref="LayoutZones.Assigned"/>), pas ceux de toute la liste « À placer ».</summary>
    public bool ZoneMembersOnly { get; init; }
    /// <summary>Face avant (porte) : boutons, voyants et IHM rangés en grille, sans rail ni goulotte ni contrôle de profondeur.</summary>
    public bool FrontPanel { get; init; }
    /// <summary>
    /// Goulottes latérales : une goulotte le long de chaque bord de la face, perpendiculaire aux rails (verticales pour des rails horizontaux), de la
    /// section de <see cref="DuctHeight"/> × <see cref="DuctDepth"/> ; les rangées sont rangées entre elles. Seulement sur une face sans autre élément
    /// (hors zones) et avec goulottes ; sans effet sur la face avant.
    /// </summary>
    public bool SideDucts { get; init; }

    /// <summary>Message d'erreur, ou nul si les paramètres sont valides.</summary>
    public string? Error() =>
        LayoutLimits.Finite(Gap, 0, LayoutLimits.MaxRule, "espacement")
        ?? (FrontPanel ? LayoutLimits.Finite(RailHeight, 0, LayoutLimits.MaxSize, "hauteur du rail") : LayoutLimits.Finite(RailHeight, 0, LayoutLimits.MaxSize, "hauteur du rail", true))
        ?? (FrontPanel ? LayoutLimits.Finite(RailDepth, 0, LayoutLimits.MaxSize, "profondeur du rail") : LayoutLimits.Finite(RailDepth, 0, LayoutLimits.MaxSize, "profondeur du rail", true))
        ?? LayoutLimits.Finite(DuctHeight, 0, LayoutLimits.MaxSize, "hauteur de la goulotte")
        ?? (DuctHeight > 0 ? LayoutLimits.Finite(DuctDepth, 0, LayoutLimits.MaxSize, "profondeur de la goulotte", true) : null)
        ?? (Sheet >= 1 && Sheet <= LayoutLimits.MaxSheets ? null : $"indice de plaque ou de porte hors [1, {LayoutLimits.MaxSheets}] : {Sheet}")
        ?? (Enum.IsDefined(Direction) ? null : $"sens de rail invalide : {(int)Direction}")
        ?? LayoutLimits.Text(RailLabel, "libellé du rail") ?? LayoutLimits.Text(DuctLabel, "libellé de la goulotte");
}

public enum ArrangeReason { UnknownSize, TooWide, TooTall, TooDeep, NoRoom }

/// <summary>Objet que la disposition n'a pas pu placer, avec la raison (jamais ignoré en silence).</summary>
public sealed record ArrangeNotPlaced(LayoutPlaceable Placeable, ArrangeReason Reason, string Detail);

/// <summary>
/// Rail à créer : <see cref="Position"/> = coin haut-gauche de l'emprise sur la face, <see cref="Length"/> = longueur.
/// <see cref="Vertical"/> : rail vertical (créé en rotation 90°, l'emprise fait <c>hauteur de rail</c> de large et <see cref="Length"/> de haut).
/// </summary>
public sealed record ArrangedRail(int Index, Point2 Position, double Length, bool Vertical = false);

/// <summary>Goulotte à créer (mêmes conventions que <see cref="ArrangedRail"/>).</summary>
public sealed record ArrangedDuct(Point2 Position, double Length, bool Vertical = false);

/// <summary>Appareil à placer : sur un rail à créer (<see cref="NewRail"/> = indice) ou sur un rail existant (<see cref="ExistingRail"/>).</summary>
public sealed record ArrangedDevice(LayoutPlaceable Placeable, Point2 Position, Dimensions Size, int? NewRail, EntityId? ExistingRail);

/// <summary>
/// Résultat (sans effet sur le document) de la disposition automatique : ce qui serait créé et ce qui n'a pas tenu.
/// Sert d'aperçu avant application (<c>LayoutCommands.AutoArrange</c>). <see cref="Face"/> et <see cref="Sheet"/> : face visée.
/// </summary>
public sealed record ArrangePlan(IReadOnlyList<ArrangedRail> Rails, IReadOnlyList<ArrangedDuct> Ducts, IReadOnlyList<ArrangedDevice> Devices, IReadOnlyList<ArrangeNotPlaced> NotPlaced)
{
    public LayoutFace Face { get; init; } = LayoutFace.MountingPlate;
    public int Sheet { get; init; } = 1;
    public bool IsEmpty => Devices.Count == 0;
}

/// <summary>
/// Disposition automatique des appareils « À placer » sur une plaque de montage (ou la face avant) d'une armoire. Fonction pure et déterministe.
/// Méthode : (1) les rails existants du sens choisi sont complétés après leur dernier appareil ; (2) le reste est rangé en rangées (ou colonnes en
/// sens vertical) à la suite de tout l'existant (ou dans la zone), chaque rangée portant un rail neuf centré sur l'axe des appareils, une goulotte
/// avant la première rangée et après chacune. Le sens vertical est le même algorithme sur la face transposée (X↔Y). Face avant : mêmes rangées sans rail.
/// Ordre : <see cref="ArrangeOptions.Order"/> ; appareils jointifs à <see cref="ArrangeOptions.Gap"/> ; une nouvelle rangée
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

        bool front = options.FrontPanel;
        var face = front ? LayoutFace.Front : LayoutFace.MountingPlate;
        int sheet = options.Sheet;
        if (sheet > enc.SheetCount(face)) throw new InvalidOperationException($"{(front ? "porte" : "plaque")} {sheet} absente de l'armoire ({enc.SheetCount(face)})");
        bool vertical = !front && options.Direction == ArrangeDirection.Vertical;
        double margin = enc.Rules.EdgeMargin, gap = Math.Max(options.Gap, enc.Rules.MinGap);
        var area = new Rect2(margin, margin, Math.Max(0, enc.FaceWidth(face, sheet) - (2 * margin)), Math.Max(0, enc.FaceHeight(face, sheet) - (2 * margin)));

        var onFace = ctx.Items.Where(i => i.EnclosureId == enclosure && i.Face == face && i.Sheet == sheet && i.Error() == null).ToList();
        IReadOnlyList<EntityId>? zoneOnly = null;
        if (options.ZoneMembersOnly && options.Zone == null) throw new ArgumentException("disposition invalide : le filtre par zone exige une zone");
        if (options.Zone is { } zid)
        {
            var zone = onFace.FirstOrDefault(i => i.Id == zid && i.Kind == LayoutItemKind.Zone) ?? throw new InvalidOperationException("zone introuvable sur la face de cette armoire");
            if (options.ZoneMembersOnly) zoneOnly = LayoutZones.Assigned(zone);
            var zr = LayoutSizes.Footprint(zone, LayoutSizes.Resolve(zone, ctx));
            double x0 = Math.Max(area.X, zr.X), y0 = Math.Max(area.Y, zr.Y), x1 = Math.Min(area.Right, zr.Right), y1 = Math.Min(area.Bottom, zr.Bottom);
            area = x1 > x0 && y1 > y0 ? new Rect2(x0, y0, x1 - x0, y1 - y0) : new Rect2(x0, y0, 0, 0);
        }

        // Le sens vertical est traité sur la face transposée : X↔Y des emprises, de la zone et des tailles ; rails et goulottes sont retransposés en sortie.
        Rect2 T(Rect2 r) => vertical ? new Rect2(r.Y, r.X, r.Height, r.Width) : r;
        (double W, double H) TS(double w, double h) => vertical ? (h, w) : (w, h);
        var realArea = area;
        area = T(area);
        var ducts = new List<ArrangedDuct>();
        // goulottes latérales (face vide seulement) : réservées de part et d'autre, les rangées tiennent entre elles
        if (options.SideDucts && !front && options.DuctHeight > 0 && !onFace.Any(i => i.Kind != LayoutItemKind.Zone) && area.Width > (2 * (options.DuctHeight + gap)))
        {
            foreach (var x in new[] { area.X, area.Right - options.DuctHeight })
            {
                var side = T(new Rect2(x, area.Y, options.DuctHeight, area.Height));
                ducts.Add(new ArrangedDuct(new Point2(side.X, side.Y), vertical ? side.Width : side.Height, !vertical));
            }
            area = new Rect2(area.X + options.DuctHeight + gap, area.Y, area.Width - (2 * (options.DuctHeight + gap)), area.Height);
            realArea = T(area);
        }

        // obstacles : tout ce qui est déjà sur la face (hors zones) ; chaque rang d'objets planifiés s'y ajoute
        var obstacles = new List<(LayoutItem Item, Rect2 Rect)>();
        foreach (var it in onFace)
        {
            if (it.Kind == LayoutItemKind.Zone) continue;
            var size = LayoutSizes.Resolve(it, ctx);
            if (size.IsKnown) obstacles.Add((it, T(LayoutSizes.Footprint(it, size))));
        }

        // objets à placer
        var placedIds = ctx.Items.Where(i => !i.IsOwn && i.Error() == null).Select(i => ctx.Target(i).DeviceId).Where(d => d != null).Select(d => d!.Value).ToHashSet();
        var candidates = ctx.Placeables.Where(p => !placedIds.Contains(p.DeviceId) && (options.Only == null || options.Only.Contains(p.DeviceId))).ToList();
        if (zoneOnly != null) candidates = candidates.Where(p => zoneOnly.Contains(p.DeviceId)).ToList();
        else if (options.Only == null)
        {
            // Sans choix explicite : la face avant reçoit boutons, voyants et IHM ; la plaque reçoit le reste.
            candidates = candidates.Where(p => LayoutGlyphs.IsFrontPanel(LayoutGlyphs.FamilyOf(Probe(p), ctx)) == front).ToList();
        }
        if (options.Order == ArrangeOrder.Function)
            candidates = candidates.Select((p, i) => (p, i)).OrderBy(x => FunctionKey(x.p.Tag), StringComparer.Ordinal).ThenBy(x => x.i).Select(x => x.p).ToList();

        LayoutItem Probe(LayoutPlaceable p) => new() { Id = default, EnclosureId = enclosure, Face = face, Sheet = sheet, Kind = p.Kind, Target = p.Target };

        var notPlaced = new List<ArrangeNotPlaced>();
        var queue = new List<(LayoutPlaceable P, ResolvedSize Size)>();     // tailles réelles
        foreach (var p in candidates)
        {
            var size = LayoutSizes.Resolve(Probe(p), ctx);
            if (!size.IsKnown) { notPlaced.Add(new(p, ArrangeReason.UnknownSize, size.Detail)); continue; }
            if (size.Width > realArea.Width + LayoutChecker.Eps) { notPlaced.Add(new(p, ArrangeReason.TooWide, $"{LayoutText.Num(size.Width)} > {LayoutText.Num(realArea.Width)}")); continue; }
            if (size.Height > realArea.Height + LayoutChecker.Eps) { notPlaced.Add(new(p, ArrangeReason.TooTall, $"{LayoutText.Num(size.Height)} > {LayoutText.Num(realArea.Height)}")); continue; }
            queue.Add((p, size));
        }

        var devices = new List<ArrangedDevice>();
        var rails = new List<ArrangedRail>();
        int next = 0;
        bool Deep(ResolvedSize s, double railDepth) => !front && enc.UsableDepth > 0 && s.Depth + railDepth > enc.UsableDepth + LayoutChecker.Eps;
        double railHeight = front ? 0 : options.RailHeight, railDepthNew = front ? 0 : options.RailDepth;
        double ductHeight = front ? 0 : options.DuctHeight;

        // (1) rails existants du sens choisi (horizontaux ; verticaux = horizontaux de la face transposée), par Y puis X (transposés)
        bool IsAlong(LayoutItem r) => vertical ? r.Rotation is Rotation90.R90 or Rotation90.R270 : r.Rotation is Rotation90.R0 or Rotation90.R180;
        if (!front)
            foreach (var rail in obstacles.Where(o => o.Item.Kind == LayoutItemKind.Rail && IsAlong(o.Item)).OrderBy(o => o.Rect.Y).ThenBy(o => o.Rect.X).ThenBy(o => o.Item.Id.Value).ToList())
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
                    var (tw, th) = TS(size.Width, size.Height);
                    var rect = new Rect2(cursor, axis - (th / 2), tw, th);
                    if (rect.Right > rail.Rect.Right + LayoutChecker.Eps) break;                       // rail plein
                    if (rect.X < area.X - LayoutChecker.Eps || rect.Right > area.Right + LayoutChecker.Eps || rect.Y < area.Y - LayoutChecker.Eps || rect.Bottom > area.Bottom + LayoutChecker.Eps) break;
                    if (Collides(rect, obstacles, rail.Item.Id, gap)) break;
                    var real = T(rect);
                    devices.Add(new ArrangedDevice(p, new Point2(real.X, real.Y), new Dimensions(size.Width, size.Height, size.Depth), null, rail.Item.Id));
                    obstacles.Add((new LayoutItem { Id = default, EnclosureId = enclosure, MountedOn = rail.Item.Id, Kind = p.Kind, Target = p.Target }, rect));
                    cursor = rect.Right + gap;
                    next++;
                }
            }

        // (2) rangées neuves à la suite de tout l'existant
        double top = area.Y;
        foreach (var o in obstacles) if (o.Rect.Bottom + gap > top && o.Rect.Intersects(area)) top = Math.Max(top, o.Rect.Bottom + gap);
        bool ductOn = ductHeight > 0;
        double y = top;
        bool first = true;
        while (next < queue.Count)
        {
            // appareils de la rangée : au plus ce qui tient sur la largeur (transposée en sens vertical)
            var row = new List<(LayoutPlaceable P, ResolvedSize Size, double W, double H)>();
            double x = area.X;
            while (next < queue.Count)
            {
                var (p, size) = queue[next];
                if (Deep(size, railDepthNew)) { notPlaced.Add(new(p, ArrangeReason.TooDeep, $"{LayoutText.Num(size.Depth + railDepthNew, 3)} > {LayoutText.Num(enc.UsableDepth, 3)}")); next++; continue; }
                var (tw, th) = TS(size.Width, size.Height);
                if (row.Count > 0 && x + tw > area.Right + LayoutChecker.Eps) break;
                row.Add((p, size, tw, th));
                x += tw + gap;
                next++;
            }
            if (row.Count == 0) break;
            double band = Math.Max(row.Max(r => r.H), railHeight);
            double need = (first && ductOn ? ductHeight + gap : 0) + band + (ductOn ? gap + ductHeight : 0);
            if (y + need > area.Bottom + LayoutChecker.Eps)
            {
                foreach (var r in row) notPlaced.Add(new(r.P, ArrangeReason.NoRoom, front ? "plus de place sur la porte" : "plus de place sur la plaque"));
                break;
            }
            if (first && ductOn)
            {
                ducts.Add(Duct(new Rect2(area.X, y, area.Width, ductHeight)));
                y += ductHeight + gap;
            }
            first = false;
            double axis = y + (band / 2), cursor = area.X;
            int railIndex = rails.Count;
            foreach (var (p, size, tw, th) in row)
            {
                var real = T(new Rect2(cursor, axis - (th / 2), tw, th));
                devices.Add(new ArrangedDevice(p, new Point2(real.X, real.Y), new Dimensions(size.Width, size.Height, size.Depth), front ? null : railIndex, null));
                cursor += tw + gap;
            }
            if (!front)
            {
                var rr = T(new Rect2(area.X, axis - (railHeight / 2), cursor - gap - area.X, railHeight));
                rails.Add(new ArrangedRail(railIndex, new Point2(rr.X, rr.Y), vertical ? rr.Height : rr.Width, vertical));
            }
            y += band + gap;
            if (ductOn)
            {
                ducts.Add(Duct(new Rect2(area.X, y, area.Width, ductHeight)));
                y += ductHeight + gap;
            }
        }
        for (; next < queue.Count; next++) notPlaced.Add(new(queue[next].P, ArrangeReason.NoRoom, front ? "plus de place sur la porte" : "plus de place sur la plaque"));
        return new ArrangePlan(rails, ducts, devices, notPlaced) { Face = face, Sheet = sheet };

        ArrangedDuct Duct(Rect2 transposed)
        {
            var real = T(transposed);
            return new ArrangedDuct(new Point2(real.X, real.Y), vertical ? real.Height : real.Width, vertical);
        }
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
