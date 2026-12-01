using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Help;
using Xunit;

namespace LammeCAD.Application.Tests.Help;

public class HelpDocGeneratorTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("racine de la solution introuvable");
    }

    private static string Norm(string s) => s.Replace("\r\n", "\n");

    private static string Props() => File.ReadAllText(Path.Combine(Root(), "Directory.Packages.props"));

    [Fact]
    public void E2_licences_md_equals_generator_output_and_no_commercial_license()
    {
        var path = Path.Combine(Root(), "docs", "user", "fr", "licences.md");
        var expected = LicensesDoc.Generate(Props());
        if (Environment.GetEnvironmentVariable("LAMMECAD_REGEN_DOCS") == "1") File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
        Norm(File.ReadAllText(path)).Should().Be(expected);
        LicensesDoc.Known.Values.Should().OnlyContain(k => !k.Commercial);
        expected.Should().Contain("| FluentAssertions | 6.12.2 | Apache-2.0 |");
        expected.Should().Contain("à vérifier avant diffusion commerciale");
    }

    [Fact]
    public void Unknown_package_or_unverified_major_version_fails_explicitly()
    {
        const string unknown = "<Project><ItemGroup><PackageVersion Include=\"Mystere.Lib\" Version=\"1.0.0\" /></ItemGroup></Project>";
        var act = () => LicensesDoc.Generate(unknown);
        act.Should().Throw<InvalidOperationException>().WithMessage("*licence inconnue*Mystere.Lib*");

        const string v8 = "<Project><ItemGroup><PackageVersion Include=\"FluentAssertions\" Version=\"8.0.1\" /></ItemGroup></Project>";
        var act2 = () => LicensesDoc.Generate(v8);
        act2.Should().Throw<InvalidOperationException>().WithMessage("*FluentAssertions*8.0.1*");
    }

    [Fact]
    public void Every_package_of_the_props_has_a_known_license_and_questpdf_is_flagged_conditional()
    {
        LicensesDoc.Known["QuestPDF"].Conditional.Should().BeTrue();
        var act = () => LicensesDoc.Generate(Props());
        act.Should().NotThrow();
    }

    [Fact]
    public void Shortcuts_generator_lists_only_default_shortcuts_sorted_by_menu_with_french_titles()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        r.Register(new CommandDef("draw.rect", "Rectangle", "Insertion", "F-02"), _ => { });
        r.Register(new CommandDef("edit.undo", "Annuler", "Édition", "F-02", "Ctrl+Z"), _ => { });
        r.SetShortcut("file.save", "Ctrl+Alt+S");   // une redéfinition n'altère pas le document généré
        var md = ShortcutsDoc.Generate(r);
        md.Should().Contain("| Enregistrer | `file.save` | `Ctrl+S` |").And.Contain("| Annuler | `edit.undo` | `Ctrl+Z` |");
        md.Should().NotContain("draw.rect").And.NotContain("Ctrl+Alt+S");
        md.IndexOf("## Fichier", StringComparison.Ordinal).Should().BeLessThan(md.IndexOf("## Édition", StringComparison.Ordinal));
        ShortcutsDoc.PlainText(r).Should().Contain("Enregistrer : Ctrl+Alt+S");
    }
}
