using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Fiche article : encombrement L × H × P (mm) saisi pour l'implantation d'armoire.</summary>
public class ArticleSizeDraftTests
{
    private static readonly Article Base = new() { Reference = "GV2ME10", Manufacturer = "M", Designation = "Disjoncteur moteur" };

    [Fact]
    public void The_footprint_round_trips_and_empty_fields_mean_no_size()
    {
        var d = ArticleDraft.From(Base);
        d.Apply(Base).Size.Should().BeNull();

        d.SizeWidth = "45"; d.SizeHeight = "89"; d.SizeDepth = "97,5";
        var a = d.Apply(Base);
        a.Size.Should().Be(new Dimensions(45, 89, 97.5));

        ArticleDraft.From(a).Apply(a).Size.Should().Be(a.Size, "la fiche rouverte relit l'encombrement à l'identique");
    }

    [Theory]
    [InlineData("45", "", "")]
    [InlineData("45", "0", "90")]
    [InlineData("-1", "80", "90")]
    public void A_partial_or_non_positive_footprint_is_refused(string w, string h, string p)
    {
        var d = ArticleDraft.From(Base);
        d.SizeWidth = w; d.SizeHeight = h; d.SizeDepth = p;
        d.Invoking(x => x.Apply(Base)).Should().Throw<ArgumentException>();
    }
}
