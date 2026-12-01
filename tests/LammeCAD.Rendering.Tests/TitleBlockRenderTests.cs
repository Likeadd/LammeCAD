using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Spec P14 § 4 (B1, B6, B7) : cartouche par folio, variables et gabarit du projet, rendu raster → PNG.</summary>
public class TitleBlockRenderTests
{
    private const int W = 840, H = 594;
    private static readonly EntityId Info = EntityId.New(), F1 = EntityId.New(), F2 = EntityId.New();

    private static Entity[] Content(ValueMap settings, ValueMap f1, ValueMap f2, params Entity[] extra) =>
        new Entity[]
        {
            new ProjectInfo { Id = Info, Name = "Projet", Settings = settings },
            new Folio { Id = F1, Name = "Folio 1", Number = 1, Properties = f1 },
            new Folio { Id = F2, Name = "Folio 2", Number = 2, Properties = f2 },
        }.Concat(extra).ToArray();

    private static SKBitmap Render(Entity[] entities, EntityId folio, string name)
    {
        var doc = new ProjectDocument();
        doc.Load(entities);
        var r = new SceneRenderer(doc, new SceneIndex(doc, new InMemorySymbolCatalog()));
        var cam = new Camera();
        cam.SetView(new Point2(-10, -10), 2);
        var png = r.RenderPng(folio, W, H, cam, new RenderOptions { ShowGrid = false });
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        var dir = Path.Combine(d!.FullName, "artifacts", "render-tests");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), png);
        return SKBitmap.Decode(png);
    }

    private static bool Same(SKBitmap a, SKBitmap b) => a.Bytes.AsSpan().SequenceEqual(b.Bytes);

    [Fact]
    public void B1_folio_extended_equals_project_extended_and_differs_from_standard()
    {
        var e = ValueMap.Empty.With(TitleBlocks.FolioSettingTemplate, "extended");
        using var folio2Ext = Render(Content(ValueMap.Empty.With("titleblock.template", "standard"), ValueMap.Empty, e), F2, "p14-b1-folio2-extended");
        using var folio1Std = Render(Content(ValueMap.Empty.With("titleblock.template", "standard"), ValueMap.Empty, e), F1, "p14-b1-folio1-standard");
        using var projExt = Render(Content(ValueMap.Empty.With("titleblock.template", "extended"), ValueMap.Empty, ValueMap.Empty), F2, "p14-b1-project-extended");
        using var projStd = Render(Content(ValueMap.Empty, ValueMap.Empty, ValueMap.Empty), F1, "p14-b1-project-standard");
        Same(folio2Ext, projExt).Should().BeTrue("folio 2 affecté à « extended » ≡ projet en « extended »");
        Same(folio1Std, projStd).Should().BeTrue("folio 1 suit le projet (standard)");
        Same(folio2Ext, folio1Std).Should().BeFalse();
    }

    [Fact]
    public void B6_unknown_id_draws_standard()
    {
        var bad = ValueMap.Empty.With(TitleBlocks.FolioSettingTemplate, "inconnu");
        using var a = Render(Content(ValueMap.Empty, ValueMap.Empty, bad), F2, "p14-b6-unknown");
        using var b = Render(Content(ValueMap.Empty, ValueMap.Empty, ValueMap.Empty), F2, "p14-b6-standard");
        Same(a, b).Should().BeTrue();
    }

    [Fact]
    public void Custom_definition_and_variables_are_drawn_folio_over_project()
    {
        var t = new TitleBlockTemplate("perso", 180, 28, 15, 15, ValueList.Of(new Rect2(0, 14, 180, 0)),
            ValueList.Of(new TitleBlockCell(new Rect2(3, 10, 0, 0), "Lieu : ", "var.Lieu", 5, true, TextAnchor.BottomLeft, 30)));
        var def = new TitleBlockDefinition { Id = EntityId.New(), Name = "Perso", Template = t };
        var follow = ValueMap.Empty.With(TitleBlocks.SettingTemplate, "perso");
        using var lyon = Render(Content(follow.With("var.Lieu", "Lyon"), ValueMap.Empty, ValueMap.Empty, def), F1, "p14-custom-lyon");
        using var paris = Render(Content(follow.With("var.Lieu", "Lyon"), ValueMap.Empty, ValueMap.Empty.With("var.Lieu", "Paris"), def), F2, "p14-custom-paris");
        using var lyon2 = Render(Content(follow.With("var.Lieu", "Lyon"), ValueMap.Empty, ValueMap.Empty.With("var.Lieu", "Paris"), def), F1, "p14-custom-lyon-f1");
        using var std = Render(Content(ValueMap.Empty, ValueMap.Empty, ValueMap.Empty), F1, "p14-custom-standard");
        Same(lyon, lyon2).Should().BeTrue("la variable du folio 2 n'affecte pas le folio 1");
        Same(lyon, paris).Should().BeFalse("folio 2 : « Paris » prime sur « Lyon »");
        Same(lyon, std).Should().BeFalse("le gabarit personnalisé est dessiné");
        // zone du cartouche (x 225..405 mm, y 254..282 mm) : de l'encre est présente
        int ink = 0;
        for (int x = 470; x < 830; x++) for (int y = 528; y < 584; y++) if (lyon.GetPixel(x, y) != Theme.Light.Paper) ink++;
        ink.Should().BeGreaterThan(200);
    }

    [Fact]
    public void B7_project_without_new_fields_renders_like_before()
    {
        // projet P13 : ni propriété de folio ni définition ; cartouche standard
        using var a = Render(new Entity[] { new ProjectInfo { Id = Info, Name = "Projet" }, new Folio { Id = F1, Name = "Folio 1" } }, F1, "p14-b7-legacy");
        using var b = Render(Content(ValueMap.Empty, ValueMap.Empty, ValueMap.Empty), F1, "p14-b7-two-folios");
        a.Width.Should().Be(b.Width);
        // le cartouche (même « Folio n » côté pied de page) est identique : on compare la zone du cartouche hors « Folio n/N »
        int diff = 0;
        for (int x = 470; x < 830; x++) for (int y = 528; y < 584; y++) if (a.GetPixel(x, y) != b.GetPixel(x, y)) diff++;
        diff.Should().Be(0);
    }

    [Fact]
    public void B7_legacy_project_renders_byte_for_byte_like_the_image_produced_before_L4b()
    {
        // image de référence produite sur le commit qui précède L4-b (f46688b), projet P13 : un folio, cartouche standard, grille masquée
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        var refPath = Path.Combine(d!.FullName, "tests", "LammeCAD.Rendering.Tests", "references", "titleblock-standard-p13.png");
        File.Exists(refPath).Should().BeTrue();
        var legacyF = new EntityId(new Guid("22222222-2222-2222-2222-222222222222"));
        using var now = Render(new Entity[]
        {
            new ProjectInfo { Id = new EntityId(new Guid("11111111-1111-1111-1111-111111111111")), Name = "Projet" },
            new Folio { Id = legacyF, Name = "Folio 1" },
        }, legacyF, "p14-b7-vs-reference");
        using var reference = SKBitmap.Decode(File.ReadAllBytes(refPath));
        now.Width.Should().Be(reference.Width);
        now.Height.Should().Be(reference.Height);
        Same(now, reference).Should().BeTrue("le rendu d'un projet P13 doit rester identique octet pour octet");
    }
}
