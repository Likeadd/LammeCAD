using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.SingleLine;

/// <summary>Format des folios synoptiques (mm) : au moins <see cref="MinWidth"/> × <see cref="MinHeight"/>, au plus 10⁵.</summary>
public sealed record SynopticOptions(double Width = 420, double Height = 297)
{
    public const double MinWidth = 297, MinHeight = 210;

    internal void Validate()
    {
        if (!(double.IsFinite(Width) && Width is >= MinWidth and <= 1e5 && double.IsFinite(Height) && Height is >= MinHeight and <= 1e5))
            throw new ArgumentException($"format de synoptique invalide : {Width} × {Height}");
    }
}

/// <summary>
/// Synoptique multi-tableaux (spec 16 § 6, ADR-0019 § 6) : arbre d'alimentation des tableaux par <c>SupplyCircuit</c>, dessiné en
/// primitives (rectangles, polylignes, textes) sur le calque <see cref="Layer"/> : aucun symbole, aucune broche, donc aucun effet électrique.
/// Disposition déterministe et invariante par permutation ; pagination par sous-arbres (cadre de rappel « suite de X », renvoi « → page n »).
/// Calculs d'aide à la conception : à valider par une personne compétente (bandeau sur chaque page).
/// </summary>
public static class SynopticGenerator
{
    public const string Layer = "gen.syn";

    /// <summary>Plafond de pages générées en une transaction : au-delà, refus avec message (aucune page).</summary>
    public const int MaxPages = 500;
    public const double BoxWidth = 60, BoxHeight = 30, HGap = 15, LevelGap = 35;
    public const string BannerText = "Calculs d'aide à la conception, à valider par une personne compétente";

    /// <summary>Propriétaire constant des Id dérivés (pages <c>folio/k</c> et contenu).</summary>
    public static readonly EntityId Owner = new(new Guid("5d1a7c2e-4b0f-4c63-9a85-2f6e0b7d9c14"));

    private const double TreeTop = FolioFrame.InnerMargin + 30;
    private const double StepX = BoxWidth + HGap, StepY = BoxHeight + LevelGap;

    private sealed class Item
    {
        public required Board Board;
        public bool Recall;
        public List<Item> Kids { get; } = new();
        public Block? Cut;
        public int Level;
        public double Cx;
    }

    /// <summary>Unité de pagination : un arbre racine (<see cref="Parent"/> nul) ou la suite des enfants différés de <see cref="Parent"/>.</summary>
    private sealed class Block
    {
        public Board? Parent;
        public required List<Board> Children;
        public int SourcePage;
        public int Page;
    }

    private sealed class Page
    {
        public List<Item> Tops { get; } = new();
        public int Used;
    }

    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, SynopticOptions? options = null)
    {
        var o = options ?? new SynopticOptions();
        o.Validate();
        var model = new PowerModel(entities);
        var all = model.All;
        var b = new PageBuilder(Owner, Layer, FolioKind.Synoptic, new GeneratedFolioOptions(o.Width, o.Height));
        b.TitlesLike(t => t.StartsWith("Synoptique — page ", StringComparison.Ordinal));
        if (model.Boards.Count == 0) return b.Diff(all);

        var report = model.Run(false, false, new PowerOptions()).Report;
        var kids = model.Boards.Where(x => model.SupplyOf(x.Id) != null)
            .GroupBy(x => model.SupplyOf(x.Id)!.BoardId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => model.SupplyOf(x.Id)!.Order)
                .ThenBy(x => x.Tag, Comparer<string>.Create(PowerBalance.CompareNatural)).ThenBy(x => x.Id.Value).ToList());
        List<Board> KidsOf(Board x) => kids.GetValueOrDefault(x.Id) ?? new List<Board>();

        // Feuilles et hauteur de chaque sous-arbre : post-ordre ITÉRATIF (pile explicite) — une chaîne de 20 000 tableaux ne doit pas épuiser la pile.
        var leavesMemo = new Dictionary<EntityId, int>();
        var heightMemo = new Dictionary<EntityId, int>();
        {
            var stack = new Stack<(Board B, int I)>();
            var onStack = new HashSet<EntityId>();
            foreach (var root in model.Boards)
            {
                if (leavesMemo.ContainsKey(root.Id) || !onStack.Add(root.Id)) continue;
                stack.Push((root, 0));
                while (stack.Count > 0)
                {
                    var (bd, i) = stack.Pop();
                    var ks = KidsOf(bd);
                    if (i < ks.Count)
                    {
                        stack.Push((bd, i + 1));
                        var k = ks[i];
                        if (!leavesMemo.ContainsKey(k.Id) && onStack.Add(k.Id)) stack.Push((k, 0));   // arête de boucle : traitée comme feuille
                    }
                    else
                    {
                        leavesMemo[bd.Id] = ks.Count == 0 ? 1 : ks.Sum(k => leavesMemo.GetValueOrDefault(k.Id, 1));
                        heightMemo[bd.Id] = 1 + ks.Select(k => heightMemo.GetValueOrDefault(k.Id, 0)).DefaultIfEmpty(0).Max();
                        onStack.Remove(bd.Id);
                    }
                }
            }
        }
        int Leaves(Board x) => leavesMemo.GetValueOrDefault(x.Id, 1);
        int Height(Board x) => heightMemo.GetValueOrDefault(x.Id, 1);

        int leafCap = (int)Math.Max(1, Math.Floor((o.Width - (2 * FolioFrame.InnerMargin)) / StepX));
        int depthCap = (int)Math.Max(2, Math.Floor((o.Height - FolioFrame.InnerMargin - 45) / StepY));

        // ---- pagination ----
        Item Place(Board x, int depthLeft, int budget)
        {
            var it = new Item { Board = x };
            PlaceKids(it, KidsOf(x), depthLeft - 1, budget);
            return it;
        }
        void PlaceKids(Item it, List<Board> list, int depthLeft, int budget)
        {
            int used = 0, i = 0;
            if (depthLeft >= 1)
                for (; i < list.Count; i++)
                {
                    int rem = budget - used;
                    bool fits = Leaves(list[i]) <= rem && Height(list[i]) <= depthLeft;
                    if (!fits && used > 0) break;                 // sous-arbre entier ou rien, sauf le premier (coupé)
                    var child = Place(list[i], depthLeft, rem);
                    it.Kids.Add(child);
                    used += Count(child);
                }
            if (i < list.Count) it.Cut = new Block { Parent = it.Board, Children = list.Skip(i).ToList() };
        }
        static int Count(Item it) => it.Kids.Count == 0 ? 1 : it.Kids.Sum(Count);
        static IEnumerable<Item> Walk(Item it) => new[] { it }.Concat(it.Kids.SelectMany(Walk));

        var queue = model.Boards.Where(x => model.SupplyOf(x.Id) == null).Select(x => new Block { Children = new List<Board> { x } }).ToList();
        var pages = new List<Page>();
        for (int qi = 0; qi < queue.Count; qi++)
        {
            var blk = queue[qi];
            bool blockFits(int rem) => blk.Parent == null
                ? Leaves(blk.Children[0]) <= rem && Height(blk.Children[0]) <= depthCap
                : blk.Children.Sum(Leaves) <= rem && 1 + blk.Children.Max(Height) <= depthCap;
            var page = pages.Count > 0 && blk.SourcePage < pages.Count && blockFits(leafCap - pages[^1].Used) ? pages[^1] : null;
            if (page == null)
            {
                if (pages.Count >= MaxPages) throw new SynopticLimitException($"plus de {MaxPages} pages de synoptique : projet trop grand pour un synoptique unique, aucune page générée");
                page = new Page(); pages.Add(page);
            }
            int budget = leafCap - page.Used;
            Item top;
            if (blk.Parent == null) top = Place(blk.Children[0], depthCap, budget);
            else
            {
                top = new Item { Board = blk.Parent, Recall = true };
                PlaceKids(top, blk.Children, depthCap - 1, budget);
            }
            // progrès garanti : le premier enfant d'un bloc est toujours placé (budget ≥ 1, profondeur ≥ 1 car depthCap ≥ 2)
            blk.Page = pages.Count;
            page.Tops.Add(top);
            page.Used += Count(top);
            foreach (var it in Walk(top).Where(i => i.Cut != null)) { it.Cut!.SourcePage = blk.Page; queue.Add(it.Cut); }
        }

        // ---- dessin ----
        string Plus(string loc) => loc.Length == 0 ? "" : loc.StartsWith('+') ? loc : "+" + loc;
        var nat = Comparer<string>.Create(PowerBalance.CompareNatural);
        var enclosures = all.Values.OfType<Enclosure>().Where(e => e.BoardId != null)
            .GroupBy(e => e.BoardId!.Value).ToDictionary(g => g.Key, g => g.OrderBy(e => e.Location, nat).ThenBy(e => e.Id.Value).First());
        var issueOrder = new[]
        {
            (PowerIssueKind.MissingSupplyCircuit, "alimentation introuvable"), (PowerIssueKind.SupplyCycle, "boucle d'alimentation"),
            (PowerIssueKind.BoardOverload, "surcharge"), (PowerIssueKind.PhaseImbalance, "déséquilibre"), (PowerIssueKind.ProvisionalCurrent, "Ib provisoire"),
            (PowerIssueKind.SupplyMismatch, "alimentation incohérente"), (PowerIssueKind.VoltageMismatch, "tension incohérente"), (PowerIssueKind.DuplicateBoardTag, "repère en double"),
        };
        static string Cut(string s, int max) => s.Length <= max ? s : string.Concat(s.AsSpan(0, Math.Max(0, max - 1)), "…");

        for (int pi = 0; pi < pages.Count; pi++)
        {
            int n = pi + 1;
            var f = b.NewPage($"Synoptique {n}", $"Synoptique — page {n}");
            double x0 = FolioFrame.InnerMargin;
            b.Text(f, "h", "title", x0 + 2, x0 + 8, $"Synoptique — page {n}", 5);
            b.Text(f, "h", "banner", x0 + 2, o.Height - x0 - 3, BannerText, 2.5);

            int slot = 0;
            void Layout(Item it, int level)
            {
                it.Level = level;
                if (it.Kids.Count == 0) { it.Cx = x0 + (slot * StepX) + (BoxWidth / 2); slot++; return; }
                foreach (var k in it.Kids) Layout(k, level + 1);
                it.Cx = (it.Kids[0].Cx + it.Kids[^1].Cx) / 2;
            }
            foreach (var top in pages[pi].Tops) Layout(top, 0);

            void Draw(Item it)
            {
                var bd = it.Board;
                double x = it.Cx - (BoxWidth / 2), y = TreeTop + (it.Level * StepY);
                var s = (it.Recall ? "r" : "b") + bd.Id;
                b.Content.Add(new GraphicShape
                {
                    Id = DerivedId.Of(Owner, $"{f}/{s}/frame"), FolioId = f, Layer = Layer, Kind = ShapeKind.Rect,
                    Points = new[] { new Point2(x, y), new Point2(x + BoxWidth, y + BoxHeight) }.ToValueList(),
                    Stroke = new Stroke(0.35, 0xFF000000, it.Recall ? DashStyle.Dash : DashStyle.Solid),
                });
                if (it.Recall) b.Text(f, s, "t0", x + 2, y + 5, Cut($"suite de {bd.Tag}", 28), 3.5);
                else
                {
                    var bp = report.Board(bd.Id);
                    b.Text(f, s, "t0", x + 2, y + 5, Cut(bd.Description.Trim().Length > 0 ? $"{bd.Tag} — {bd.Description.Trim()}" : bd.Tag, 28), 3.5);
                    var loc = new List<string>();
                    if (Plus(bd.Location.Trim()) is { Length: > 0 } pl) loc.Add(pl);
                    if (enclosures.GetValueOrDefault(bd.Id) is { } enc && Plus(enc.Location.Trim()) is { Length: > 0 } el) loc.Add($"armoire {el}");
                    b.Text(f, s, "t1", x + 2, y + 10, Cut(string.Join(" — ", loc), 40), 2.5);
                    b.Text(f, s, "t2", x + 2, y + 15, Cut($"{PowerBalance.F(bd.Voltage)} V — {(bd.PhaseCount == 3 ? "Tri" : "Mono")} — {SingleLineGenerator.EarthingText(bd.Earthing)}", 40), 2.5);
                    var amps = new List<string>();
                    if (bd.RatedCurrent > 0) amps.Add($"In {PowerBalance.F(bd.RatedCurrent)} A");
                    amps.Add(bp == null ? "Ib —" : $"Ib {PowerBalance.F(bp.DesignCurrent)} A");
                    b.Text(f, s, "t3", x + 2, y + 20, Cut(string.Join(" — ", amps), 40), 2.5);
                    var subject = report.Issues.Where(i => i.Subject == bd.Id).Select(i => i.Kind).ToHashSet();
                    b.Text(f, s, "t4", x + 2, y + 25, Cut(string.Join(", ", issueOrder.Where(p => subject.Contains(p.Item1)).Select(p => p.Item2)), 40), 2.2);
                }

                double bottom = y + BoxHeight;
                foreach (var k in it.Kids)
                {
                    double ct = TreeTop + (k.Level * StepY), my = bottom + (LevelGap / 2);
                    var ks = (k.Recall ? "r" : "b") + k.Board.Id;
                    b.Shape(f, ks, "link", ShapeKind.Polyline, 0, false, new Point2(it.Cx, bottom), new Point2(it.Cx, my), new Point2(k.Cx, my), new Point2(k.Cx, ct));
                    if (model.SupplyOf(k.Board.Id) is { } c)
                    {
                        b.Text(f, ks, "l1", k.Cx + 2, ct - 9, Cut(string.Join(" — ", new[] { c.Tag.Trim(), CircuitTable.ProtectionText(c.Protection) }.Where(t => t.Length > 0)), 50), 2.2);
                        var cable = new List<string>();
                        if (c.Cable.Reference.Trim().Length > 0) cable.Add(c.Cable.Reference.Trim());
                        if (c.Cable.CrossSection > 0) cable.Add($"{CableCheck.Mm(c.Cable.CrossSection)} mm²");
                        if (c.Cable.Length > 0) cable.Add($"{CableCheck.Mm(c.Cable.Length)} m");
                        b.Text(f, ks, "l2", k.Cx + 2, ct - 5, Cut(string.Join(" ", cable), 50), 2.2);
                    }
                    Draw(k);
                }
                if (it.Cut is { } cut)
                {
                    double sx = x + BoxWidth - 10;
                    b.Content.Add(new GraphicShape
                    {
                        Id = DerivedId.Of(Owner, $"{f}/{s}/stub"), FolioId = f, Layer = Layer, Kind = ShapeKind.Line,
                        Points = new[] { new Point2(sx, bottom), new Point2(sx, bottom + 12) }.ToValueList(), Stroke = new Stroke(0.25, 0xFF000000, DashStyle.Dash),
                    });
                    b.Text(f, s, "cut", sx + 2, bottom + 8, $"→ page {cut.Page}", 2.5);
                }
            }
            foreach (var top in pages[pi].Tops) Draw(top);
        }
        return b.Diff(all);
    }
}

/// <summary>Synoptique refusé parce qu'il dépasse une borne (<see cref="SynopticGenerator.MaxPages"/>) : le message est destiné à l'utilisateur.</summary>
public sealed class SynopticLimitException(string message) : Exception(message);
