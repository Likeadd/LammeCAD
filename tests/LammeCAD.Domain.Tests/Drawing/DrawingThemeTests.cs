using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

public class DrawingThemeTests
{
    private static ProjectInfo P(ValueMap? s = null) => new() { Id = EntityId.New(), Name = "P", Settings = s ?? ValueMap.Empty };
    private static Folio F() => new() { Id = EntityId.New(), Name = "F", Number = 5, Width = 420, Height = 297 };

    [Theory]
    [InlineData("#0F6E56", 0xFF0F6E56u)]
    [InlineData("0f6e56", 0xFF0F6E56u)]
    [InlineData(" #FFFFFF ", 0xFFFFFFFFu)]
    [InlineData("aucune", 0u)]
    [InlineData("none", 0u)]
    public void Colors_parse(string s, uint expected) => DrawingThemes.ParseColor(s).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("rouge")]
    public void Invalid_colors_are_refused(string? s) => DrawingThemes.ParseColor(s).Should().BeNull();

    [Fact]
    public void Format_round_trips() => DrawingThemes.ParseColor(DrawingThemes.FormatColor(0xFF1F5FBF)).Should().Be(0xFF1F5FBFu);

    [Fact]
    public void Legacy_project_is_classic_and_preset_and_overrides_apply()
    {
        DrawingThemes.Default.Should().Be(DrawingThemes.Green, "palette des projets neufs (style B)");
        DrawingThemes.Of(null).Should().Be(DrawingThemes.Classic);
        DrawingThemes.Of(P()).Should().Be(DrawingThemes.Classic, "un projet existant sans palette se dessine comme avant");
        DrawingThemes.Of(P(ValueMap.Empty.With(DrawingThemes.PresetKey, "vert"))).Should().Be(DrawingThemes.Green);
        var t = DrawingThemes.Of(P(ValueMap.Empty.With(DrawingThemes.PresetKey, "BLEU").With("theme.accent", "#112233").With("theme.grid", "pas une couleur")));
        t.Id.Should().Be("bleu");
        t.Accent.Should().Be(0xFF112233u);
        t.Grid.Should().Be(DrawingThemes.Find("bleu")!.Grid, "une couleur illisible garde celle de la palette");
        DrawingThemes.Of(P(ValueMap.Empty.With(DrawingThemes.PresetKey, "inconnue"))).Should().Be(DrawingThemes.Classic);
    }

    [Fact]
    public void Presets_are_distinct_and_every_key_is_readable()
    {
        DrawingThemes.Presets.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        DrawingThemes.Presets.Select(p => p.Accent).Should().OnlyHaveUniqueItems();
        DrawingThemes.Presets.Count.Should().BeGreaterThanOrEqualTo(10);
        foreach (var (key, _) in DrawingThemes.ColorKeys) DrawingThemes.Get(DrawingThemes.Green, key);
        FluentActions.Invoking(() => DrawingThemes.Get(DrawingThemes.Green, "theme.x")).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Modern_is_a_builtin_and_a_copy_is_valid()
    {
        TitleBlocks.Fallback.Should().Be(TitleBlocks.Standard, "un projet existant sans choix garde son cartouche");
        TitleBlocks.BuiltIns.Should().Contain(TitleBlocks.Modern);
        TitleBlocks.IsBuiltInId("MODERN").Should().BeTrue();
        TitleBlocks.Validate(TitleBlocks.Modern).Should().ContainSingle(e => e.Contains("réservé"));
        TitleBlocks.Validate(TitleBlocks.Modern with { Id = "ma-societe" }).Should().BeEmpty();
        (TitleBlocks.Modern.Width, TitleBlocks.Modern.Height).Should().Be((180, 28), "même emprise que le cartouche standard (zone interdite au dessin)");
    }

    [Fact]
    public void Codec_round_trips_fills_and_cell_colors()
    {
        var t = TitleBlocks.Modern with { Id = "copie" };
        var back = TitleBlocks.TryDecode(TitleBlocks.Encode(t));
        back.IsOk.Should().BeTrue();
        back.Value.Should().Be(t);
        back.Value!.Fills.Should().ContainSingle(f => f.Color == TitleBlockColors.Accent);
    }

    [Fact]
    public void Unknown_fill_or_cell_color_is_refused()
    {
        var t = TitleBlocks.Modern with { Id = "x", Fills = ValueList.Of(new TitleBlockFill(new Rect2(0, 0, 5, 5), "fuchsia")) };
        TitleBlocks.Validate(t).Should().Contain(e => e.Contains("aplat 1"));
        var c = TitleBlocks.Modern with { Id = "y", Cells = ValueList.Of(TitleBlocks.Modern.Cells[0] with { Color = "fuchsia" }) };
        TitleBlocks.Validate(c).Should().Contain(e => e.Contains("couleur inconnue"));
        var o = TitleBlocks.Modern with { Id = "z", Fills = ValueList.Of(new TitleBlockFill(new Rect2(170, 20, 20, 20), "accent")) };
        TitleBlocks.Validate(o).Should().Contain(e => e.Contains("hors du gabarit"));
    }

    [Fact]
    public void Draw_uses_theme_colors_for_fill_number_and_grid()
    {
        var info = P(ValueMap.Empty.With(DrawingThemes.PresetKey, "violet"));
        var th = DrawingThemes.Of(info);
        var f = F();
        var items = TitleBlocks.Draw(TitleBlocks.Modern, TitleBlocks.Fields(info, f, 13), 420, 297, theme: th);
        items[0].Should().BeOfType<DrawPolyline>().Which.Filled.Should().BeTrue();
        items[0].Color.Should().Be(th.Accent);
        items.OfType<DrawText>().Single(t => t.Height == 10).Color.Should().Be(th.Accent, "numéro de folio en couleur d'accent");
        items.OfType<DrawText>().Should().Contain(t => t.Text == "/ 13");
        items.OfType<DrawLine>().Should().OnlyContain(l => l.Color == th.Grid);
    }

    [Fact]
    public void Classic_theme_keeps_the_original_semantic_colors()
    {
        var f = F();
        var items = TitleBlocks.Draw(TitleBlocks.Standard, TitleBlocks.Fields(P(), f, 1), 420, 297);
        items.Where(i => i is DrawLine or DrawPolyline).Should().OnlyContain(i => i.Color == DrawPlacement.InkColor);
        items.OfType<DrawText>().Should().OnlyContain(t => t.Color == DrawPlacement.InkColor || t.Color == DrawPlacement.MutedColor);
    }

    [Fact]
    public void Frame_takes_theme_colors_and_optional_band()
    {
        var f = F();
        var info = P(ValueMap.Empty.With("theme.frame", "#334455").With("theme.frameBand", "#EEF0F2").With(FolioFrameStyles.SettingKey, "Columns"));
        var items = DrawPlacement.Frame(f, info);
        items[0].Should().BeOfType<DrawPolyline>().Which.Filled.Should().BeTrue();
        items[0].Color.Should().Be(0xFFEEF0F2u);
        items.Where(i => i is DrawLine || (i is DrawPolyline p && !p.Filled)).Should().OnlyContain(i => i.Color == 0xFF334455u);
        DrawPlacement.Frame(f, P()).OfType<DrawPolyline>().Should().NotContain(p => p.Filled, "pas de bande par défaut");
    }
}
