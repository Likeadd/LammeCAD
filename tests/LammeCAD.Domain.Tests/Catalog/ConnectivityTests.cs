using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using Xunit;
using static LammeCAD.Domain.Tests.Reports.P6Kit;

namespace LammeCAD.Domain.Tests.Connectivity;

/// <summary>Connectivité V6 : repères de bornes portés par les canaux d'article, contrôlés sur les broches des symboles liés.</summary>
public class ConnectivityTests
{
    private static Article Ct(params ArticleChannel[] channels) => new() { Reference = "CT-09", Channels = channels.ToValueList() };

    [Fact]
    public void Pins_apply_once_or_per_slot_and_are_ignored_when_inconsistent()
    {
        var once = new ArticleChannel("coil", Coil, Pins: ValueList.Of("A1", "A2"));
        once.PinsFor(0, 2).Should().Equal("A1", "A2");
        once.PinsFor(0, 3).Should().BeNull();
        var two = new ArticleChannel("aux", No, Count: 2, Pins: ValueList.Of("13", "14", "23", "24"));
        two.PinsFor(1, 2).Should().Equal("23", "24");
        two.PinsFor(2, 2).Should().BeNull();
        new ArticleChannel("x", No).PinsFor(0, 2).Should().BeNull("non contrôlé");
    }

    [Fact]
    public void Catalog_validation_bounds_pin_labels_and_allows_one_master()
    {
        ArticleValidator.Error(Ct(new ArticleChannel("coil", Coil, Pins: ValueList.Of("A1", "A2"), Master: true))).Should().BeNull();
        ArticleValidator.Error(Ct(new ArticleChannel("coil", Coil, Pins: ValueList.Of("A1", " ")))).Should().NotBeNull();
        ArticleValidator.Error(Ct(new ArticleChannel("coil", Coil, Pins: ValueList.Of(new string('x', 17))))).Should().NotBeNull();
        ArticleValidator.Error(Ct(new ArticleChannel("a", Coil, Master: true), new ArticleChannel("b", No, Master: true))).Should().NotBeNull();
    }

    [Fact]
    public void Linker_reports_symbols_whose_pin_labels_differ_from_the_channel()
    {
        var f = F(1);
        var k = new Component { Id = EntityId.New(), Tag = "K1", ArticleRef = "CT-09" };
        var coil = S(f, Coil, 10, 10, component: k.Id);
        var no1 = S(f, No, 90, 10, component: k.Id);
        var no2 = S(f, No, 130, 10, component: k.Id);
        var cat = new InMemoryArticleCatalog(new[]
        {
            Ct(new ArticleChannel("coil", Coil, Pins: ValueList.Of("A1", "A2"), Master: true),
               new ArticleChannel("aux", No, Count: 2, Pins: ValueList.Of("13", "14", "23", "24"))),
        });
        var r = ChannelLinker.Link(new Entity[] { f, k, coil, no1, no2 }, Lib, cat);
        r.Links.Single(l => l.Symbol == no2.Id).Pins.Should().Equal("23", "24");
        r.Issues.Should().ContainSingle(i => i.Kind == ArticleIssueKind.PinMismatch).Which.Subject.Should().Be(no2.Id, "le deuxième contact porte 13-14 au lieu de 23-24");

        var fixedNo2 = PinLabelOverrides.With(no2, new Dictionary<string, string> { ["13"] = "23", ["14"] = "24" });
        ChannelLinker.Link(new Entity[] { f, k, coil, no1, fixedNo2 }, Lib, cat).Issues.Should().NotContain(i => i.Kind == ArticleIssueKind.PinMismatch);

        var bad = new InMemoryArticleCatalog(new[] { Ct(new ArticleChannel("coil", Coil, Pins: ValueList.Of("A1", "A2", "A3"))) });
        ChannelLinker.Link(new Entity[] { f, k, coil }, Lib, bad).Issues.Should().ContainSingle(i => i.Kind == ArticleIssueKind.PinMismatch)
            .Which.Detail.Should().Contain("2 broche(s)");
    }
}
