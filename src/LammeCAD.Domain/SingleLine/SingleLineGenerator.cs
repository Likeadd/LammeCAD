using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.SingleLine;

/// <summary>Format des folios unifilaires (mm). <see cref="Width"/> ∈ [200, 10⁵], <see cref="Height"/> ∈ [<see cref="MinHeight"/>, 10⁵].</summary>
public sealed record SingleLineOptions(double Width = 420, double Height = 297)
{
    /// <summary>Cartouche de valeurs jusqu'à y = 210, puis au moins 40 mm de désignation verticale avant la marge.</summary>
    public const double MinHeight = 265;

    /// <summary>max(1, ⌊(Width − 30 − 50) / 40⌋) : 8 départs par page A3.</summary>
    public int FeedersPerPage => (int)Math.Clamp(Math.Floor((Width - (2 * FolioFrame.InnerMargin) - 50) / SingleLineGenerator.Pitch), 1, int.MaxValue);

    internal void Validate()
    {
        if (!(double.IsFinite(Width) && Width is >= 200 and <= 1e5 && double.IsFinite(Height) && Height is >= MinHeight and <= 1e5))
            throw new ArgumentException($"format d'unifilaire invalide : {Width} × {Height}");
    }
}

/// <summary>
/// Schéma unifilaire d'un tableau (spec phase 7 § Unifilaire, ADR-0009 § 10-11) : jeu de barres, départs (protection, câble,
/// charge) en symboles <c>iec.sld.*</c> chaînés par broches coïncidentes, cartouche de valeurs tiré de <see cref="CircuitTable"/>.
/// Régénération idempotente : diff sur le calque <see cref="LayerOf"/>, folios marqués par Id dérivé.
/// </summary>
public static class SingleLineGenerator
{
    public const double Pitch = 40, BusY = 65, RowsY = BusY + 90, RowStep = 5;
    public const string Bus = "iec.sld.busbar_h_40", Source = "iec.sld.grid_source", Breaker = "iec.sld.feeder_breaker",
        Fuse = "iec.sld.fuse_3p", Switch = "iec.sld.feeder_switch_disconnector", CableKey = "iec.sld.cable_section",
        Motor = "iec.sld.motor_3p", Load = "iec.sld.load_generic", SubBoard = "iec.sld.switchboard_frame";
    public const string CircuitAttribute = "sld.circuit", PartAttribute = "sld.part";

    private static readonly string[] RowLabels =
        { "Circuit", "Protection", "PdC / DR", "Câble", "Section", "Longueur", "Puissance", "Phases", "Ib", "ΔU", "Vérif.", "Désignation" };

    public static string LayerOf(EntityId board) => $"gen.sld.{board}";

    /// <summary>Abscisse de la colonne <paramref name="column"/> (0 = arrivée).</summary>
    public static double ColumnX(int column) => FolioFrame.InnerMargin + 30 + (Pitch * column);

    /// <summary>Clé du symbole de protection, ou nul (pas de protection : trait).</summary>
    public static string? ProtectionKey(ProtectionKind k) => k switch
    {
        ProtectionKind.CircuitBreaker or ProtectionKind.ResidualCurrentBreaker or ProtectionKind.MotorCircuitBreaker => Breaker,
        ProtectionKind.Fuse => Fuse,
        ProtectionKind.SwitchDisconnector => Switch,
        _ => null,
    };

    public static string EarthingText(EarthingSystem e) => e switch
    {
        EarthingSystem.TNC => "TN-C",
        EarthingSystem.TNS => "TN-S",
        EarthingSystem.TNCS => "TN-C-S",
        _ => e.ToString(),
    };

    /// <summary><c>calc</c> : résultats du calcul normatif (au plus un par circuit, sinon <see cref="ArgumentException"/>).</summary>
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId boardId, SingleLineOptions? options = null, IEnumerable<CircuitCalcResult>? calc = null)
    {
        var o = options ?? new SingleLineOptions();
        o.Validate();
        var calcIndex = CircuitTable.CalcIndex(calc);
        var model = new PowerModel(entities);
        var all = model.All;
        var layer = LayerOf(boardId);
        var b = new PageBuilder(boardId, layer, FolioKind.SingleLine, new GeneratedFolioOptions(o.Width, o.Height));
        b.TitlesLike(t => t.StartsWith("Unifilaire ", StringComparison.Ordinal) && t.Contains(" — page ", StringComparison.Ordinal));
        var board = model.Boards.FirstOrDefault(x => x.Id == boardId);
        if (board == null) return b.Diff(all);

        var report = model.Run(false, false, new PowerOptions()).Report;
        var bp = report.Board(boardId)!;
        var rows = CircuitTable.BuildRows(model, report, calcIndex, boardId).ToList();
        var circuits = model.CircuitsOf(boardId);
        int n = o.FeedersPerPage;
        int pages = rows.Count == 0 ? 1 : ((rows.Count - 1) / n) + 1;
        double x0 = FolioFrame.InnerMargin;

        void Sym(EntityId folio, string slot, string part, string key, double x, double y, EntityId owner) =>
            b.Content.Add(new SymbolInstance
            {
                Id = DerivedId.Of(boardId, $"{folio}/{slot}/sym.{part}"), FolioId = folio, Layer = layer, SymbolKey = key, Position = new Point2(x, y),
                Attributes = new ValueMap(new Dictionary<string, string>
                {
                    [Tagging.TagEngine.LockedAttribute] = "true", [CircuitAttribute] = owner.ToString(), [PartAttribute] = part,
                }),
            });

        string upstream = "";
        if (model.SupplyOf(boardId) is { } uc && all.GetValueOrDefault(uc.BoardId) is Board ub)    // lien retenu par le bilan seulement
            upstream = $"Alimenté par {ub.Tag} / {uc.Tag}";
        bool provisional = report.Issues.Any(i => i.Kind == PowerIssueKind.ProvisionalCurrent && i.Subject == boardId);
        // désignation verticale : tronquée à la hauteur disponible (≈ 0,8 × hauteur de texte par caractère)
        int maxChars = (int)Math.Max(1, Math.Floor((o.Height - FolioFrame.InnerMargin - (RowsY + (RowStep * (RowLabels.Length - 1)))) / (0.8 * 2.2)));
        var summary = $"{PowerBalance.F(board.Voltage)}/{PowerBalance.F(board.PhaseVoltage)} V — {EarthingText(board.Earthing)} — "
            + $"Pinst {PowerBalance.F(bp.InstalledPower)} kW — Pu {PowerBalance.F(bp.UsedPower)} kW — Ks {PowerBalance.F(bp.Ks, 3)} — "
            + $"P {PowerBalance.F(bp.DemandPower)} kW — S {PowerBalance.F(bp.ApparentPower)} kVA — Ib {PowerBalance.F(bp.DesignCurrent)} A{(provisional ? " (provisoire : circuits sans phase)" : "")} — "
            + $"L1 {PowerBalance.F(bp.Currents.L1)} A  L2 {PowerBalance.F(bp.Currents.L2)} A  L3 {PowerBalance.F(bp.Currents.L3)} A — "
            + $"déséquilibre {PowerBalance.F(bp.Imbalance)} %";

        for (int p = 0; p < pages; p++)
        {
            var f = b.NewPage($"{board.Tag} {p + 1}/{pages}", $"Unifilaire {board.Tag} — page {p + 1}/{pages}");
            b.Text(f, "h", "title", x0 + 2, x0 + 8, $"Unifilaire {board.Tag}  {board.Location}  {board.Description}".TrimEnd(), 5);
            b.Text(f, "h", "sum", x0 + 2, x0 + 16, summary, 2.5);
            for (int j = 0; j < RowLabels.Length; j++) b.Text(f, "h", $"l{j}", x0 + 2, RowsY + (RowStep * j), RowLabels[j], 2.2);

            int first = p * n, count = Math.Min(n, rows.Count - first);
            for (int col = 0; col <= count; col++) Sym(f, $"c{col}", "bus", Bus, ColumnX(col), BusY, boardId);
            double xi = ColumnX(0) + 6;
            if (p == 0)
            {
                Sym(f, "c0", "source", Source, ColumnX(0), BusY - 10, boardId);
                b.Text(f, "c0", "src", xi, BusY - 18, board.Source.Trim());
                b.Text(f, "c0", "up", xi, BusY - 13, upstream);
            }
            else b.Text(f, "c0", "cont", xi, BusY - 8, $"suite de la page {p}/{pages}");
            b.Text(f, "c0", "bus", xi, BusY - 3, $"{board.Tag} — {EarthingText(board.Earthing)}");

            for (int k = 0; k < count; k++)
            {
                var c = circuits[first + k];
                var r = rows[first + k];
                int col = k + 1;
                double x = ColumnX(col);
                var slot = $"c{col}";
                // sans protection : câble et charge remontés de 20 mm, câble.1 directement sur la barre (chaînage par broches)
                double dy = 0;
                if (ProtectionKey(c.Protection.Kind) is { } pk) Sym(f, slot, "protection", pk, x, BusY + 10, c.Id);
                else dy = -20;
                Sym(f, slot, "cable", CableKey, x, BusY + 30 + dy, c.Id);
                if (r.Feeds.Length > 0)
                {
                    Sym(f, slot, "load", SubBoard, x, BusY + 60 + dy, c.Id);
                    b.Text(f, slot, "feeds", x, BusY + 60 + dy, r.Feeds, 2.5, TextAnchor.Center);
                }
                else Sym(f, slot, "load", c.Load.Kind == LoadKind.Motor ? Motor : Load, x, BusY + 50 + dy, c.Id);

                var section = r.CrossSection > 0 ? $"{CableCheck.Mm(r.CrossSection)} mm²" : "";
                if (r.CalculatedSection is { } cs && Math.Abs(cs - r.CrossSection) > 1e-9) section = $"{section} (calc. {CableCheck.Mm(cs)})".Trim();
                var values = new[]
                {
                    r.Tag, r.Protection, r.Breaking, r.Cable, section, r.Length > 0 ? $"{CableCheck.Mm(r.Length)} m" : "",
                    $"{PowerBalance.F(r.Power)} kW", r.Phases, $"{PowerBalance.F(r.DesignCurrent)} A",
                    r.VoltageDrop is { } u ? $"{PowerBalance.F(u)} %" : "", CircuitRow.VerdictText(r.Verdict),
                };
                for (int j = 0; j < values.Length; j++) b.Text(f, slot, $"v{j}", x, RowsY + (RowStep * j), values[j], 2.2, TextAnchor.Center);
                if (r.Designation.Length > 0)
                    b.Content.Add(new TextItem
                    {
                        Id = DerivedId.Of(boardId, $"{f}/{slot}/designation"), FolioId = f, Layer = layer, Text = r.Designation.Length > maxChars ? string.Concat(r.Designation.AsSpan(0, maxChars - 1), "…") : r.Designation, Height = 2.2,
                        Angle = 90, Anchor = TextAnchor.MiddleLeft, Position = new Point2(x, RowsY + (RowStep * values.Length)),
                    });
            }
        }
        return b.Diff(all);
    }
}
