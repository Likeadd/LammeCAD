using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Cellules image multiples (P26) : champ <c>image.nom</c>, validation, résolution, dessin. Aucun membre persisté n'est ajouté (format inchangé).</summary>
public class TitleBlockImagesTests
{
    private static ImageAsset Img(string name) => new() { Id = EntityId.New(), Name = name, MediaType = ImageFormats.Png, PixelWidth = 10, PixelHeight = 10, Data = new byte[] { 1 } };

    private static TitleBlockTemplate With(params TitleBlockCell[] cells) =>
        new("t", 100, 30, 0, 0, ValueList<Rect2>.Empty, cells.ToValueList());

    private static TitleBlockCell Cell(string field, double w = 20, double h = 10) => new(new Rect2(1, 1, w, h), "", field, 1, false, TextAnchor.BottomLeft, 0);

    [Theory]
    [InlineData("image.logo", true)]
    [InlineData("image.societe", true)]
    [InlineData("image.A_1", true)]
    [InlineData("image.", false)]
    [InlineData("image.a b", false)]
    [InlineData("image.é", false)]
    [InlineData("image.a.b", false)]
    [InlineData("project.name", false)]
    [InlineData("", false)]
    public void IsImageField_accepts_logo_and_valid_names_only(string field, bool expected) =>
        TitleBlocks.IsImageField(field).Should().Be(expected);

    [Fact]
    public void Validate_accepts_named_image_cells_and_requires_a_frame_inside_the_template()
    {
        TitleBlocks.Validate(With(Cell("image.societe"), Cell("image.certif"))).Should().BeEmpty();
        TitleBlocks.Validate(With(Cell("image.societe", 0, 10))).Should().ContainSingle().Which.Should().Contain("cadre de l'image");
        TitleBlocks.Validate(With(Cell("image.societe", 500, 10))).Should().ContainSingle().Which.Should().Contain("cadre de l'image");
        TitleBlocks.Validate(With(Cell("image.a b"))).Should().ContainSingle().Which.Should().Contain("champ inconnu");
    }

    [Fact]
    public void ResolveImage_matches_names_case_insensitively_and_the_logo_separately()
    {
        var logo = Img("logo.png"); var a = Img("Societe"); var b = Img("certif");
        var all = new[] { logo, a, b };
        TitleBlocks.ResolveImage("image.logo", logo, all).Should().Be(logo);
        TitleBlocks.ResolveImage("image.logo", null, all).Should().BeNull();
        TitleBlocks.ResolveImage("image.SOCIETE", logo, all).Should().Be(a);
        TitleBlocks.ResolveImage("image.absente", logo, all).Should().BeNull();
        TitleBlocks.ResolveImage("image.societe", logo, null).Should().BeNull();
        TitleBlocks.ResolveImage("project.name", logo, all).Should().BeNull();
    }

    [Fact]
    public void Draw_paints_each_image_cell_with_its_own_image_and_skips_unresolved_ones()
    {
        var a = Img("societe"); var b = Img("certif"); var logo = Img("logo.png");
        var t = With(Cell("image.societe"), Cell("image.certif"), Cell("image.logo"), Cell("image.absente"));
        var items = TitleBlocks.Draw(t, ValueMap.Empty, 100, 30, logo, new[] { a, b }).OfType<DrawImage>().ToList();
        items.Select(i => i.Image).Should().Equal(a, b, logo);
    }

    [Fact]
    public void Draw_without_the_images_argument_is_unchanged_for_the_logo()
    {
        var logo = Img("logo.png");
        var t = With(Cell("image.logo"), Cell("image.societe"));
        TitleBlocks.Draw(t, ValueMap.Empty, 100, 30, logo).OfType<DrawImage>().Select(i => i.Image).Should().Equal(logo);
        TitleBlocks.Draw(t, ValueMap.Empty, 100, 30).OfType<DrawImage>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Logo Client.png", "Logo_Client")]
    [InlineData("société.jpg", "soci_t")]
    [InlineData("___.png", "image")]
    [InlineData("", "image")]
    [InlineData("0123456789012345678901234567890123456789.png", "01234567890123456789012345678901")]
    public void SuggestImageName_always_gives_a_valid_name(string file, string expected)
    {
        var n = TitleBlocks.SuggestImageName(file);
        n.Should().Be(expected);
        TitleBlocks.IsImageName(n).Should().BeTrue();
    }

    [Fact]
    public void A_template_with_named_image_cells_round_trips_through_the_vtb_codec()
    {
        var t = With(Cell("image.societe"), Cell("image.certif"));
        TitleBlocks.TryDecode(TitleBlocks.Encode(t)).Value.Should().Be(t);
    }
}
