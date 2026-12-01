using FluentAssertions;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class LibraryTests
{
    private static string Sym(string key, string name = "Symbole", string category = "Contacts", string standard = "iec", string keywords = "\"x\"") =>
        $@"{{ ""key"": ""{key}"", ""name"": ""{name}"", ""standard"": ""{standard}"", ""category"": ""{category}"", ""functionLetter"": ""K"", ""role"": ""generic"",
              ""keywords"": [{keywords}], ""primitives"": [ {{ ""kind"": ""line"", ""pts"": [[0,-5],[0,5]] }} ] }}";

    private static string File1(params string[] symbols) => $@"{{ ""format"": ""lammecad-symbols/1"", ""symbols"": [ {string.Join(",", symbols)} ] }}";

    private static void Write(string dir, string rel, string content)
    {
        var p = Path.Combine(dir, "symbols", rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
    }

    [Fact]
    public void Build_reads_recursively_skips_underscore_files_but_keeps_reference()
    {
        using var t = new TempDir();
        Write(t.Path, "iec/a.json", File1(Sym("iec.a.one")));
        Write(t.Path, "ansi/deep/b.json", File1(Sym("ansi.b.two", standard: "ansi")));
        Write(t.Path, "iec/_reference.json", File1(Sym("iec.ref.three")));
        Write(t.Path, "iec/_draft.json", "ceci n'est pas du JSON");

        var n = LibraryBuilder.Build(t.Path, t.File("out.vlib"));

        n.Should().Be(3);
        var cat = new SqliteSymbolCatalog(t.File("out.vlib"));
        cat.All.Select(s => s.Key).Should().BeEquivalentTo("iec.a.one", "ansi.b.two", "iec.ref.three");
        cat.Find("iec.a.one").Should().NotBeNull();
        cat.Find("absent.x").Should().BeNull();
    }

    [Fact]
    public void Duplicate_key_across_files_is_refused_and_names_both_files()
    {
        using var t = new TempDir();
        Write(t.Path, "iec/a.json", File1(Sym("iec.dup.x")));
        Write(t.Path, "jic/b.json", File1(Sym("iec.dup.x")));

        var act = () => LibraryBuilder.Build(t.Path, t.File("out.vlib"));

        var ex = act.Should().Throw<LibraryValidationException>().Which;
        ex.Errors.Should().ContainSingle(e => e.Contains("iec.dup.x") && e.Contains("a.json") && e.Contains("b.json"));
        File.Exists(t.File("out.vlib")).Should().BeFalse();
    }

    [Fact]
    public void Duplicate_key_within_a_file_is_refused()
    {
        using var t = new TempDir();
        Write(t.Path, "iec/a.json", File1(Sym("iec.dup.x"), Sym("iec.dup.x")));
        var act = () => LibraryBuilder.Build(t.Path, t.File("out.vlib"));
        act.Should().Throw<LibraryValidationException>();
    }

    [Fact]
    public void Invalid_symbol_and_bad_json_are_reported()
    {
        using var t = new TempDir();
        Write(t.Path, "iec/a.json", File1(Sym("Mauvaise Cle")));
        Write(t.Path, "iec/b.json", "{ pas du json");
        var act = () => LibraryBuilder.Build(t.Path, t.File("out.vlib"));
        act.Should().Throw<LibraryValidationException>().Which.Errors.Should().HaveCountGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void Search_by_text_category_and_standard()
    {
        using var t = new TempDir();
        Write(t.Path, "a.json", File1(
            Sym("iec.contact.no", "Contact à fermeture", "Contacts", "iec", "\"fermeture\""),
            Sym("iec.coil.k", "Bobine", "Bobines", "iec", "\"relais\""),
            Sym("ansi.contact.no", "NO contact", "Contacts", "ansi", "\"normally open\"")));
        LibraryBuilder.Build(t.Path, t.File("out.vlib"));
        var cat = new SqliteSymbolCatalog(t.File("out.vlib"));

        cat.Search("fermeture").Select(s => s.Key).Should().Equal("iec.contact.no");
        cat.Search("FERMETURE").Should().HaveCount(1);
        cat.Search("contact a fermeture").Should().HaveCount(1, "insensible aux accents");
        cat.Search("relais").Select(s => s.Key).Should().Equal("iec.coil.k");
        cat.Search(category: "contacts").Should().HaveCount(2);
        cat.Search(standard: SymbolStandard.Ansi).Select(s => s.Key).Should().Equal("ansi.contact.no");
        cat.Search("contact", "Contacts", SymbolStandard.Iec).Should().HaveCount(1);
        cat.Search("zzz").Should().BeEmpty();
        cat.Categories.Should().BeEquivalentTo("Bobines", "Contacts");
    }

    [Fact]
    public void Written_library_round_trips_definitions()
    {
        using var t = new TempDir();
        Write(t.Path, "a.json", File1(Sym("iec.a.one")));
        var src = SymbolLibraryStore.ImportJsonFiles(Directory.GetFiles(Path.Combine(t.Path, "symbols")));
        SymbolLibraryStore.Write(t.File("o.vlib"), src);
        SymbolLibraryStore.ReadAll(t.File("o.vlib")).Should().Equal(src);
    }

    [Fact]
    public void Corrupted_library_throws()
    {
        using var t = new TempDir();
        File.WriteAllText(t.File("x.vlib"), new string('x', 4000));
        var act = () => new SqliteSymbolCatalog(t.File("x.vlib"));
        act.Should().Throw<Infrastructure.Persistence.ProjectCorruptedException>();
    }

    private static string? FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName;
    }

    [Fact]
    public void Repository_symbols_build_into_a_searchable_library()
    {
        var root = FindRepoRoot();
        root.Should().NotBeNull("LammeCAD.slnx doit être trouvé en remontant depuis le dossier de sortie");
        var assets = Path.Combine(root!, "assets");
        using var t = new TempDir();
        var vlib = t.File("repo.vlib");

        // D'autres agents écrivent encore dans assets/ : on réessaie une fois si un fichier est incomplet.
        int count;
        try { count = LibraryBuilder.Build(assets, vlib); }
        catch (LibraryValidationException) { Thread.Sleep(3000); count = LibraryBuilder.Build(assets, vlib); }

        count.Should().BeGreaterThanOrEqualTo(200);
        var cat = new SqliteSymbolCatalog(vlib);
        cat.Count.Should().Be(count);
        SymbolValidator.ValidateLibrary(cat.All).Should().BeEmpty();
        cat.Find("iec.contact.no").Should().NotBeNull("_reference.json est inclus");

        cat.Search("contact").Should().NotBeEmpty();
        cat.Search(standard: SymbolStandard.Iec).Should().NotBeEmpty();
        var category = cat.Categories.First();
        cat.Search(category: category).Should().NotBeEmpty().And.OnlyContain(s => s.Category == category);
        cat.Search("contact", standard: SymbolStandard.Iec).Should().OnlyContain(s => s.Standard == SymbolStandard.Iec);
    }
}
