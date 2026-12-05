using FluentAssertions;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Grille et options exprimées en pixels logiques : même aspect à 100 % et sur un écran haute densité.</summary>
public class DeviceScaleTests
{
    [Theory]
    [InlineData(5, 3.0, 1.0, 5)]     // 15 px ≥ 10 px : pas du folio
    [InlineData(5, 1.0, 1.0, 10)]    // 5 px < 10 px : doublé
    [InlineData(5, 2.0, 1.5, 10)]    // 10 px < 15 px (10 px logiques à 150 %) : doublé
    public void Grid_step_keeps_at_least_ten_logical_pixels(double spacing, double zoom, double scale, double expectedMin)
    {
        double step = SceneRenderer.GridStep(spacing, zoom, scale);
        (step * zoom).Should().BeGreaterThanOrEqualTo(SceneRenderer.MinGridPixels * scale);
        step.Should().BeGreaterThanOrEqualTo(expectedMin);
        (step / 2 * zoom < SceneRenderer.MinGridPixels * scale || step == spacing).Should().BeTrue("le pas est le plus petit multiple suffisant");
    }

    [Fact]
    public void Same_logical_view_gives_the_same_grid_at_100_and_200_percent()
    {
        // un écran à 200 % double à la fois le zoom (px par mm) et l'échelle : le pas de grille en mm est identique
        SceneRenderer.GridStep(5, 1.2, 1).Should().Be(SceneRenderer.GridStep(5, 2.4, 2));
    }

    [Theory]
    [InlineData(0.5, 1)]
    [InlineData(double.NaN, 1)]
    [InlineData(10, 4)]
    [InlineData(1.75, 1.75)]
    public void Device_scale_is_clamped(double value, double expected) =>
        new RenderOptions { DeviceScale = value }.DeviceScale.Should().Be(expected);
}
