using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Signets (/Outlines), liens internes (/Link vers la bonne page) et PDF/A de l'export PDF.</summary>
public class PdfNavigationTests
{
    private static readonly DateTimeOffset Date = new(2026, 11, 18, 0, 0, 0, TimeSpan.Zero);

    private static DrawText Xref(double x, double y, string text, TextAnchor anchor = TextAnchor.BottomLeft) =>
        new(DrawPlacement.LayerXref, DrawPlacement.MutedColor, 0, DashStyle.Solid, new Point2(x, y), text, DrawPlacement.SmallHeight, 0, anchor, false);

    private static (List<(FolioDrawing, PrintPage)> Pages, List<Folio> Folios) Scene(Func<int, List<DrawItem>> items, int count = 3)
    {
        var folios = Enumerable.Range(1, count).Select(n => new Folio { Id = EntityId.New(), Width = 420, Height = 297, Number = n, Name = "F" + n, Title = n == 2 ? "Puissance" : "", Columns = 20 }).ToList();
        var job = PrintLayout.Plan(folios, new PrintSettings { Paper = PaperKind.FolioSize }, "P");
        var pages = job.Pages.Select((p, i) => (new FolioDrawing(p.FolioId, 420, 297, items(i + 1).ToValueList()), p)).ToList();
        return (pages, folios);
    }

    private static PdfNavigation Nav(IEnumerable<Folio> folios, PdfExportOptions? o = null, CrossRefFormat format = CrossRefFormat.SlashDot) =>
        new(o ?? new PdfExportOptions(), folios.Select(f => new PdfFolioRef(f.Id, f.Number, $"{f.Number} – {(f.Title.Length > 0 ? f.Title : f.Name)}", f.Columns)).ToList(), format);

    private static string Write(List<(FolioDrawing, PrintPage)> pages, PdfNavigation? nav)
    {
        using var ms = new MemoryStream();
        new PdfFolioExport().Write(ms, pages, new PdfMetadata("Projet", "LammeCAD", Date), CancellationToken.None, false, nav);
        return Encoding.Latin1.GetString(ms.ToArray());
    }

    /// <summary>Dernière version de chaque objet (une mise à jour incrémentale remplace l'objet d'origine).</summary>
    private static Dictionary<int, string> Objects(string pdf) =>
        Regex.Matches(pdf, @"(?<=\n)(\d+) 0 obj\n(.*?)endobj", RegexOptions.Singleline)
            .GroupBy(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);

    private static List<int> PageObjects(Dictionary<int, string> objs)
    {
        var catalog = objs.Values.Single(v => Regex.IsMatch(v, @"/Type\s*/Catalog"));
        var list = new List<int>();
        void Walk(int n)
        {
            var o = objs[n];
            if (!Regex.IsMatch(o, @"/Type\s*/Pages(?![A-Za-z])")) { list.Add(n); return; }
            foreach (Match k in Regex.Matches(Regex.Match(o, @"/Kids\s*\[([^\]]*)\]").Groups[1].Value, @"(\d+) 0 R")) Walk(int.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        Walk(int.Parse(Regex.Match(catalog, @"/Pages (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture));
        return list;
    }

    private static List<(int Page, double[] Rect, int Dest, string Obj)> Links(string pdf)
    {
        var objs = Objects(pdf);
        var pages = PageObjects(objs);
        var res = new List<(int, double[], int, string)>();
        for (int i = 0; i < pages.Count; i++)
        {
            var annots = Regex.Match(objs[pages[i]], @"/Annots\s*\[([^\]]*)\]");
            if (!annots.Success) continue;
            foreach (Match r in Regex.Matches(annots.Groups[1].Value, @"(\d+) 0 R"))
            {
                var a = objs[int.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture)];
                var rect = Regex.Match(a, @"/Rect \[([^\]]*)\]").Groups[1].Value.Split(' ').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                int dest = int.Parse(Regex.Match(a, @"/Dest \[(\d+) 0 R /Fit\]").Groups[1].Value, CultureInfo.InvariantCulture);
                res.Add((i, rect, dest, a));
            }
        }
        return res;
    }

    [Fact]
    public void Bookmarks_one_per_folio_point_to_their_page_in_order()
    {
        var (pages, folios) = Scene(n => []);
        var pdf = Write(pages, Nav(folios, new PdfExportOptions(true, false)));
        var objs = Objects(pdf);
        var pageObjs = PageObjects(objs);
        pageObjs.Should().HaveCount(3);
        var catalog = objs.Values.Single(v => Regex.IsMatch(v, @"/Type\s*/Catalog"));
        catalog.Should().Contain("/Outlines").And.Contain("/PageMode /UseOutlines");
        var outline = objs.Values.Single(v => v.Contains("/Type /Outlines"));
        outline.Should().Contain("/Count 3");
        var items = objs.Values.Where(v => v.Contains("/Parent") && v.Contains("/Title")).ToList();
        items.Should().HaveCount(3);
        string Title(string o) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(Regex.Match(o, @"/Title <FEFF([0-9A-F]+)>").Groups[1].Value));
        items.Select(Title).Should().Equal("1 – F1", "2 – Puissance", "3 – F3");
        items.Select(o => int.Parse(Regex.Match(o, @"/Dest \[(\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture)).Should().Equal(pageObjs);
        Links(pdf).Should().BeEmpty();
    }

    [Fact]
    public void Cross_reference_texts_become_links_to_the_cited_folio_page()
    {
        var (pages, folios) = Scene(n => n == 1
            ? [Xref(100, 50, "/3.2", TextAnchor.BottomRight), Xref(200, 80, "/2.1 /3.4"), Xref(300, 120, "/9.1"), Xref(300, 140, "/2.99"), Xref(300, 160, "K1 13-14")]
            : []);
        var pdf = Write(pages, Nav(folios, new PdfExportOptions(false, true)));
        var pageObjs = PageObjects(Objects(pdf));
        var links = Links(pdf);
        links.Should().OnlyContain(l => l.Page == 0 && l.Obj.Contains("/F 4") && l.Obj.Contains("/Subtype /Link"));
        links.Select(l => l.Dest).Should().Equal(pageObjs[2], pageObjs[1], pageObjs[2]);   // /9.1 : folio absent ; /2.99 : colonne hors grille ; « K1 13-14 » : pas un renvoi
        // le premier lien : texte aligné à droite en x = 100 mm, ligne de base y = 50 mm (page de 297 mm = 841,89 pt)
        const double pt = 72.0 / 25.4;
        var r = links[0].Rect;
        r[2].Should().BeApproximately(100 * pt, 0.1);
        r[0].Should().BeLessThan(r[2] - 5);
        r[1].Should().BeApproximately(841.89 - ((50 + (DrawPlacement.SmallHeight * 0.2)) * pt), 0.2);
        r[3].Should().BeApproximately(841.89 - ((50 - (DrawPlacement.SmallHeight * 0.8)) * pt), 0.2);
        // deux renvois dans un texte : deux rectangles distincts, le second à droite du premier
        links[1].Rect[2].Should().BeLessThan(links[2].Rect[0] + 0.5);
    }

    [Fact]
    public void Only_the_rightmost_text_of_a_row_is_linked_so_pin_numbers_in_dash_format_are_not()
    {
        var (pages, folios) = Scene(n => n == 1 ? [Xref(10, 50, "3-2"), Xref(30, 50, "2-3")] : []);
        var pdf = Write(pages, Nav(folios, new PdfExportOptions(false, true), CrossRefFormat.Dash));
        Links(pdf).Should().ContainSingle().Which.Dest.Should().Be(PageObjects(Objects(pdf))[1]);
    }

    [Fact]
    public void Attached_documents_are_embedded_byte_for_byte_with_unique_sorted_names_and_a_consistent_xref()
    {
        var (pages, folios) = Scene(n => []);
        var binary = Enumerable.Range(0, 256).Select(i => (byte)i).Concat(Encoding.ASCII.GetBytes("endstream endobj")).ToArray();
        var nav = Nav(folios, new PdfExportOptions(false, false, false, true)) with { Files = [new PdfEmbeddedFile("notice (moteur).pdf", "Notice", binary), new PdfEmbeddedFile("PV essai.txt", "PV", [1, 2, 3]), new PdfEmbeddedFile("pv ESSAI.txt", "", [9])] };
        var pdf = Write(pages, nav);
        var objs = Objects(pdf);
        var catalog = objs.Values.Single(v => Regex.IsMatch(v, @"/Type\s*/Catalog"));
        catalog.Should().Contain("/EmbeddedFiles").And.Contain("/PageMode /UseAttachments");
        var specs = objs.Values.Where(v => v.Contains("/Type /Filespec")).ToList();
        specs.Should().HaveCount(3);
        specs.Should().Contain(v => v.Contains("/F (notice _moteur_.pdf)"), "nom ASCII sûr pour /F, nom exact en /UF");
        var keys = Regex.Matches(catalog, @"<(FEFF[0-9A-F]*)> \d+ 0 R").Select(m => m.Groups[1].Value).ToList();
        keys.Should().HaveCount(3).And.OnlyHaveUniqueItems().And.BeInAscendingOrder(StringComparer.Ordinal);
        keys.Should().Contain(PdfNavigationPatch.HexTitle("pv ESSAI (2).txt")[1..^1], "sans casse, suffixe avant l'extension");
        // le flux incorporé contient exactement les octets, longueur déclarée comprise
        int at = pdf.IndexOf("/Length 272 /Params <</Size 272>>>>\nstream\n", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var start = pdf.IndexOf("stream\n", at, StringComparison.Ordinal) + 7;
        Encoding.Latin1.GetBytes(pdf.Substring(start, binary.Length)).Should().Equal(binary);
        pdf[(start + binary.Length)..].Should().StartWith("\nendstream");
        int sx = int.Parse(Regex.Match(pdf, @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value, CultureInfo.InvariantCulture);
        pdf[sx..].Should().StartWith("xref");
    }

    [Fact]
    public void Xref_file_is_consistent_after_the_incremental_update()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        var pdf = Write(pages, Nav(folios));
        int sx = int.Parse(Regex.Match(pdf, @"startxref\n(\d+)\n%%EOF\n$").Groups[1].Value, CultureInfo.InvariantCulture);
        pdf[sx..].Should().StartWith("xref");
        int prev = int.Parse(Regex.Match(pdf[sx..], @"/Prev (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        pdf[prev..].Should().StartWith("xref");
        // chaque entrée de la dernière section désigne bien « n 0 obj »
        var section = Regex.Match(pdf[sx..], @"^xref\n(.*?)trailer", RegexOptions.Singleline).Groups[1].Value;
        var lines = section.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int no = 0, seen = 0;
        foreach (var l in lines)
        {
            if (l.EndsWith(" n ", StringComparison.Ordinal) || l.EndsWith(" n", StringComparison.Ordinal))
            {
                int off = int.Parse(l[..10], CultureInfo.InvariantCulture);
                pdf[off..].Should().StartWith($"{no} 0 obj");
                no++; seen++;
            }
            else no = int.Parse(l.Split(' ')[0], CultureInfo.InvariantCulture);
        }
        seen.Should().BeGreaterThan(3);
    }

    [Fact]
    public void Plain_export_has_neither_outline_nor_annotation()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        foreach (var pdf in new[] { Write(pages, null), Write(pages, Nav(folios, new PdfExportOptions(false, false))) })
        {
            pdf.Should().NotContain("/Outlines").And.NotContain("/Annots").And.NotContain("/Link");
            pdf.Should().NotContain("pdfaid");
        }
    }

    [Fact]
    public void PdfA_option_writes_the_archival_markers_and_keeps_links_printable()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        var pdf = Write(pages, Nav(folios, new PdfExportOptions(true, true, true)));
        pdf.Should().Contain("pdfaid:part").And.Contain("pdfaid:conformance");
        // l'identifiant de document du trailer d'origine est repris par la mise à jour incrémentale
        Regex.Matches(pdf, @"/ID\s*\[").Count.Should().Be(2);
        Links(pdf).Should().NotBeEmpty().And.OnlyContain(l => l.Obj.Contains("/F 4"));
    }

    /// <summary>
    /// Contrôle INTERNE minimal de structure (pas une validation PDF/A : veraPDF ou équivalent reste nécessaire) : métadonnées XMP référencées par le catalogue
    /// et déclarant pdfaid, chaque descripteur de police avec un fichier de police incorporé (et au moins une police), pas de chiffrement, /F 4 sur les liens.
    /// Retourne les écarts constatés.
    /// </summary>
    private static List<string> PdfAStructureProblems(string pdf)
    {
        var problems = new List<string>();
        var objs = Objects(pdf);
        var catalog = objs.Values.Single(v => Regex.IsMatch(v, @"/Type\s*/Catalog"));
        var meta = Regex.Match(catalog, @"/Metadata\s+(\d+) 0 R");
        if (!meta.Success) problems.Add("catalogue sans /Metadata");
        else if (!objs.TryGetValue(int.Parse(meta.Groups[1].Value, CultureInfo.InvariantCulture), out var xmp) || !xmp.Contains("pdfaid:part") || !xmp.Contains("pdfaid:conformance"))
            problems.Add("flux XMP absent ou sans identification pdfaid");
        var descriptors = objs.Values.Where(v => Regex.IsMatch(v, @"/Type\s*/FontDescriptor")).ToList();
        if (descriptors.Count == 0) problems.Add("aucune police");
        problems.AddRange(descriptors.Where(d => !Regex.IsMatch(d, @"/FontFile[23]?\s+\d+ 0 R")).Select(_ => "police non incorporée"));
        if (Regex.IsMatch(pdf, @"/Encrypt\b")) problems.Add("PDF chiffré");
        problems.AddRange(Links(pdf).Where(l => !Regex.IsMatch(l.Obj, @"/F\s+4\b")).Select(_ => "lien sans /F 4"));
        return problems;
    }

    [Fact]
    public void PdfA_option_passes_the_minimal_internal_structure_check()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1"), Xref(10, 70, "texte incorporé")]);
        PdfAStructureProblems(Write(pages, Nav(folios, new PdfExportOptions(true, true, true)))).Should().BeEmpty();
    }

    [Fact]
    public void Structure_check_detects_a_missing_xmp_stream_so_it_is_not_vacuous()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        PdfAStructureProblems(Write(pages, Nav(folios, new PdfExportOptions(true, true, false)))).Should().Contain("catalogue sans /Metadata");
    }

    [Fact]
    public void PdfA_3b_is_not_offered_because_skia_only_produces_part_2_conformance_B()
    {
        // SkiaSharp 2.88 n'expose qu'un booléen PdfA ; le flux XMP déclare la partie 2, niveau B : aucune réécriture de l'identification en 3b (ce serait un faux)
        typeof(SkiaSharp.SKDocumentPdfMetadata).GetProperties().Select(p => p.Name).Where(n => n.Contains("PdfA", StringComparison.OrdinalIgnoreCase)).Should().Equal("PdfA");
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        var pdf = Write(pages, Nav(folios, new PdfExportOptions(true, true, true)));
        Regex.Match(pdf, @"pdfaid:part>\s*(\d)\s*<|pdfaid:part=""(\d)""").Groups.Cast<Group>().Skip(1).First(g => g.Success).Value.Should().Be("2");
        Regex.Match(pdf, @"pdfaid:conformance>\s*(\w)\s*<|pdfaid:conformance=""(\w)""").Groups.Cast<Group>().Skip(1).First(g => g.Success).Value.Should().Be("B");
    }

    [Fact]
    public void Folio_without_exported_target_keeps_valid_pdf_and_bookmarks_only_for_exported_folios()
    {
        var (pages, folios) = Scene(n => [Xref(10, 50, "/2.1")]);
        var subset = pages.Take(1).ToList();
        var pdf = Write(subset, Nav(folios, new PdfExportOptions(true, true)));
        Objects(pdf).Values.Count(v => v.Contains("/Title") && v.Contains("/Parent")).Should().Be(1);
        Links(pdf).Should().BeEmpty();
    }

    [Fact]
    public void Bookmarks_follow_page_order_with_one_section_node_per_contiguous_run()
    {
        // sections (vide, A, A, B, vide, A) : plan 1, A(2, 3), B(4), 5, A(6) — jamais 1, 5, A(2, 3, 6), B(4)
        var sections = new[] { "", "A", "A", "B", "", "A" };
        var (pages, folios) = Scene(n => [], 6);
        var nav = new PdfNavigation(new PdfExportOptions(),
            folios.Select((f, i) => new PdfFolioRef(f.Id, f.Number, f.Number.ToString(CultureInfo.InvariantCulture), f.Columns, sections[i])).ToList(), CrossRefFormat.SlashDot);
        static string Flat(PdfBookmark b) => b.Children is { } c ? $"{b.Title}@{b.Page}({string.Join(",", c.Select(Flat))})" : $"{b.Title}@{b.Page}";
        PdfFolioExport.Bookmarks(pages, nav).Select(Flat).Should().Equal("1@0", "A@1(2@1,3@2)", "B@3(4@3)", "5@4", "A@5(6@5)");

        // ordre des folios fournis différent de l'ordre des pages : le plan suit les pages
        var reversed = nav with { Folios = nav.Folios.Reverse().ToList() };
        PdfFolioExport.Bookmarks(pages, reversed).Select(Flat).Should().Equal("1@0", "A@1(2@1,3@2)", "B@3(4@3)", "5@4", "A@5(6@5)");
    }

    [Fact]
    public void Unrecognised_pdf_structure_falls_back_to_the_plain_pdf_with_a_warning()
    {
        var (pages, _) = Scene(n => [Xref(10, 50, "/2.1")]);
        var plain = Encoding.Latin1.GetBytes(Write(pages, null));
        var bookmarks = new List<PdfBookmark> { new("1", 0) };
        var links = new List<PdfLinkAnnotation> { new(0, 10, 10, 20, 20, 1) };

        // xref en flux / sections multiples : le mot-clé « xref » n'est plus à l'offset annoncé
        var text = Encoding.Latin1.GetString(plain);
        int sx = text.LastIndexOf("startxref", StringComparison.Ordinal);
        int xref = int.Parse(Regex.Match(text[sx..], @"startxref\s+(\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
        var forged = Encoding.Latin1.GetBytes(text[..xref] + "XREF" + text[(xref + 4)..]);
        var warnings = new List<string>();
        PdfFolioExport.WithNavigation(forged, bookmarks, links, warnings.Add).Should().Equal(forged);
        warnings.Should().ContainSingle().Which.Should().Be("PDF exporté sans navigation : structure PDF inattendue (xref) : signets, liens et documents joints non ajoutés");

        // offset hors du fichier (erreur d'analyse non prévue) : même repli, jamais d'exception
        var outOfRange = Encoding.Latin1.GetBytes(text[..sx] + "startxref\n999999999\n%%EOF\n");
        warnings.Clear();
        PdfFolioExport.WithNavigation(outOfRange, bookmarks, links, warnings.Add).Should().Equal(outOfRange);
        warnings.Should().ContainSingle().Which.Should().StartWith("PDF exporté sans navigation : structure PDF inattendue (");

        // sans destinataire d'avertissement : repli silencieux pour l'appelant, mais jamais d'échec
        PdfFolioExport.WithNavigation(forged, bookmarks, links, null).Should().Equal(forged);
        // structure reconnue : navigation ajoutée, aucun avertissement
        warnings.Clear();
        PdfFolioExport.WithNavigation(plain, bookmarks, links, warnings.Add).Length.Should().BeGreaterThan(plain.Length);
        warnings.Should().BeEmpty();
    }
}
