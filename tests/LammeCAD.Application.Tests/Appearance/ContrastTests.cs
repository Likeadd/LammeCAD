using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

public class ContrastTests
{
    [Fact]
    public void Black_on_white_is_21_and_ratio_is_symmetric()
    {
        var b = new RgbColor(0, 0, 0); var w = new RgbColor(255, 255, 255);
        Contrast.Ratio(b, w).Should().BeApproximately(21.0, 1e-9);
        Contrast.Ratio(w, b).Should().Be(Contrast.Ratio(b, w));
        Contrast.Ratio(b, b).Should().Be(1.0);
    }

    [Fact]
    public void BestTextOn_reaches_4_5_for_10000_random_backgrounds()
    {
        var rnd = new Random(1616);
        for (int i = 0; i < 10_000; i++)
        {
            var bg = new RgbColor((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256));
            var t = Contrast.BestTextOn(bg);
            t.Should().BeOneOf(new RgbColor(0, 0, 0), new RgbColor(255, 255, 255));
            Contrast.Ratio(t, bg).Should().BeGreaterOrEqualTo(4.5, bg.ToString());
        }
    }

    // A5 / C1 : palettes integrees du folio.
    [Fact]
    public void A5_every_builtin_folio_palette_is_readable()
    {
        FolioPresets.All.Should().HaveCount(5);
        foreach (var (id, p) in FolioPresets.All.Select(x => (x.Id, x.Palette)))
        {
            Contrast.Ratio(p.Ink, p.Paper).Should().BeGreaterOrEqualTo(4.5, id + " encre");
            Contrast.Ratio(p.Wire, p.Paper).Should().BeGreaterOrEqualTo(3, id + " fil");
            Contrast.Ratio(p.Pin, p.Paper).Should().BeGreaterOrEqualTo(3, id + " broche");
            Contrast.Ratio(p.Grid, p.Paper).Should().BeGreaterOrEqualTo(3, id + " grille");
            Contrast.Ratio(p.Accent, p.Paper).Should().BeGreaterOrEqualTo(3, id + " accent");
            FolioContrast.Evaluate(p).Refusals.Should().BeEmpty(id);
            FolioContrast.Evaluate(p).Warnings.Should().BeEmpty(id);
        }
    }

    [Fact]
    public void A5_every_interface_palette_is_readable()
    {
        foreach (var m in new[] { ThemeMode.Light, ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.Monochrome })
        {
            var p = InterfacePalettes.For(m);
            Contrast.Ratio(p.Text, p.Surface).Should().BeGreaterOrEqualTo(4.5, m + " texte/surface");
            Contrast.Ratio(p.Text, p.Window).Should().BeGreaterOrEqualTo(4.5, m + " texte/fenetre");
            Contrast.Ratio(p.HighlightText, p.Highlight).Should().BeGreaterOrEqualTo(4.5, m + " selection");
            Contrast.Ratio(p.Text, p.SurfaceAlt).Should().BeGreaterOrEqualTo(4.5, m + " texte/alterne");
            Contrast.Ratio(p.TextMuted, p.Window).Should().BeGreaterOrEqualTo(4.5, m + " discret/fenetre");
            Contrast.Ratio(p.TextMuted, p.Surface).Should().BeGreaterOrEqualTo(4.5, m + " discret/surface");
            Contrast.Ratio(p.TextMuted, p.SurfaceAlt).Should().BeGreaterOrEqualTo(4.5, m + " discret/alterne");
        }
    }

    [Fact]
    public void Custom_colors_below_1_5_are_refused_and_between_1_5_and_threshold_warn()
    {
        var p = FolioPresets.Light;
        var invisibleInk = p with { Ink = p.Paper };
        FolioContrast.Evaluate(invisibleInk).Refusals.Should().Contain(i => i.Pair == "ink/paper");
        var invisibleWire = p with { Wire = new RgbColor(0xFA, 0xFA, 0xFA) };
        FolioContrast.Evaluate(invisibleWire).Refusals.Should().Contain(i => i.Pair == "wire/paper");
        var weak = p with { Wire = new RgbColor(0xB0, 0xB0, 0xB0) };   // ~2,2:1
        var r = FolioContrast.Evaluate(weak);
        r.Refusals.Should().BeEmpty();
        r.Warnings.Should().Contain(i => i.Pair == "wire/paper" && i.Ratio >= 1.5 && i.Ratio < 3 && i.Minimum == 3);
    }
}
