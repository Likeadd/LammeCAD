using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using SkiaSharp;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>
/// Impression et PDF à l'échelle : on relit le PDF produit (flux de page décompressés, matrices <c>cm</c>, tracés <c>m</c>/<c>l</c>, découpage <c>re W</c>)
/// pour mesurer en millimètres sur la feuille ce qu'imprimera une imprimante ; et on trame la même page (peintre de l'impression) pour vérifier l'encre
/// au pixel près. A3 et A4, marges, 1:1 (avec tuiles) et ajusté à la page.
/// </summary>
public class PrintScaleTests
{
    private const double Pt = 72.0 / 25.4;

    private static (Folio F, FolioDrawing D) Folio(double w, double h, params (Point2 A, Point2 B)[] lines)
    {
        var f = new Folio { Id = EntityId.New(), Width = w, Height = h, Number = 1, Name = "F" };
        var items = lines.Select(l => (DrawItem)new DrawLine("L", DrawPlacement.InkColor, 0.5, DashStyle.Solid, l.A, l.B)).ToValueList();
        return (f, new FolioDrawing(f.Id, w, h, items));
    }

    private static (IReadOnlyList<PrintPage> Pages, byte[] Pdf) Pdf(Folio f, FolioDrawing d, PrintSettings s)
    {
        var job = PrintLayout.Plan(new[] { f }, s, "P");
        using var ms = new MemoryStream();
        new PdfFolioExport().Write(ms, job.Pages.Select(p => (d, p)).ToList(), new PdfMetadata("t", "c", DateTimeOffset.UnixEpoch), CancellationToken.None);
        return (job.Pages, ms.ToArray());
    }

    /// <summary>Segment mesuré sur la feuille (mm, origine en haut à gauche) et zone de découpage de la page.</summary>
    private sealed record Sheet(double WidthMm, double HeightMm, List<(Point2 A, Point2 B)> Segments, List<Rect2> Clips);

    /// <summary>Lit chaque page du PDF : MediaBox, puis interprète q/Q/cm/m/l/re du flux de contenu (seuls opérateurs émis par le peintre pour ces dessins).</summary>
    private static List<Sheet> Read(byte[] bytes)
    {
        var pdf = Encoding.Latin1.GetString(bytes);
        var boxes = Regex.Matches(pdf, @"/MediaBox\s*\[\s*0\s+0\s+([0-9.]+)\s+([0-9.]+)\s*\]").Select(m => (W: D(m.Groups[1].Value), H: D(m.Groups[2].Value))).ToList();
        var contents = new List<string>();
        foreach (Match m in Regex.Matches(pdf, @"stream\r?\n"))
        {
            int start = m.Index + m.Length, end = pdf.IndexOf("endstream", start, StringComparison.Ordinal);
            try
            {
                using var z = new ZLibStream(new MemoryStream(bytes, start, end - start), CompressionMode.Decompress);
                var txt = new StreamReader(z, Encoding.Latin1).ReadToEnd();
                if (Regex.IsMatch(txt, @"\bcm\b")) contents.Add(txt);
            }
            catch (InvalidDataException) { }
            catch (ArgumentOutOfRangeException) { }
        }
        contents.Should().HaveCount(boxes.Count, "un flux de contenu par page");
        var sheets = new List<Sheet>();
        for (int i = 0; i < boxes.Count; i++)
        {
            var (w, h) = boxes[i];
            var segs = new List<(Point2, Point2)>();
            var clips = new List<Rect2>();
            var stack = new Stack<double[]>();
            var ctm = new double[] { 1, 0, 0, 1, 0, 0 };
            var args = new List<double>();
            Point2? cur = null;
            // point PDF (origine en bas) → mm sur la feuille (origine en haut, comme l'écran)
            Point2 Sh(double x, double y) { var px = (ctm[0] * x) + (ctm[2] * y) + ctm[4]; var py = (ctm[1] * x) + (ctm[3] * y) + ctm[5]; return new Point2(px / Pt, (h - py) / Pt); }
            foreach (var tok in Regex.Split(contents[i], @"\s+").Where(t => t.Length > 0))
            {
                if (double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) { args.Add(v); continue; }
                switch (tok)
                {
                    case "q": stack.Push((double[])ctm.Clone()); break;
                    case "Q": ctm = stack.Pop(); break;
                    case "cm":
                        var a = args.TakeLast(6).ToArray();
                        ctm = new[]
                        {
                            (a[0] * ctm[0]) + (a[1] * ctm[2]), (a[0] * ctm[1]) + (a[1] * ctm[3]),
                            (a[2] * ctm[0]) + (a[3] * ctm[2]), (a[2] * ctm[1]) + (a[3] * ctm[3]),
                            (a[4] * ctm[0]) + (a[5] * ctm[2]) + ctm[4], (a[4] * ctm[1]) + (a[5] * ctm[3]) + ctm[5],
                        };
                        break;
                    case "m": cur = Sh(args[^2], args[^1]); break;
                    case "l": var p = Sh(args[^2], args[^1]); segs.Add((cur!.Value, p)); cur = p; break;
                    case "re":
                        var r = args.TakeLast(4).ToArray();
                        var c1 = Sh(r[0], r[1]); var c2 = Sh(r[0] + r[2], r[1] + r[3]);
                        clips.Add(new Rect2(Math.Min(c1.X, c2.X), Math.Min(c1.Y, c2.Y), Math.Abs(c2.X - c1.X), Math.Abs(c2.Y - c1.Y)));
                        break;
                }
                args.Clear();
            }
            sheets.Add(new Sheet(w / Pt, h / Pt, segs, clips));
        }
        return sheets;
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    // PDF : la hauteur de page est arrondie par le moteur (842 pt pour 841,89) avant correction de la MediaBox → écart vertical ≤ 0,04 mm
    private const double Tol = 0.05;

    private static void ShouldBeAt(Point2 actual, double x, double y)
    {
        actual.X.Should().BeApproximately(x, Tol);
        actual.Y.Should().BeApproximately(y, Tol);
    }

    [Fact]
    public void A3_landscape_at_1_to_1_puts_a_100_mm_line_100_mm_long_at_margin_plus_folio_position()
    {
        var (f, d) = Folio(400, 277, (new Point2(50, 40), new Point2(150, 40)), (new Point2(20, 100), new Point2(20, 200)));
        var (pages, bytes) = Pdf(f, d, new PrintSettings { Paper = PaperKind.A3, Scale = ScaleMode.Fixed, Footer = false });
        pages.Should().ContainSingle().Which.Scale.Should().Be(1);
        var s = Read(bytes).Single();
        s.WidthMm.Should().BeApproximately(420, 0.01);
        s.HeightMm.Should().BeApproximately(297, 0.01);
        s.Segments.Should().HaveCount(2);
        ShouldBeAt(s.Segments[0].A, 60, 50);   // marge 10 + 50, marge 10 + 40
        ShouldBeAt(s.Segments[0].B, 160, 50);
        ShouldBeAt(s.Segments[1].A, 30, 110);
        ShouldBeAt(s.Segments[1].B, 30, 210);
        var clip = s.Clips.Should().ContainSingle().Subject;
        clip.X.Should().BeApproximately(10, Tol); clip.Y.Should().BeApproximately(10, Tol);
        clip.Width.Should().BeApproximately(400, Tol); clip.Height.Should().BeApproximately(277, Tol);
    }

    [Theory]
    [InlineData(PaperKind.A4, 297, 210)]
    [InlineData(PaperKind.A3, 420, 297)]
    public void Fitted_A3_folio_keeps_its_proportions_is_centred_and_stays_inside_the_margins(PaperKind paper, double pw, double ph)
    {
        var (f, d) = Folio(420, 297, (new Point2(0, 0), new Point2(420, 0)), (new Point2(0, 0), new Point2(0, 297)), (new Point2(110, 150), new Point2(210, 150)));
        var margins = new Margins(12, 8, 15, 20);
        var (pages, bytes) = Pdf(f, d, new PrintSettings { Paper = paper, Margins = margins, Footer = false });
        var scale = Math.Min((pw - 28) / 420, (ph - 27) / 297);
        pages.Single().Scale.Should().BeApproximately(scale, 1e-9);
        var s = Read(bytes).Single();
        s.WidthMm.Should().BeApproximately(pw, 0.01);
        s.HeightMm.Should().BeApproximately(ph, 0.01);
        double x0 = 20 + ((pw - 28 - (420 * scale)) / 2), y0 = 12 + ((ph - 27 - (297 * scale)) / 2);
        ShouldBeAt(s.Segments[0].A, x0, y0);
        ShouldBeAt(s.Segments[0].B, x0 + (420 * scale), y0);
        ShouldBeAt(s.Segments[1].B, x0, y0 + (297 * scale));
        var len = s.Segments[2].B.X - s.Segments[2].A.X;
        len.Should().BeApproximately(100 * scale, Tol, "rapport d'échelle exact");
        foreach (var (a, b) in s.Segments)
            foreach (var p in new[] { a, b })
            {
                p.X.Should().BeInRange(20 - Tol, pw - 8 + Tol, "dans les marges gauche/droite");
                p.Y.Should().BeInRange(12 - Tol, ph - 15 + Tol, "dans les marges haut/bas");
            }
    }

    [Fact]
    public void A3_folio_at_1_to_1_on_A4_is_tiled_and_every_tile_stays_at_full_scale()
    {
        var (f, d) = Folio(420, 297, (new Point2(10, 20), new Point2(410, 20)));
        var (pages, bytes) = Pdf(f, d, new PrintSettings { Paper = PaperKind.A4, Scale = ScaleMode.Fixed, Footer = false });
        pages.Should().HaveCountGreaterThan(1);
        pages.Count(p => p.FolioClip.Y <= 20).Should().BeGreaterThan(1, "le trait traverse plusieurs tuiles");
        var sheets = Read(bytes);
        sheets.Should().HaveCount(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].FolioClip.Y > 20 || pages[i].FolioClip.Bottom < 20) continue;   // tuile sans le trait : le moteur PDF ne l'écrit pas
            var seg = sheets[i].Segments.Single(sg => Math.Abs(sg.A.Y - sg.B.Y) < Tol && sg.B.X - sg.A.X > 10);   // hors repères de coupe (6 mm)
            var expectedA = PrintLayout.ToPaper(pages[i], new Point2(10, 20));
            ShouldBeAt(seg.A, expectedA.X, expectedA.Y);
            (seg.B.X - seg.A.X).Should().BeApproximately(400, Tol, "aucune réduction en 1:1, même découpé en tuiles");
            var clip = sheets[i].Clips[0];
            clip.X.Should().BeGreaterThanOrEqualTo(10 - Tol);
            clip.Right.Should().BeLessThanOrEqualTo(sheets[i].WidthMm - 10 + Tol);
        }
    }

    [Fact]
    public void Rasterised_A3_page_has_ink_exactly_where_the_pdf_puts_the_line_and_nothing_in_the_margins()
    {
        const int pxPerMm = 10;
        var (f, d) = Folio(400, 277, (new Point2(50, 40), new Point2(150, 40)), (new Point2(-30, 120), new Point2(430, 120)));
        var page = PrintLayout.Plan(new[] { f }, new PrintSettings { Paper = PaperKind.A3, Scale = ScaleMode.Fixed, Footer = false }, "P").Pages.Single();
        using var bmp = new SKBitmap(420 * pxPerMm, 297 * pxPerMm);
        using (var canvas = new SKCanvas(bmp))
        using (var painter = new DrawingPainter(false))
        {
            canvas.Clear(SKColors.White);
            canvas.Scale(pxPerMm);
            painter.PaintPage(canvas, d, page);
        }
        bool Ink(double xMm, double yMm) => bmp.GetPixel((int)(xMm * pxPerMm), (int)(yMm * pxPerMm)).Red < 128;
        Ink(60.5, 50).Should().BeTrue("début du trait : marge 10 mm + 50 mm");
        Ink(159.5, 50).Should().BeTrue();
        Ink(58, 50).Should().BeFalse();
        Ink(162, 50).Should().BeFalse("le trait mesure 100 mm, pas plus");
        Ink(110, 50.6).Should().BeFalse("épaisseur 0,5 mm");
        // un trait qui déborde du folio est coupé au bord du folio : rien dans les marges
        Ink(10.5, 130).Should().BeTrue();
        Ink(409.5, 130).Should().BeTrue();
        Ink(9, 130).Should().BeFalse("marge gauche vide");
        Ink(411, 130).Should().BeFalse("marge droite vide");
    }
}
