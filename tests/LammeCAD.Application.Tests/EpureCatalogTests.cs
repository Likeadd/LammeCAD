using FluentAssertions;
using LammeCAD.Application.Navigation;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Spec 19 : rail, dock d'outils et placement de la mini-barre (logique pure, sans interface).</summary>
public class EpureCatalogTests
{
    [Fact]
    public void Rail_spaces_are_unique_have_keys_and_only_known_lists()
    {
        RailCatalog.Spaces.Select(s => s.Id).Should().OnlyHaveUniqueItems();
        RailCatalog.Spaces.Should().HaveCount(9);
        var lists = new[] { RailLists.Folios, RailLists.Library, RailLists.Terminals, RailLists.Cables, RailLists.Plcs, RailLists.Diagnostics, RailLists.Macros };
        foreach (var s in RailCatalog.Spaces)
        {
            s.LabelKey.Should().Be("chrome.space." + s.Id);
            s.TitleKey.Should().Be("chrome.space." + s.Id + ".title");
            if (s.List != null) lists.Should().Contain(s.List);
            s.TileCommands.Should().OnlyHaveUniqueItems();
        }
        RailCatalog.Find("symbols")!.TileCommands.Should().Equal("symbol.editor.new", "symbol.bases", "symbol.user.import");
        RailCatalog.Find("check")!.List.Should().Be(RailLists.Diagnostics);
        RailCatalog.Find("inconnu").Should().BeNull();
        RailCatalog.Find(null).Should().BeNull();
    }

    [Fact]
    public void Dock_defaults_are_the_base_tools_without_a_cross_reference_command()
    {
        DockCatalog.Defaults.Should().Equal("draw.select", "symbol.insert", "draw.wire", "cable.new", "draw.text", "tag.auto");
        DockCatalog.Defaults.Count.Should().BeLessThanOrEqualTo(DockCatalog.MaxTools);
    }

    [Fact]
    public void Dock_sanitize_drops_unknown_and_duplicate_ids_and_falls_back_to_defaults()
    {
        bool Exists(string id) => id != "disparu";
        DockCatalog.Sanitize(null, Exists).Should().Equal(DockCatalog.Defaults);
        DockCatalog.Sanitize(new[] { "draw.line", "disparu", "draw.line", "", "draw.rect" }, Exists).Should().Equal("draw.line", "draw.rect");
        DockCatalog.Sanitize(new[] { "disparu" }, Exists).Should().Equal(DockCatalog.Defaults, "aucune commande valide : valeurs par défaut");
        DockCatalog.Sanitize(Array.Empty<string>(), Exists).Should().BeEmpty("un dock vidé volontairement reste vide");
        DockCatalog.Sanitize(Enumerable.Range(0, 40).Select(i => "c" + i), Exists).Should().HaveCount(DockCatalog.MaxTools);
        DockCatalog.Sanitize(null, id => id != "tag.auto").Should().NotContain("tag.auto");
    }

    [Theory]
    [InlineData("select", "draw.select")]
    [InlineData("insert.symbol", "symbol.insert")]
    [InlineData("draw.wire", "draw.wire")]
    [InlineData("layout.place", "layout.component.place")]
    public void Active_tool_maps_to_its_command(string tool, string command) => DockCatalog.CommandOfTool(tool).Should().Be(command);

    [Fact]
    public void Active_tool_of_nothing_is_nothing() => DockCatalog.CommandOfTool(null).Should().BeNull();

    [Fact]
    public void Mini_bar_sits_centered_above_the_selection_with_a_gap()
    {
        var (x, y) = FloatingPlacement.AboveSelection(300, 300, 100, 40, 200, 32, 1000, 700);
        x.Should().Be(250);
        y.Should().Be(300 - 32 - 8);
    }

    [Fact]
    public void Mini_bar_goes_below_when_there_is_no_room_above_and_stays_inside_the_view()
    {
        var below = FloatingPlacement.AboveSelection(300, 20, 100, 40, 200, 32, 1000, 700);
        below.Y.Should().Be(20 + 40 + 8);
        var left = FloatingPlacement.AboveSelection(0, 300, 10, 10, 200, 32, 1000, 700);
        left.X.Should().Be(8, "recalée dans le canevas");
        var right = FloatingPlacement.AboveSelection(990, 300, 10, 10, 200, 32, 1000, 700);
        right.X.Should().Be(1000 - 200 - 8);
        var huge = FloatingPlacement.AboveSelection(0, 0, 1000, 700, 200, 32, 1000, 700);
        huge.Y.Should().BeInRange(8, 700 - 32 - 8, "une sélection qui couvre tout laisse la barre dans la vue");
        var narrow = FloatingPlacement.AboveSelection(50, 300, 10, 10, 400, 32, 300, 700);
        narrow.X.Should().Be(8, "vue plus étroite que la barre : bord gauche");
    }

    [Fact]
    public void Clamp_is_bounded_and_low_bound_wins_on_an_inverted_range()
    {
        FloatingPlacement.Clamp(5, 1, 3).Should().Be(3);
        FloatingPlacement.Clamp(-3, 0, 10).Should().Be(0);
        FloatingPlacement.Clamp(4, 0, 10).Should().Be(4);
        FloatingPlacement.Clamp(4, 8, 2).Should().Be(8);
    }
}
