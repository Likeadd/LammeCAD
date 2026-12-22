using FluentAssertions;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using Xunit;

namespace LammeCAD.Application.Tests.Help;

public class HelpMarkdownTests
{
    [Fact]
    public void Blocks_and_inline_marks_are_recognised()
    {
        var blocks = HelpMarkdown.Parse("# Titre\r\n\r\nUne **commande** (`folio.add`)\nsur deux lignes, voir [la page](a.md#b).\n\n- un\n  - deux\n3. trois\n\n| A | B |\n|---|:-:|\n| `x|y` | z |\n\n```\n**brut**\n```");

        blocks.Select(b => b.Kind).Should().Equal(HelpBlockKind.Heading, HelpBlockKind.Paragraph, HelpBlockKind.Bullet, HelpBlockKind.Bullet,
            HelpBlockKind.Numbered, HelpBlockKind.Table, HelpBlockKind.Code);
        blocks[0].Level.Should().Be(1);
        blocks[1].Spans.Should().Equal(new HelpSpan("Une "), new HelpSpan("commande", Bold: true), new HelpSpan(" ("), new HelpSpan("folio.add", Code: true),
            new HelpSpan(") sur deux lignes, voir "), new HelpSpan("la page", Link: "a.md#b"), new HelpSpan("."));
        blocks[3].Level.Should().Be(1);
        blocks[4].Number.Should().Be(3);
        blocks[5].Rows.Should().HaveCount(2, "la ligne de séparation n'est pas une ligne du tableau");
        blocks[5].Rows![1][0].Should().Equal(new HelpSpan("x|y", Code: true));
        blocks[6].Spans[0].Text.Should().Be("**brut**");
    }

    [Theory]
    [InlineData("a ** b")]
    [InlineData("une ` seule")]
    [InlineData("[sans cible]")]
    [InlineData("-")]
    [InlineData("#")]
    [InlineData("<b>html</b>")]
    public void Unclosed_marks_stay_plain_text(string text) =>
        HelpMarkdown.Parse(text).Should().ContainSingle().Which.Spans.Should().Equal(new HelpSpan(text));

    [Fact]
    public void Every_installed_page_is_read_without_leaving_marks_in_the_text()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        foreach (var file in Directory.GetFiles(Path.Combine(dir!.FullName, "docs", "user"), "*.md", SearchOption.AllDirectories))
        {
            var blocks = HelpMarkdown.Parse(File.ReadAllText(file));
            blocks[0].Kind.Should().Be(HelpBlockKind.Heading, file);
            blocks.SelectMany(b => b.Spans).Where(s => !s.Code).Should().NotContain(s => s.Text.Contains("**") || s.Text.Contains("]("), file);
        }
    }

    [Fact]
    public void Getting_started_matches_the_tutorial_and_has_its_texts_in_both_languages()
    {
        GettingStarted.Steps.Select(s => s.Key).Should().Equal(Tutorial.Steps.Select(s => "gs.step." + s.Key));
        var keys = GettingStarted.Steps.SelectMany(s => new[] { s.Key, s.Key + ".text", s.Key + ".do" })
            .Concat(GettingStarted.Zones.SelectMany(z => new[] { "gs.zone." + z, "gs.zone." + z + ".text" }))
            .Concat(GettingStarted.Automations.SelectMany(a => new[] { a.Key, a.Key + ".text" }))
            .Concat(GettingStarted.Settings.SelectMany(s => new[] { "gs.settings." + s, "gs.settings." + s + ".text" }));
        foreach (var key in keys)
            foreach (var lang in Text.Languages) Text.Has(key, Text.ForLanguage(lang)).Should().BeTrue($"{key} ({lang})");
    }
}
