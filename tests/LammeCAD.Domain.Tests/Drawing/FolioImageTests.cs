using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.See;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Image posée sur un folio : géométrie, éditions, sorties, et lecture du contenu binaire d'une image SEE (entrée non fiable).</summary>
public class FolioImageTests
{
    private static readonly EntityId FolioId = EntityId.New();

    private static (ImageAsset Asset, FolioImage Image) Placed(Rect2 box)
    {
        var asset = ImageFormats.Create(ImageKit.PngHeader(60, 30), "plan").Value!;
        return (asset, new FolioImage { Id = EntityId.New(), FolioId = FolioId, ImageId = asset.Id, Box = box });
    }

    [Fact]
    public void Its_frame_is_its_bounds_and_a_click_inside_selects_it()
    {
        var (_, im) = Placed(new Rect2(10, 20, 60, 30));
        EntityGeometry.Bounds(im).Should().Be(new Rect2(10, 20, 60, 30));
        EntityGeometry.Distance(im, new Point2(40, 35)).Should().Be(0);
        EntityGeometry.Distance(im, new Point2(80, 35)).Should().BeApproximately(10, 1e-9);
    }

    [Fact]
    public void Move_rotate_and_mirror_carry_the_frame_but_never_turn_or_flip_the_picture()
    {
        var (_, im) = Placed(new Rect2(10, 20, 60, 30));
        ((FolioImage)im.Translate(new Vector2(5, -5))).Box.Should().Be(new Rect2(15, 15, 60, 30));
        var turned = (FolioImage)im.RotateAround(new Point2(0, 0), 1);
        turned.Box.Width.Should().Be(60, "l'image garde son sens");
        turned.Box.Height.Should().Be(30);
        (turned.Box.X + 30, turned.Box.Y + 15).Should().Be((-35d, 40d), "le centre (40 ; 35) tourne d'un quart de tour");
        var mirrored = (FolioImage)im.MirrorAcross(100);
        mirrored.Box.Should().Be(new Rect2(130, 20, 60, 30));
        ((FolioImage)mirrored.MirrorAcross(100)).Should().Be(im);
    }

    [Fact]
    public void Outputs_draw_it_with_the_project_image_and_skip_it_when_the_image_is_gone()
    {
        var folio = new Folio { Id = FolioId };
        var (asset, im) = Placed(new Rect2(10, 20, 60, 30));
        var inputs = new DrawingInputs(null, null, null, 1, TitleBlocks.Standard);
        var lib = new InMemorySymbolCatalog(Array.Empty<SymbolDefinition>());
        var drawn = FolioDrawingBuilder.Build(folio, new List<Entity> { folio, asset, im }, lib, inputs);
        drawn.Items.OfType<DrawImage>().Should().Contain(d => d.Box == im.Box && d.Image.Id == asset.Id);
        var orphan = FolioDrawingBuilder.Build(folio, new List<Entity> { folio, im }, lib, inputs);
        orphan.Items.OfType<DrawImage>().Should().NotContain(d => d.Box == im.Box);
    }

    [Fact]
    public void It_survives_a_round_trip_through_the_project_format()
    {
        var (_, im) = Placed(new Rect2(10.5, 20, 60, 30.25));
        var json = JsonSerializer.Serialize<Entity>(im);
        json.Should().Contain("\"$kind\":\"folioImage\"");
        JsonSerializer.Deserialize<Entity>(json).Should().Be(im);
    }

    // ---------- contenu binaire d'une image SEE ----------

    [Fact]
    public void A_SEE_picture_gives_its_bytes_file_name_and_frame()
    {
        var png = ImageKit.PngHeader(612, 714);
        var image = SeeImageBlob.Parse(7, 3, ImageKit.SeeImage(png, "1.png", 40.5f, -9f, 440.5f, 514f))!;
        image.Should().NotBeNull();
        (image.Id, image.SheetId, image.Name).Should().Be((7L, 3L, "1.png"));
        image.Data.Should().Equal(png);
        (image.X1, image.Y1, image.X2, image.Y2).Should().Be((40.5, -9d, 440.5, 514d));
    }

    [Theory]
    [InlineData("vide")]
    [InlineData("longueur d'image trop grande")]
    [InlineData("nom tronqué")]
    [InlineData("cadre absent")]
    [InlineData("réel non fini")]
    public void A_damaged_SEE_picture_is_refused_without_exception(string damage)
    {
        var good = ImageKit.SeeImage(ImageKit.PngHeader(10, 10), "a.png", 0, 0, 10, 10, tail: 0);
        byte[] bad = damage switch
        {
            "vide" => Array.Empty<byte>(),
            "longueur d'image trop grande" => Patch(good, 0, uint.MaxValue),
            "nom tronqué" => Patch(good, 4 + 33, 10_000),
            "cadre absent" => good[..^16],
            _ => Nan(good),
        };
        SeeImageBlob.Parse(1, 1, bad).Should().BeNull();
        SeeImageBlob.Parse(1, 1, null).Should().BeNull();
    }

    private static byte[] Patch(byte[] b, int at, uint v)
    {
        var c = (byte[])b.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(at), v);
        return c;
    }

    private static byte[] Nan(byte[] b)
    {
        var c = (byte[])b.Clone();
        BinaryPrimitives.WriteSingleLittleEndian(c.AsSpan(c.Length - 4), float.NaN);
        return c;
    }

    [Fact]
    public void A_layout_plan_maps_plan_units_onto_the_folio()
    {
        var plan = new SeePlan(1, 0, 0, 500, 500, 78.425, 6.925, 341.575, 270.075);
        var p = plan.ToSheet(250, 500)!.Value;
        p.X.Should().BeApproximately(210, 1e-9);
        p.Y.Should().BeApproximately(270.075, 1e-9);
        new SeePlan(1, 0, 0, 0, 500, 0, 0, 10, 10).ToSheet(1, 1).Should().BeNull("plan dégénéré");
    }
}
