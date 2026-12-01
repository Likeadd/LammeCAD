using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Printing;

/// <summary>
/// Page imprimée. <see cref="Offset"/> = position (papier, mm) de l'origine du folio ; <see cref="FolioClip"/> = partie du folio visible (mm folio) ;
/// <c>ToPaper(p) = Offset + p × Scale</c>.
/// </summary>
public sealed record PrintPage(int Index, int Count, EntityId FolioId, double PaperWidth, double PaperHeight, double Scale, Point2 Offset,
    Rect2 FolioClip, int TileRow, int TileColumn, int TileRows, int TileColumns, string Footer);

public sealed record PrintJob(ValueList<PrintPage> Pages, ValueList<string> Warnings);

/// <summary>Mise en page pure : format, orientation, marges, échelle, tuiles avec recouvrement, pagination (spec P10 § 2.9).</summary>
public static class PrintLayout
{
    public const int MaxPages = 2000;

    public static PrintJob Plan(IReadOnlyList<Folio> folios, PrintSettings s, string projectName, LammeCAD.Domain.Dossier.FolioNumbering? numbering = null)
    {
        ArgumentNullException.ThrowIfNull(folios);
        ArgumentNullException.ThrowIfNull(s);
        if (s.Error() is { } err) throw new ArgumentException(err, nameof(s));
        var warnings = new List<string>();
        var pages = new List<PrintPage>();
        foreach (var f in folios)
        {
            double fw = f.Width, fh = f.Height;
            if (s.Paper == PaperKind.FolioSize)
            {
                pages.Add(new PrintPage(0, 0, f.Id, fw, fh, 1, Point2.Origin, new Rect2(0, 0, fw, fh), 0, 0, 1, 1, ""));
                continue;
            }
            var (w, h) = s.PaperPortrait!.Value;
            bool landscape = s.Orientation == PaperOrientation.Landscape || (s.Orientation == PaperOrientation.Auto && fw >= fh);
            double pw = landscape ? Math.Max(w, h) : Math.Min(w, h), ph = landscape ? Math.Min(w, h) : Math.Max(w, h);
            var m = s.Margins;
            double lz = pw - m.Left - m.Right, hz = ph - m.Top - m.Bottom;
            double fit = Math.Min(lz / fw, hz / fh);
            double scale = s.Scale switch { ScaleMode.Fit => fit, ScaleMode.FitReduceOnly => Math.Min(1, fit), _ => s.Factor };
            if (s.Scale != ScaleMode.Fixed || (fw * scale <= lz + 1e-9 && fh * scale <= hz + 1e-9))
            {
                var off = new Point2(m.Left + ((lz - (fw * scale)) / 2), m.Top + ((hz - (fh * scale)) / 2));
                pages.Add(new PrintPage(0, 0, f.Id, pw, ph, scale, off, new Rect2(0, 0, fw, fh), 0, 0, 1, 1, ""));
                continue;
            }
            double r = s.Overlap;
            int nx = fw * scale <= lz ? 1 : (int)Math.Ceiling(((fw * scale) - r) / (lz - r) - 1e-9);
            int ny = fh * scale <= hz ? 1 : (int)Math.Ceiling(((fh * scale) - r) / (hz - r) - 1e-9);
            if ((long)nx * ny + pages.Count > MaxPages) throw TooMany();
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    double ox = i * (lz - r), oy = j * (hz - r);
                    var clip = new Rect2(ox / scale, oy / scale, lz / scale, hz / scale);
                    double x0 = Math.Max(0, clip.X), y0 = Math.Max(0, clip.Y), x1 = Math.Min(fw, clip.Right), y1 = Math.Min(fh, clip.Bottom);
                    pages.Add(new PrintPage(0, 0, f.Id, pw, ph, scale, new Point2(m.Left - ox, m.Top - oy), new Rect2(x0, y0, x1 - x0, y1 - y0), j, i, ny, nx, ""));
                }
            if (pages.Count > MaxPages) throw TooMany();
        }
        if (pages.Count > MaxPages) throw TooMany();
        var byId = folios.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        var final = new List<PrintPage>(pages.Count);
        for (int k = 0; k < pages.Count; k++)
        {
            var p = pages[k] with { Index = k + 1, Count = pages.Count };
            if (s.Paper != PaperKind.FolioSize && s.Footer && s.Margins.Bottom >= 6)
            {
                var f = byId[p.FolioId];
                var part = p.TileRows * p.TileColumns > 1 ? $" — partie {(p.TileRow * p.TileColumns) + p.TileColumn + 1}/{p.TileRows * p.TileColumns}" : "";
                p = p with { Footer = $"{projectName} — folio {(numbering?.Label(f) ?? f.Number.ToString(CultureInfo.InvariantCulture))}{part} — page {p.Index}/{p.Count}" };
            }
            final.Add(p);
        }
        return new PrintJob(final.ToValueList(), warnings.ToValueList());
    }

    private static InvalidOperationException TooMany() =>
        new($"plus de {MaxPages} pages : réduisez la sélection ou changez d'échelle");

    public static Point2 ToPaper(PrintPage p, Point2 folio) => new(p.Offset.X + (folio.X * p.Scale), p.Offset.Y + (folio.Y * p.Scale));

    public static Point2 ToFolio(PrintPage p, Point2 paper) => new((paper.X - p.Offset.X) / p.Scale, (paper.Y - p.Offset.Y) / p.Scale);
}
