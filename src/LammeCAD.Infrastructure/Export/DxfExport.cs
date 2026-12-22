using System.Globalization;
using System.Text;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.Infrastructure.Export;

/// <summary>
/// Export DXF d'échange : ASCII R12 (<c>$ACADVER</c> = <c>AC1009</c>), mm, écrit par LammeCAD (aucune bibliothèque tierce, aucun gabarit ni police d'éditeur).
/// Y retourné (Y_dxf = hauteur − Y), arcs réorientés, couleurs ACI 1–9 par plus proche voisin, types de ligne propres, symboles éclatés (pas de blocs).
/// Sûreté : chaque valeur écrite tient sur UNE ligne (contrôles supprimés, <c>\</c> doublé, <c>%</c> → <c>%%%</c>, hors Windows-1252 → <c>\U+XXXX</c>),
/// nombres invariants sans exposant ; valeur non finie → <see cref="InvalidOperationException"/> avant toute écriture. Sortie déterministe (aucune date).
/// </summary>
public static class DxfExport
{
    /// <summary>Rapport hauteur de capitale / corps de l'Arial.</summary>
    public const double CapHeightRatio = 0.716;
    public const string TextStyle = "VC_TEXT";
    public const int MaxValueChars = 250;

    private const string Eol = "\r\n";
    private const string NoteTruncated = "texte tronqué à 250 caractères";
    private const string NoteImage = "image du logo non transmise (cadre vide et texte « logo »)";
    private const string NoteNonBmp = "caractères hors plan multilingue de base remplacés par « ? »";

    // Table publique des 9 couleurs de base de l'index ACI (« À VALIDER » : valeurs d'usage courant, aucune donnée d'éditeur recopiée).
    // source : couleurs primaires et secondaires RVB pures (index 1-6) noir/blanc (7) et gris d'usage courant (8-9) ; non tirée d'une table d'éditeur.
    private static readonly (int Aci, int R, int G, int B)[] Aci =
    {
        (1, 255, 0, 0), (2, 255, 255, 0), (3, 0, 255, 0), (4, 0, 255, 255), (5, 0, 0, 255), (6, 255, 0, 255),
        (7, 0, 0, 0), (7, 255, 255, 255), (8, 65, 65, 65), (9, 128, 128, 128),
    };

    public static int AciOf(uint argb)
    {
        int r = (int)((argb >> 16) & 0xFF), g = (int)((argb >> 8) & 0xFF), b = (int)(argb & 0xFF);
        int best = 7, bestD = int.MaxValue;
        foreach (var (a, cr, cg, cb) in Aci)
        {
            int d = ((r - cr) * (r - cr)) + ((g - cg) * (g - cg)) + ((b - cb) * (b - cb));
            if (d < bestD) { bestD = d; best = a; }
        }
        return best;
    }

    private static readonly Encoding Cp1252 = Make1252();

    private static Encoding Make1252()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>Texte d'une valeur DXF : une ligne, contrôles retirés, <c>\</c> → <c>\\</c>, <c>%</c> → <c>%%%</c>, hors Windows-1252 → <c>\U+XXXX</c>.</summary>
    public static string Escape(string? s) => Escape(s, out _, out _);

    /// <summary>
    /// Comme <see cref="Escape(string?)"/> ; un caractère hors BMP (deux unités UTF-16) devient <c>?</c> (jamais deux séquences <c>\U+</c> invalides).
    /// <paramref name="truncated"/> : le texte dépassait <see cref="MaxValueChars"/> ; <paramref name="replaced"/> : un caractère hors BMP a été remplacé.
    /// </summary>
    public static string Escape(string? s, out bool truncated, out bool replaced)
    {
        truncated = false; replaced = false;
        var sb = new StringBuilder();
        foreach (var rune in (s ?? "").EnumerateRunes())
        {
            if (sb.Length >= MaxValueChars) { truncated = true; break; }
            if (rune.Value > 0xFFFF) { sb.Append('?'); replaced = true; continue; }
            char ch = (char)rune.Value;
            if (char.IsControl(ch)) continue;
            if (ch == '\\') { sb.Append("\\\\"); continue; }
            if (ch == '%') { sb.Append("%%%"); continue; }
            if (IsCp1252(ch)) sb.Append(ch);
            else sb.Append("\\U+").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static bool IsCp1252(char ch)
    {
        if (ch < 0x80) return true;
        try { Cp1252.GetBytes(new[] { ch }); return true; }
        catch (EncoderFallbackException) { return false; }
    }

    /// <summary>Nom de calque DXF : décomposé, accents retirés, majuscules ASCII, hors <c>A–Z 0–9 _ - $</c> → <c>_</c>, ≤ 31 caractères.</summary>
    public static string FoldLayer(string name)
    {
        var d = (name ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) continue;
            var u = char.ToUpperInvariant(ch);
            sb.Append(u is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '$' ? u : '_');
        }
        var s = sb.ToString();
        return s.Length > 31 ? s[..31] : s;
    }

    private static Dictionary<string, string> LayerMap(IEnumerable<string> names)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var taken = new HashSet<string>(StringComparer.Ordinal) { "0" };
        foreach (var n in names.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))
        {
            var folded = FoldLayer(DrawPlacement.SystemLayers.Contains(n) ? n : "U_" + n);
            var candidate = folded;
            for (int i = 2; !taken.Add(candidate); i++)
            {
                var suffix = "_" + i.ToString(CultureInfo.InvariantCulture);
                candidate = (folded.Length + suffix.Length > 31 ? folded[..(31 - suffix.Length)] : folded) + suffix;
            }
            map[n] = candidate;
        }
        return map;
    }

    public static string Num(double v)
    {
        var s = v.ToString("0.######", CultureInfo.InvariantCulture);
        return s is "-0" ? "0" : s;
    }

    public static DxfReport WriteFile(FolioDrawing d, string path, DxfOptions o, bool overwrite = false) => new DxfFileWriter().WriteFile(d, path, o, overwrite);

    public static DxfReport Write(FolioDrawing d, TextWriter w, DxfOptions o)
    {
        ArgumentNullException.ThrowIfNull(d);
        ArgumentNullException.ThrowIfNull(w);
        o ??= new DxfOptions();
        CheckFinite(d);
        var notes = new List<string> { "Unités : millimètres (DXF R12 : pas de $INSUNITS)." };
        var layers = LayerMap(d.Items.Select(i => i.Layer));
        var linetypes = d.Items.Select(i => i.Dash).Where(x => x != DashStyle.Solid).Distinct().OrderBy(x => x).ToList();
        double H = d.Height;
        double Y(double y) => H - y;

        var body = new StringBuilder();
        var ext = new Extent();
        ext.Add(0, 0); ext.Add(d.Width, H);
        bool widths = false;
        foreach (var it in d.Items)
        {
            if (it.Width > 0 && !(it is DrawPolyline { Filled: true } or DrawCircle { Filled: true } or DrawText)) widths = true;
            var layer = layers[it.Layer];
            int color = o.Monochrome ? 7 : AciOf(it.Color);
            string lt = it.Dash == DashStyle.Solid ? "" : LinetypeName(it.Dash);
            void Head(string type)
            {
                P(body, 0, type); P(body, 8, layer);
                if (lt.Length > 0) P(body, 6, lt);
                P(body, 62, color.ToString(CultureInfo.InvariantCulture));
            }
            switch (it)
            {
                case DrawLine l:
                    Head("LINE");
                    Pt(body, 10, l.A.X, Y(l.A.Y)); Pt(body, 11, l.B.X, Y(l.B.Y));
                    ext.Add(l.A.X, Y(l.A.Y)); ext.Add(l.B.X, Y(l.B.Y));
                    break;
                case DrawCircle c when c.Filled:
                    {
                        double r = c.Radius / 2;
                        Head("POLYLINE");
                        P(body, 66, "1"); Pt(body, 10, 0, 0); P(body, 40, Num(c.Radius)); P(body, 41, Num(c.Radius)); P(body, 70, "1");   // largeur constante = R, tracé de rayon R/2 : disque plein couvrant [0, R]
                        foreach (double dx in new[] { -r, r })
                        {
                            P(body, 0, "VERTEX"); P(body, 8, layer); Pt(body, 10, c.Center.X + dx, Y(c.Center.Y)); P(body, 42, "1");
                        }
                        P(body, 0, "SEQEND"); P(body, 8, layer);
                        ext.Add(c.Center.X - c.Radius, Y(c.Center.Y) - c.Radius); ext.Add(c.Center.X + c.Radius, Y(c.Center.Y) + c.Radius);
                        break;
                    }
                case DrawCircle c:
                    Head("CIRCLE");
                    Pt(body, 10, c.Center.X, Y(c.Center.Y)); P(body, 40, Num(c.Radius));
                    ext.Add(c.Center.X - c.Radius, Y(c.Center.Y) - c.Radius); ext.Add(c.Center.X + c.Radius, Y(c.Center.Y) + c.Radius);
                    break;
                case DrawArc a:
                    if (Math.Abs(a.SweepDeg) >= 360)
                    {
                        Head("CIRCLE");
                        Pt(body, 10, a.Center.X, Y(a.Center.Y)); P(body, 40, Num(a.Radius));
                    }
                    else
                    {
                        double from = a.SweepDeg > 0 ? -(a.StartDeg + a.SweepDeg) : -a.StartDeg;
                        double to = a.SweepDeg > 0 ? -a.StartDeg : -(a.StartDeg + a.SweepDeg);
                        Head("ARC");
                        Pt(body, 10, a.Center.X, Y(a.Center.Y)); P(body, 40, Num(a.Radius)); P(body, 50, Num(Norm(from))); P(body, 51, Num(Norm(to)));
                    }
                    ext.Add(a.Center.X - a.Radius, Y(a.Center.Y) - a.Radius); ext.Add(a.Center.X + a.Radius, Y(a.Center.Y) + a.Radius);
                    break;
                case DrawPolyline p when p.Filled:
                    if (p.Points.Count < 3) break;
                    if (!IsConvex(p.Points))
                    {
                        const string n = "remplissage non convexe : contour seul";
                        if (!notes.Contains(n)) notes.Add(n);
                        break;
                    }
                    for (int i = 1; i + 1 < p.Points.Count; i++)
                    {
                        Head("SOLID");
                        Pt(body, 10, p.Points[0].X, Y(p.Points[0].Y)); Pt(body, 11, p.Points[i].X, Y(p.Points[i].Y));
                        Pt(body, 12, p.Points[i + 1].X, Y(p.Points[i + 1].Y)); Pt(body, 13, p.Points[i + 1].X, Y(p.Points[i + 1].Y));
                    }
                    foreach (var q in p.Points) ext.Add(q.X, Y(q.Y));
                    break;
                case DrawPolyline p:
                    if (p.Points.Count < 2) break;
                    Head("POLYLINE");
                    P(body, 66, "1"); Pt(body, 10, 0, 0); P(body, 70, p.Closed ? "1" : "0");
                    foreach (var q in p.Points)
                    {
                        P(body, 0, "VERTEX"); P(body, 8, layer); Pt(body, 10, q.X, Y(q.Y));
                        ext.Add(q.X, Y(q.Y));
                    }
                    P(body, 0, "SEQEND"); P(body, 8, layer);
                    break;
                case DrawText t:
                    {
                        var text = Escape(t.Text, out bool cut, out bool lossy);
                        if (cut && !notes.Contains(NoteTruncated)) notes.Add(NoteTruncated);
                        if (lossy && !notes.Contains(NoteNonBmp)) notes.Add(NoteNonBmp);
                        if (text.Length == 0) break;
                        Head("TEXT");
                        Pt(body, 10, t.Position.X, Y(t.Position.Y));
                        P(body, 40, Num(t.Height * CapHeightRatio)); P(body, 1, text);
                        if (t.AngleDeg != 0) P(body, 50, Num(Norm(-t.AngleDeg)));
                        P(body, 7, TextStyle);
                        var (h, v) = Align(t.Anchor);
                        if (h != 0 || v != 0)
                        {
                            P(body, 72, h.ToString(CultureInfo.InvariantCulture)); P(body, 73, v.ToString(CultureInfo.InvariantCulture));
                            Pt(body, 11, t.Position.X, Y(t.Position.Y));
                        }
                        ext.Add(t.Position.X, Y(t.Position.Y));
                        break;
                    }
                case DrawImage im:
                    {
                        // DXF R12 n'a pas d'image : cadre vide + texte « logo » (cartouche) ou « image » (image posée sur le folio) ; perte signalée
                        var b = im.Box;
                        var corners = new[] { (b.X, b.Y), (b.X + b.Width, b.Y), (b.X + b.Width, b.Y + b.Height), (b.X, b.Y + b.Height) };
                        for (int k = 0; k < 4; k++)
                        {
                            var (ax, ay) = corners[k]; var (bx, by) = corners[(k + 1) % 4];
                            Head("LINE");
                            Pt(body, 10, ax, Y(ay)); Pt(body, 11, bx, Y(by));
                            ext.Add(ax, Y(ay)); ext.Add(bx, Y(by));
                        }
                        Head("TEXT");
                        Pt(body, 10, b.X + (b.Width / 2), Y(b.Y + (b.Height / 2)));
                        P(body, 40, Num(Math.Min(2.5, b.Height / 3) * CapHeightRatio)); P(body, 1, im.Layer == TitleBlocks.Layer ? "logo" : "image");
                        P(body, 7, TextStyle);
                        P(body, 72, "1"); P(body, 73, "2");
                        Pt(body, 11, b.X + (b.Width / 2), Y(b.Y + (b.Height / 2)));
                        if (!notes.Contains(NoteImage)) notes.Add(NoteImage);
                        break;
                    }
            }
        }
        if (widths) notes.Add("épaisseurs de trait non transmises (DXF R12)");

        var sb = new StringBuilder();
        P(sb, 0, "SECTION"); P(sb, 2, "HEADER");
        P(sb, 9, "$ACADVER"); P(sb, 1, "AC1009");
        P(sb, 9, "$DWGCODEPAGE"); P(sb, 3, "ANSI_1252");
        P(sb, 9, "$INSBASE"); Pt(sb, 10, 0, 0);
        P(sb, 9, "$EXTMIN"); Pt(sb, 10, ext.MinX, ext.MinY);
        P(sb, 9, "$EXTMAX"); Pt(sb, 10, ext.MaxX, ext.MaxY);
        P(sb, 0, "ENDSEC");
        P(sb, 0, "SECTION"); P(sb, 2, "TABLES");
        P(sb, 0, "TABLE"); P(sb, 2, "LTYPE"); P(sb, 70, (1 + linetypes.Count).ToString(CultureInfo.InvariantCulture));
        P(sb, 0, "LTYPE"); P(sb, 2, "CONTINUOUS"); P(sb, 70, "0"); P(sb, 3, "Solid line"); P(sb, 72, "65"); P(sb, 73, "0"); P(sb, 40, "0");
        foreach (var dash in linetypes)
        {
            var pattern = Pattern(dash);
            P(sb, 0, "LTYPE"); P(sb, 2, LinetypeName(dash)); P(sb, 70, "0"); P(sb, 3, LinetypeName(dash)); P(sb, 72, "65");
            P(sb, 73, pattern.Length.ToString(CultureInfo.InvariantCulture)); P(sb, 40, Num(pattern.Sum(Math.Abs)));
            foreach (var e in pattern) P(sb, 49, Num(e));
        }
        P(sb, 0, "ENDTAB");
        var layerNames = layers.Values.OrderBy(n => n, StringComparer.Ordinal).ToList();
        P(sb, 0, "TABLE"); P(sb, 2, "LAYER"); P(sb, 70, (1 + layerNames.Count).ToString(CultureInfo.InvariantCulture));
        P(sb, 0, "LAYER"); P(sb, 2, "0"); P(sb, 70, "0"); P(sb, 62, "7"); P(sb, 6, "CONTINUOUS");
        foreach (var n in layerNames) { P(sb, 0, "LAYER"); P(sb, 2, n); P(sb, 70, "0"); P(sb, 62, "7"); P(sb, 6, "CONTINUOUS"); }
        P(sb, 0, "ENDTAB");
        P(sb, 0, "TABLE"); P(sb, 2, "STYLE"); P(sb, 70, "1");
        P(sb, 0, "STYLE"); P(sb, 2, TextStyle); P(sb, 70, "0"); P(sb, 40, "0"); P(sb, 41, "1"); P(sb, 50, "0"); P(sb, 71, "0"); P(sb, 42, "2.5"); P(sb, 3, "arial.ttf"); P(sb, 4, "");
        P(sb, 0, "ENDTAB");
        P(sb, 0, "ENDSEC");
        P(sb, 0, "SECTION"); P(sb, 2, "ENTITIES");
        sb.Append(body);
        P(sb, 0, "ENDSEC");
        P(sb, 0, "EOF");
        w.Write(sb.ToString());
        return new DxfReport(notes.ToValueList());
    }

    private static string LinetypeName(DashStyle d) => d switch { DashStyle.Dash => "VC_DASH", DashStyle.Dot => "VC_DOT", _ => "VC_DASHDOT" };

    /// <summary>Motifs en mm (unité de base 0,5 mm : trait 6u / blanc 3u, point u / 2u).</summary>
    private static double[] Pattern(DashStyle d) => d switch
    {
        DashStyle.Dash => new[] { 3.0, -1.5 },
        DashStyle.Dot => new[] { 0.5, -1.0 },
        _ => new[] { 3.0, -1.0, 0.5, -1.0 },
    };

    private static (int H, int V) Align(TextAnchor a) => a switch
    {
        TextAnchor.BottomLeft => (0, 0), TextAnchor.BottomCenter => (1, 0), TextAnchor.BottomRight => (2, 0),
        TextAnchor.MiddleLeft => (0, 2), TextAnchor.Center => (1, 2), TextAnchor.MiddleRight => (2, 2),
        TextAnchor.TopLeft => (0, 3), TextAnchor.TopCenter => (1, 3), _ => (2, 3),
    };

    private static double Norm(double deg)
    {
        var r = deg % 360;
        if (r < 0) r += 360;
        return r >= 360 ? 0 : r;
    }

    private static bool IsConvex(ValueList<Point2> p)
    {
        int sign = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var a = p[i]; var b = p[(i + 1) % p.Count]; var c = p[(i + 2) % p.Count];
            double cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            if (Math.Abs(cross) < 1e-12) continue;
            int s = cross > 0 ? 1 : -1;
            if (sign == 0) sign = s;
            else if (s != sign) return false;
        }
        return true;
    }

    private static void P(StringBuilder sb, int code, string value) => sb.Append(code.ToString(CultureInfo.InvariantCulture)).Append(Eol).Append(value).Append(Eol);

    private static void Pt(StringBuilder sb, int code, double x, double y)
    {
        P(sb, code, Num(x));
        P(sb, code + 10, Num(y));
        P(sb, code + 20, "0");
    }

    private sealed class Extent
    {
        public double MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue;
        public void Add(double x, double y) { MinX = Math.Min(MinX, x); MinY = Math.Min(MinY, y); MaxX = Math.Max(MaxX, x); MaxY = Math.Max(MaxY, y); }
    }

    private static void CheckFinite(FolioDrawing d)
    {
        void F(double v, string what)
        {
            if (!double.IsFinite(v)) throw new InvalidOperationException($"export DXF impossible : {what} non fini(e) ({v})");
        }
        F(d.Width, "largeur"); F(d.Height, "hauteur");
        foreach (var it in d.Items)
        {
            F(it.Width, "épaisseur");
            switch (it)
            {
                case DrawLine l: F(l.A.X, "X"); F(l.A.Y, "Y"); F(l.B.X, "X"); F(l.B.Y, "Y"); break;
                case DrawPolyline p: foreach (var q in p.Points) { F(q.X, "X"); F(q.Y, "Y"); } break;
                case DrawCircle c: F(c.Center.X, "X"); F(c.Center.Y, "Y"); F(c.Radius, "rayon"); break;
                case DrawArc a: F(a.Center.X, "X"); F(a.Center.Y, "Y"); F(a.Radius, "rayon"); F(a.StartDeg, "angle"); F(a.SweepDeg, "angle"); break;
                case DrawText t: F(t.Position.X, "X"); F(t.Position.Y, "Y"); F(t.Height, "hauteur de texte"); F(t.AngleDeg, "angle"); break;
                case DrawImage im: F(im.Box.X, "X"); F(im.Box.Y, "Y"); F(im.Box.Width, "largeur"); F(im.Box.Height, "hauteur"); break;
            }
        }
    }
}

/// <summary>Écriture atomique d'un DXF en Windows-1252 (port <see cref="IDxfWriter"/>).</summary>
/// <summary>Écrit un folio en DXF R12, ou en DWG quand le chemin finit par <c>.dwg</c> (même dessin, converti par <see cref="Import.DwgConverter"/>).</summary>
public sealed class DxfFileWriter : IDxfWriter
{
    private readonly IAtomicFileWriter _writer = new AtomicFileWriter();

    public DxfReport WriteFile(FolioDrawing drawing, string path, DxfOptions options, bool overwrite)
    {
        var text = new StringWriter(CultureInfo.InvariantCulture);
        var report = DxfExport.Write(drawing, text, options);   // structure complète en mémoire : une valeur non finie échoue avant tout fichier
        var bytes = Encoding.GetEncoding(1252, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback).GetBytes(text.ToString());
        if (Path.GetExtension(path).Equals(".dwg", StringComparison.OrdinalIgnoreCase)) bytes = Import.DwgConverter.FromDxf(bytes);
        _writer.Write(path, s => s.Write(bytes), overwrite);
        return report;
    }
}
