using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Logo (cellule image, contrôle d'image non fiable) et tableau de révisions du cartouche.</summary>
public class TitleBlockLogoRevisionTests
{
    private static ImageAsset Logo(int w = 200, int h = 100) =>
        ImageFormats.Create(ImageKit.PngHeader(w, h), "logo.png").Value!;

    private static ProjectInfo Info(params DrawingRevision[] rows) =>
        new() { Id = EntityId.New(), Name = "P", Revisions = new ValueList<DrawingRevision>(rows) };

    private static DrawingRevision Rev(string i, string d = "2026-01-02") => new(i, d, "JD", "desc " + i, ValueMap.Empty);

    [Fact]
    public void Valid_png_and_jpeg_headers_give_format_and_size()
    {
        var png = ImageFormats.Inspect(ImageKit.PngHeader(300, 120));
        png.IsOk.Should().BeTrue();
        png.Value.Should().Be(new ImageFormats.Info(ImageFormats.Png, 300, 120));
        var jpg = ImageFormats.Inspect(ImageKit.JpegHeader(64, 48));
        jpg.Value.Should().Be(new ImageFormats.Info(ImageFormats.Jpeg, 64, 48));
    }

    [Fact]
    public void Hostile_images_are_refused_with_a_reason()
    {
        ImageFormats.Inspect(Array.Empty<byte>()).IsOk.Should().BeFalse();
        ImageFormats.Inspect(new byte[ImageFormats.MaxBytes + 1]).Error.Should().Contain("volumineuse");
        ImageFormats.Inspect("GIF89a....."u8.ToArray()).Error.Should().Contain("non pris en charge");
        ImageFormats.Inspect(ImageKit.PngHeader(100_000, 10)).Error.Should().Contain("hors bornes");
        ImageFormats.Inspect(ImageKit.PngHeader(0, 10)).Error.Should().Contain("nulles");
        ImageFormats.Inspect(ImageKit.PngHeader(8000, 8000)).Error.Should().Contain("pixels");
        ImageFormats.Inspect(ImageKit.PngHeader(10, 10)[..20]).IsOk.Should().BeFalse("PNG tronqué");
        ImageFormats.Inspect(ImageKit.JpegHeader(10, 10)[..9]).IsOk.Should().BeFalse("JPEG tronqué");
        ImageFormats.Inspect(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9, 0, 0 }).IsOk.Should().BeFalse("JPEG sans SOF");
    }

    [Fact]
    public void Ten_thousand_mutations_never_throw()
    {
        var rnd = new Random(7);
        var seeds = new[] { ImageKit.PngHeader(64, 64), ImageKit.JpegHeader(64, 64) };
        for (int n = 0; n < 10_000; n++)
        {
            var b = (byte[])seeds[n % 2].Clone();
            for (int k = rnd.Next(1, 4); k > 0; k--) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
            var cut = rnd.Next(0, b.Length + 1);
            var act = () => ImageFormats.Inspect(b.AsSpan(0, cut));
            act.Should().NotThrow();
        }
    }

    [Fact]
    public void Entity_check_detects_lying_metadata()
    {
        var ok = Logo();
        ImageFormats.Check(ok).Should().BeNull();
        ImageFormats.Check(ok with { MediaType = ImageFormats.Jpeg }).Should().Contain("type");
        ImageFormats.Check(ok with { PixelWidth = 5 }).Should().Contain("dimensions");
        ImageFormats.Check(ok with { Name = "a\nb" }).Should().Contain("nom");
    }

    [Theory]
    [InlineData("", "A")]
    [InlineData("-", "A")]
    [InlineData("A", "B")]
    [InlineData("Y", "Z")]
    [InlineData("Z", "AA")]
    [InlineData("AZ", "BA")]
    [InlineData("ZZ", "AAA")]
    [InlineData("3", "4")]
    [InlineData("rev x", "A")]
    public void Next_index_sequence(string previous, string expected) => DrawingRevisions.NextIndex(previous).Should().Be(expected);

    [Fact]
    public void Revision_fields_expose_current_and_last_rows_most_recent_first()
    {
        var folio = new Folio { Id = EntityId.New() };
        var none = TitleBlocks.Fields(Info(), folio, 1);
        none["project.revision"].Should().Be("-");
        none["revision.1.index"].Should().BeEmpty();

        var f = TitleBlocks.Fields(Info(Rev("A"), Rev("B"), Rev("C")), folio, 1);
        f["revision.current"].Should().Be("C");
        f["revision.1.index"].Should().Be("C");
        f["revision.3.index"].Should().Be("A");
        f["revision.4.index"].Should().BeEmpty();
        f["revision.author"].Should().Be("JD");
    }

    [Fact]
    public void Full_template_is_valid_and_draws_logo_and_revision_table()
    {
        TitleBlocks.Validate(TitleBlocks.Full with { Id = "full-copy" }).Should().BeEmpty("gabarit conforme (l'identifiant « full » est réservé)");
        TitleBlocks.Validate(TitleBlocks.Full).Should().ContainMatch("*réservé*");
        TitleBlocks.Find("FULL", Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Full);
        var folio = new Folio { Id = EntityId.New(), Number = 1 };
        var fields = TitleBlocks.Fields(Info(Rev("A"), Rev("B")), folio, 1);

        var withLogo = TitleBlocks.Draw(TitleBlocks.Full, fields, 420, 297, Logo());
        var img = withLogo.OfType<DrawImage>().Should().ContainSingle().Subject;
        img.Box.Should().Be(new Rect2(420 - 15 - 180 + 1, 297 - 15 - 64 + 41, 28, 22));
        withLogo.OfType<DrawText>().Select(t => t.Text).Should().Contain(new[] { "B", "A", "desc B", "2026-01-02" });

        TitleBlocks.Draw(TitleBlocks.Full, fields, 420, 297).OfType<DrawImage>().Should().BeEmpty("sans logo, la cellule reste vide");
        TitleBlocks.Draw(TitleBlocks.Standard, fields, 420, 297, Logo()).OfType<DrawImage>().Should().BeEmpty();
    }

    [Fact]
    public void Standard_and_extended_drawings_are_unchanged_by_the_new_parameters()
    {
        var folio = new Folio { Id = EntityId.New(), Number = 1 };
        var fields = TitleBlocks.Fields(Info(), folio, 1);
        TitleBlocks.Draw(TitleBlocks.Standard, fields, 420, 297).Should().Equal(TitleBlocks.Draw(TitleBlocks.Standard, fields, 420, 297, null));
        TitleBlocks.Draw(TitleBlocks.Extended, fields, 420, 297).OfType<DrawImage>().Should().BeEmpty();
    }

    [Fact]
    public void Logo_is_found_by_setting_only()
    {
        var logo = Logo();
        var info = Info() with { Settings = ValueMap.Empty.With(TitleBlocks.SettingLogo, logo.Id.ToString()) };
        TitleBlocks.Logo(new[] { logo }, info).Should().Be(logo);
        TitleBlocks.Logo(new[] { logo }, Info()).Should().BeNull();
        TitleBlocks.Logo(Array.Empty<ImageAsset>(), info).Should().BeNull();
        TitleBlocks.Logo(new[] { logo }, Info() with { Settings = ValueMap.Empty.With(TitleBlocks.SettingLogo, "pas-un-guid") }).Should().BeNull();
    }

    [Fact]
    public void Image_cell_needs_a_box_inside_the_template_and_round_trips_through_the_codec()
    {
        TitleBlockTemplate With(Rect2 box) => new("logo-perso", 100, 30, 10, 10, ValueList<Rect2>.Empty,
            ValueList.Of(new TitleBlockCell(box, "", TitleBlocks.ImageLogoField, 1, false, TextAnchor.BottomLeft, 0)));
        TitleBlocks.Validate(With(new Rect2(2, 2, 20, 20))).Should().BeEmpty();
        TitleBlocks.Validate(With(new Rect2(2, 2, 0, 20))).Should().ContainMatch("*logo*");
        TitleBlocks.Validate(With(new Rect2(90, 2, 20, 20))).Should().ContainMatch("*logo*");
        TitleBlocks.Validate(With(new Rect2(2, 2, double.NaN, 20))).Should().ContainMatch("*logo*");
        var t = With(new Rect2(2, 2, 20, 20));
        TitleBlocks.TryDecode(TitleBlocks.Encode(t)).Value.Should().Be(t);
    }

    [Fact]
    public void Fingerprint_is_stable_ignores_the_folio_index_and_detects_content_changes()
    {
        var f = new Folio { Id = EntityId.New(), Number = 1 };
        var t1 = new TextItem { Id = new EntityId(Guid.Parse("00000000-0000-0000-0000-000000000001")), FolioId = f.Id, Text = "a" };
        var a = DrawingRevisions.Fingerprint(f, new Entity[] { t1 });
        a.Should().HaveLength(16).And.Be(DrawingRevisions.Fingerprint(f, new Entity[] { t1 }));
        DrawingRevisions.Fingerprint(f with { Revision = "B" }, new Entity[] { t1 }).Should().Be(a);
        DrawingRevisions.Fingerprint(f, new Entity[] { t1 with { Text = "b" } }).Should().NotBe(a);
        DrawingRevisions.Fingerprint(f with { Title = "x" }, new Entity[] { t1 }).Should().NotBe(a);
        DrawingRevisions.Fingerprint(f, new Entity[] { t1 with { FolioId = EntityId.New() } }).Should().NotBe(a, "une entité d'un autre folio est ignorée");
    }

    /// <summary>JPEG : SOI, <paramref name="app1"/> segments APP1 de <paramref name="payload"/> octets, puis le SOF0 de <see cref="ImageKit.JpegHeader"/>.</summary>
    private static byte[] JpegWithSegments(int app1, int payload, int width = 64, int height = 48)
    {
        var ms = new MemoryStream();
        ms.Write(new byte[] { 0xFF, 0xD8 });
        for (int i = 0; i < app1; i++)
        {
            int len = payload + 2;
            ms.Write(new byte[] { 0xFF, 0xE1, (byte)(len >> 8), (byte)len });
            ms.Write(new byte[payload]);
        }
        ms.Write(ImageKit.JpegHeader(width, height).AsSpan(2));
        return ms.ToArray();
    }

    [Theory]
    [InlineData(70, 16)]
    [InlineData(1000, 4)]
    [InlineData(30, 60_000)]
    public void Jpeg_with_many_segments_before_the_SOF_is_accepted(int segments, int payload)
    {
        var data = JpegWithSegments(segments, payload);
        ImageFormats.Inspect(data).Value.Should().Be(new ImageFormats.Info(ImageFormats.Jpeg, 64, 48));
        ImageFormats.Create(data, "logo.jpg").IsOk.Should().BeTrue();
    }

    [Fact]
    public void Jpeg_refusals_give_the_exact_reason()
    {
        ImageFormats.Inspect(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9, 0, 0 }).Error.Should().Be("JPEG illisible : aucun en-tête de dimensions (SOF) avant les données d'image");
        ImageFormats.Inspect(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0, 2 }).Error.Should().Contain("aucun en-tête de dimensions (SOF)");
        var noSof = JpegWithSegments(3, 10)[..^19];   // SOF retiré : les données s'arrêtent après les segments APP1
        ImageFormats.Inspect(noSof).Error.Should().Be("JPEG illisible : fin des données avant l'en-tête de dimensions (SOF)");
        var cut = JpegWithSegments(2, 100)[..60];
        ImageFormats.Inspect(cut).Error.Should().Be("JPEG illisible : segment tronqué");
        // au-delà de 2 Mo : refus par la taille avant tout parcours
        ImageFormats.Inspect(JpegWithSegments(40, 60_000)).Error.Should().Contain("trop volumineuse");
    }

    [Fact]
    public void Revision_rows_are_validated()
    {
        DrawingRevisions.Check(Rev("A")).Should().BeNull();
        DrawingRevisions.Check(Rev("A B")).Should().NotBeNull();
        DrawingRevisions.Check(Rev("TOOLONGINDEX")).Should().NotBeNull();
        DrawingRevisions.Check(Rev("A", "02/01/2026")).Should().Contain("date");
        DrawingRevisions.Check(Rev("A") with { Description = new string('x', 201) }).Should().Contain("description");
        DrawingRevisions.Check(Rev("A") with { Author = "a\tb" }).Should().Contain("auteur");
        DrawingRevisions.Check(Enumerable.Range(0, 201).Select(i => Rev("R" + i)).ToValueList()).Should().Contain("200");
    }

    [Fact]
    public void Json_round_trip_keeps_revisions_and_images_and_old_files_omit_the_field()
    {
        var info = Info(Rev("A"), Rev("B") with { Fingerprints = ValueMap.Empty.With("f", "0123") });
        DomainJson.Deserialize(DomainJson.Serialize(info)).Should().Be(info);
        DomainJson.Serialize(Info()).Should().NotContain("Revisions", "projet sans révision : octets inchangés");
        var legacy = DomainJson.Deserialize(DomainJson.Serialize(Info()));
        ((ProjectInfo)legacy).Revisions.Count.Should().Be(0);

        var img = Logo();
        var back = (ImageAsset)DomainJson.Deserialize(DomainJson.Serialize(img));
        back.Should().Be(img);
        back.Data.Should().Equal(img.Data);
    }
}
