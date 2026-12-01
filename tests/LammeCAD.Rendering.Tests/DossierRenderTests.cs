using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Dossier (P23) : page de garde et sommaire rendus par Skia raster (PNG), PDF avec signets Section › folio et métadonnées.</summary>
public class DossierRenderTests
{
    private const double Scale = 2;   // px/mm

    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("racine du dépôt introuvable");
    }

    private static EndFolioProject Project()
    {
        var p = new EndFolioProject();
        using (var tx = p.Doc.Begin("projet"))
        {
            tx.Update(p.Doc.Info! with
            {
                Name = "Poste de relevage des eaux usées", Client = "Société Exemple", Job = "AF-2026-014",
                Settings = new ValueMap(new Dictionary<string, string>
                {
                    ["project.author"] = "A. Dupont", ["project.address"] = "12 rue des Lilas, 69000 Lyon", ["project.description"] = "Commande de deux pompes et supervision.",
                }),
            });
            tx.Add(new Folio { Id = EntityId.New(), Name = "Armoire", Title = "Implantation armoire", Kind = FolioKind.Layout, Number = 2 });
            tx.Add(new Folio { Id = EntityId.New(), Name = "Commande", Title = "Commande moteur", Number = 3 });
            tx.Commit();
        }
        new FolioService(p.Doc).SetSection(new[] { p.Doc.Folios.First().Id }, "Puissance");
        return p;
    }

    private static int Ink(SKBitmap bmp, double x0, double y0, double x1, double y1)
    {
        int n = 0;
        for (int x = (int)(x0 * Scale); x < (int)(x1 * Scale) && x < bmp.Width; x++)
            for (int y = (int)(y0 * Scale); y < (int)(y1 * Scale) && y < bmp.Height; y++)
            {
                var c = bmp.GetPixel(x, y);
                if (Math.Abs(c.Red - 255) + Math.Abs(c.Green - 255) + Math.Abs(c.Blue - 255) > 120) n++;
            }
        return n;
    }

    private static SKBitmap Render(EndFolioProject p, Folio folio, string name)
    {
        using var index = new SceneIndex(p.Doc, p.Catalog);
        var renderer = new SceneRenderer(p.Doc, index);
        var cam = new Camera();
        cam.SetView(new Point2(0, 0), Scale);
        var png = renderer.RenderPng(folio.Id, (int)(folio.Width * Scale), (int)(folio.Height * Scale), cam, new RenderOptions { ShowGrid = false });
        png.Length.Should().BeGreaterThan(3000);
        var dir = Path.Combine(Root(), "artifacts", "report-shots");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return SKBitmap.Decode(png);
    }

    [Fact]
    public void Cover_and_summary_render_with_frame_title_block_and_content()
    {
        var p = Project();
        new DossierService(p.Service).Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30"));

        var cover = p.GroupFolios("cover").Single();
        using var cbmp = Render(p, cover, "dossier-garde");
        Ink(cbmp, 0, 0, 420, 297).Should().BeGreaterThan(5000, "garde non vide");
        Ink(cbmp, 60, 40, 360, 100).Should().BeGreaterThan(800, "nom du projet en grand");
        Ink(cbmp, 120, 110, 360, 190).Should().BeGreaterThan(800, "client, affaire, auteur, date");
        Ink(cbmp, 0, 247, 420, 297).Should().BeGreaterThan(500, "cartouche du projet");

        using var sbmp = Render(p, p.GroupFolios("summary")[0], "dossier-sommaire");
        Ink(sbmp, 15, 40, 405, 120).Should().BeGreaterThan(800, "sommaire avec colonne de section");
    }

    private static (List<(FolioDrawing, PrintPage)> Pages, List<Folio> Folios) Pages(EndFolioProject p)
    {
        var folios = p.Doc.Folios.ToList();
        var entities = p.Doc.Entities.ToList();
        var job = PrintLayout.Plan(folios, new PrintSettings { Paper = PaperKind.FolioSize }, "Dossier");
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(pg => (new FolioDrawing(pg.FolioId, byId[pg.FolioId].Width, byId[pg.FolioId].Height,
            FolioDrawingBuilder.Build(byId[pg.FolioId], entities, p.Catalog, new DrawingInputs(null, null, null, folios.Count, TitleBlocks.Standard)).Items), pg)).ToList();
        return (pages, folios);
    }

    private static Dictionary<int, string> Objects(string pdf) =>
        Regex.Matches(pdf, @"(?<=\n)(\d+) 0 obj\n(.*?)endobj", RegexOptions.Singleline)
            .GroupBy(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Last().Groups[2].Value);

    private static string Title(string o) =>
        Encoding.BigEndianUnicode.GetString(Convert.FromHexString(Regex.Match(o, @"/Title <FEFF([0-9A-F]+)>").Groups[1].Value));

    [Fact]
    public void Pdf_outline_is_section_then_folio_in_dossier_order_with_metadata()
    {
        var p = Project();
        new DossierService(p.Service).Generate(new DossierRequest(DossierRequest.AllKinds, Today: "2026-11-30"));
        var (pages, folios) = Pages(p);
        var numbering = FolioNumbering.Of(p.Doc.Info);
        var refs = FolioSections.Sorted(folios).Select(f => new PdfFolioRef(f.Id, f.Number,
            $"{numbering.Label(f)} – {(f.Title.Length > 0 ? f.Title : f.Name)}", f.Columns, LammeCAD.Application.Reports.EndFolioService.SectionName(FolioSections.Of(f)))).ToList();
        using var ms = new MemoryStream();

        new PdfFolioExport().Write(ms, pages, new PdfMetadata("Poste de relevage des eaux usées", "LammeCAD", new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
            "A. Dupont", "Société Exemple – AF-2026-014"), CancellationToken.None, false, new PdfNavigation(new PdfExportOptions(true, true), refs, CrossRefFormat.SlashDot));

        var pdf = Encoding.Latin1.GetString(ms.ToArray());
        var objs = Objects(pdf);
        var root = objs.Values.Single(v => v.Contains("/Type /Outlines"));
        var items = objs.Where(kv => kv.Value.Contains("/Title") && kv.Value.Contains("/Parent")).ToDictionary(kv => kv.Key, kv => kv.Value);
        items.Should().HaveCount(refs.Select(r => r.Section).Distinct().Count() + refs.Count, "un signet par section et un par folio");
        root.Should().Contain($"/Count {items.Count}");
        var rootNo = objs.Single(kv => kv.Value == root).Key;

        var top = items.Where(kv => Regex.IsMatch(kv.Value, $@"/Parent {rootNo} 0 R")).OrderBy(kv => Regex.IsMatch(kv.Value, @"/Prev") ? 1 : 0).ToList();
        string Children(int no) => string.Join(" | ", items.Where(kv => kv.Value.Contains($"/Parent {no} 0 R")).Select(kv => Title(kv.Value)));
        var byTitle = top.ToDictionary(kv => Title(kv.Value), kv => kv.Key);
        // ordre des signets de premier niveau = ordre de chaînage /Next
        var chain = new List<string>();
        var cur = top.Single(kv => !kv.Value.Contains("/Prev"));
        while (true)
        {
            chain.Add(Title(cur.Value));
            var next = Regex.Match(cur.Value, @"/Next (\d+) 0 R");
            if (!next.Success) break;
            var no = int.Parse(next.Groups[1].Value, CultureInfo.InvariantCulture);
            cur = new KeyValuePair<int, string>(no, items[no]);
        }
        chain.Should().Equal("Page de garde", "Sommaire", "Schémas", "Puissance", "Borniers", "Câbles et fils", "Implantation", "Nomenclature");
        Children(byTitle["Page de garde"]).Should().Be("1 – Page de garde");
        Children(byTitle["Puissance"]).Should().Contain(" – ").And.NotContain("|");
        Children(byTitle["Implantation"]).Should().Be($"{folios.Single(f => f.Name == "Armoire").Number} – Implantation armoire");
        items[byTitle["Puissance"]].Should().Contain("/First").And.Contain("/Count 1");

        // métadonnées : titre = nom du projet, auteur, sujet = client / affaire
        var info = objs.Values.First(v => v.Contains("/Title") && v.Contains("/Author"));
        info.Should().Contain("/Author").And.Contain("/Subject").And.Contain("/Title");
        string Decode(string key)
        {
            var m = Regex.Match(info, $@"/{key} (<[0-9A-Fa-f]+>|\((?:\\.|[^)])*\))");
            m.Success.Should().BeTrue(key);
            var v = m.Groups[1].Value;
            return v.StartsWith('<') ? Encoding.BigEndianUnicode.GetString(Convert.FromHexString(v.Trim('<', '>')).Skip(2).ToArray()) : v.Trim('(', ')');
        }
        Decode("Author").Should().Contain("Dupont");
        Decode("Subject").Should().Contain("Exemple").And.Contain("AF-2026-014");
    }
}
