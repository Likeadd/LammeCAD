using System.Text;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Exchange;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Settings;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Settings;

/// <summary>P16/L6-c : magasin de thèmes (nom de fichier dérivé, écriture atomique, limite, intégrés en lecture seule, import non fiable).</summary>
public sealed class ThemeStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lammecad-themes-" + Guid.NewGuid().ToString("N"));
    private string Dir => Path.Combine(_root, "themes");
    private ThemeStore Store(IAtomicFileWriter? w = null) => new(Dir, w);

    public ThemeStoreTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch (IOException) { } }

    private static ThemeFile T(string name, ThemeMode mode = ThemeMode.Dark) =>
        new(name, new InterfaceAppearance(mode, new RgbColor(0x2D, 0x7F, 0xF9)), new FolioAppearance(FolioSource.Preset, "dark"));

    private static ThemeStoreException Refusal(Action a) => a.Should().Throw<ThemeStoreException>().Which;

    private string[] Files() => Directory.Exists(Dir) ? Directory.GetFiles(Dir).Select(f => Path.GetFileName(f)!).OrderBy(x => x, StringComparer.Ordinal).ToArray() : Array.Empty<string>();

    private sealed class FailingWriter : IAtomicFileWriter
    {
        private readonly AtomicFileWriter _inner = new();
        public bool Exists(string path) => _inner.Exists(path);
        public void Write(string path, Action<Stream> write, bool overwrite) =>
            _inner.Write(path, s => { s.WriteByte((byte)'{'); s.Flush(); throw new IOException("disque plein simulé"); }, overwrite);
    }

    [Fact]
    public void A_dropped_file_named_like_a_builtin_is_not_listed_and_comparisons_ignore_the_culture()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllBytes(Path.Combine(Dir, "sombre-copie.vctheme"), ThemeFileCodec.Serialize(T("Sombre")));
        File.WriteAllBytes(Path.Combine(Dir, "ok.vctheme"), ThemeFileCodec.Serialize(T("Insigne")));
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            var store = Store();
            store.List().Select(t => t.Name).Should().Equal("Insigne");
            store.Find("INSIGNE").Should().NotBeNull("l'égalité ne dépend pas de la culture (i turc)");
            store.Find("insigne").Should().NotBeNull();
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    // ---------- nom de fichier dérivé ----------

    [Theory]
    [InlineData("Atelier", "atelier")] [InlineData("Thème d'été (2)", "theme-d-ete-2")] [InlineData("  A  B ", "a-b")] [InlineData("日本語", "")]
    [InlineData("Bureau   d'études", "bureau-d-etudes")]
    public void Slug_is_ascii_lowercase_with_single_dashes(string name, string slug) => ThemeStore.Slug(name).Should().Be(slug);

    [Fact]
    public void Slug_is_bounded()
    {
        ThemeStore.Slug(new string('a', 64)).Length.Should().BeLessThanOrEqualTo(48);
    }

    [Fact]
    public void File_name_is_derived_from_the_name_never_the_given_text_and_is_canonical()
    {
        var s = Store();
        var saved = s.Save(T("Thème d'été"));
        saved.Name.Should().Be("Thème d'été");
        Files().Should().Equal("theme-d-ete.vctheme");
        File.ReadAllBytes(Path.Combine(Dir, "theme-d-ete.vctheme")).Should().Equal(ThemeFileCodec.Serialize(saved));
    }

    [Fact]
    public void Names_with_path_segments_or_reserved_windows_names_are_refused_and_nothing_is_written_anywhere()
    {
        var s = Store();
        foreach (var bad in new[] { "../evil", "..\\evil", "a/b", "C:evil", "CON", "nul", "com1", "LPT3", "", " x", "x ", "a\u0000b", "a*b", new string('n', 65) })
            Refusal(() => s.Save(T(bad))).Rule.Should().Be("name", bad);
        Files().Should().BeEmpty();
        Directory.GetFileSystemEntries(_root).Select(Path.GetFileName).Should().BeSubsetOf(new[] { "themes" }, "rien hors du dossier des thèmes");
    }

    [Fact]
    public void Two_names_with_the_same_slug_get_distinct_files_and_keep_their_own_names()
    {
        var s = Store();
        s.Save(T("A b")); s.Save(T("A-b"));
        Files().Should().Equal("a-b-2.vctheme", "a-b.vctheme");
        s.List().Select(t => t.Name).Should().BeEquivalentTo("A b", "A-b");
    }

    [Fact]
    public void An_empty_slug_falls_back_to_a_fixed_stem()
    {
        var s = Store();
        s.Save(T("日本語")); s.Save(T("中文"));
        Files().Should().Equal("theme-2.vctheme", "theme.vctheme");
    }

    // ---------- conflit de nom, intégrés ----------

    [Fact]
    public void Name_conflicts_get_a_numbered_suffix_case_insensitively()
    {
        var s = Store();
        s.Save(T("Atelier")).Name.Should().Be("Atelier");
        s.Save(T("atelier")).Name.Should().Be("atelier (2)");
        s.Save(T("ATELIER")).Name.Should().Be("ATELIER (3)");
        s.List().Should().HaveCount(3);
    }

    [Fact]
    public void A_name_equal_to_a_builtin_theme_is_suffixed_and_the_suffix_keeps_the_name_within_64_chars()
    {
        var s = Store();
        s.Save(T("Clair")).Name.Should().Be("Clair (2)");
        s.Save(T("système")).Name.Should().Be("système (2)");
        var longName = new string('x', 64);
        s.Save(T(longName)); var second = s.Save(T(longName));
        second.Name.Length.Should().BeLessThanOrEqualTo(64);
        second.Name.Should().EndWith(" (2)");
        ThemeFileCodec.ValidateName(second.Name).Should().BeNull();
    }

    [Fact]
    public void Builtin_themes_are_five_read_only_and_cannot_be_deleted()
    {
        var s = Store();
        s.BuiltIn.Select(t => t.Name).Should().Equal("Clair", "Sombre", "Noir et blanc", "Contraste élevé", "Système");
        s.BuiltIn.Select(t => t.Interface.Mode).Should().Equal(ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast, ThemeMode.System);
        s.BuiltIn.All(t => t.Folio == new FolioAppearance()).Should().BeTrue();
        Refusal(() => s.Delete("Clair")).Rule.Should().Be("builtin");
        Refusal(() => s.Delete("sombre")).Rule.Should().Be("builtin");
        s.Find("sombre")!.Interface.Mode.Should().Be(ThemeMode.Dark);
        s.List().Should().BeEmpty("la liste ne contient que les thèmes enregistrés");
        Files().Should().BeEmpty();
    }

    // ---------- limite, suppression, liste ----------

    [Fact]
    public void The_201st_theme_is_refused_and_the_folder_is_untouched()
    {
        var s = Store();
        for (int i = 0; i < ThemeStore.MaxThemes; i++) s.Save(T("T" + i));
        Files().Should().HaveCount(200);
        var before = Files();
        Refusal(() => s.Save(T("Un de trop"))).Rule.Should().Be("limit");
        Files().Should().Equal(before);
        s.Delete("T7").Should().BeTrue();
        s.Save(T("Un de trop")).Name.Should().Be("Un de trop");
    }

    [Fact]
    public void Delete_removes_the_file_of_that_name_only_and_reports_unknown_names()
    {
        var s = Store();
        s.Save(T("A")); s.Save(T("B"));
        s.Delete("a").Should().BeTrue();
        Files().Should().Equal("b.vctheme");
        s.Delete("A").Should().BeFalse();
        s.Delete("../b").Should().BeFalse();
        Files().Should().Equal("b.vctheme");
    }

    [Fact]
    public void List_is_sorted_and_ignores_foreign_corrupt_and_oversized_files()
    {
        var s = Store();
        s.Save(T("Zèbre")); s.Save(T("Alpha"));
        File.WriteAllText(Path.Combine(Dir, "corrompu.vctheme"), "{ nope");
        File.WriteAllBytes(Path.Combine(Dir, "gros.vctheme"), new byte[ThemeFileCodec.MaxBytes + 10]);
        File.WriteAllText(Path.Combine(Dir, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(Dir, "x.vctheme.tmp"), "x");
        s.List().Select(t => t.Name).Should().Equal("Alpha", "Zèbre");
    }

    [Fact]
    public void Missing_directory_gives_an_empty_list_and_is_created_on_first_save()
    {
        var s = Store();
        s.List().Should().BeEmpty();
        Directory.Exists(Dir).Should().BeFalse();
        s.Save(T("A"));
        Directory.Exists(Dir).Should().BeTrue();
    }

    // ---------- atomicité ----------

    [Fact]
    public void An_interrupted_save_leaves_no_file_and_no_temporary_file()
    {
        var s = Store();
        s.Save(T("Ancien"));
        var before = Files();
        var failing = Store(new FailingWriter());
        Refusal(() => failing.Save(T("Nouveau"))).Rule.Should().Be("io");
        Files().Should().Equal(before);
        s.List().Select(t => t.Name).Should().Equal("Ancien");
    }

    [Fact]
    public void An_interrupted_export_leaves_the_previous_file_intact_without_temporary_files()
    {
        var target = Path.Combine(_root, "out.vctheme");
        var s = Store();
        s.Export(T("V1"), target);
        var original = File.ReadAllBytes(target);
        Refusal(() => Store(new FailingWriter()).Export(T("V2"), target)).Rule.Should().Be("io");
        File.ReadAllBytes(target).Should().Equal(original);
        Directory.GetFiles(_root).Select(Path.GetFileName).Should().Equal("out.vctheme");
    }

    // ---------- export / import ----------

    [Fact]
    public void Export_is_the_canonical_rewrite_stable_byte_for_byte_and_replaces_an_existing_file()
    {
        var s = Store();
        var t = T("Atelier");
        var target = Path.Combine(_root, "export.vctheme");
        s.Export(t, target);
        var first = File.ReadAllBytes(target);
        first.Should().Equal(ThemeFileCodec.Serialize(t));
        Encoding.UTF8.GetString(first).Should().StartWith("{\n  \"format\": \"lammecad-theme/1\"");
        s.Export(t, target);
        File.ReadAllBytes(target).Should().Equal(first);
        s.Export(T("Autre"), target);
        ThemeFileCodec.TryParse(File.ReadAllBytes(target)).Theme!.Name.Should().Be("Autre");
    }

    [Fact]
    public void Import_stores_a_normalised_copy_never_the_source_file_as_is()
    {
        var src = Path.Combine(_root, "weird.vctheme");
        File.WriteAllText(src, "  {\"name\"  :\"Importé\",\n\t\"format\":\"lammecad-theme/1\" ,\"interface\":{\"mode\":\"Dark\",\"scale\":1.0}}  ");
        var s = Store();
        var t = s.Import(src);
        t.Name.Should().Be("Importé");
        Files().Should().Equal("importe.vctheme");
        var stored = File.ReadAllBytes(Path.Combine(Dir, "importe.vctheme"));
        stored.Should().Equal(ThemeFileCodec.Serialize(t));
        stored.Should().NotEqual(File.ReadAllBytes(src));
    }

    [Fact]
    public void Import_of_an_existing_name_adds_a_suffix_and_a_second_import_adds_another()
    {
        var src = Path.Combine(_root, "a.vctheme");
        File.WriteAllBytes(src, ThemeFileCodec.Serialize(T("Atelier")));
        var s = Store();
        s.Import(src).Name.Should().Be("Atelier");
        s.Import(src).Name.Should().Be("Atelier (2)");
        s.Import(src).Name.Should().Be("Atelier (3)");
    }

    [Theory]
    [InlineData("not json", "syntax")]
    [InlineData("{\"format\":\"lammecad-theme/2\",\"name\":\"A\"}", "newer")]
    [InlineData("{\"format\":\"lammecad-theme/1\",\"name\":\"../x\"}", "name")]
    [InlineData("{\"format\":\"lammecad-theme/1\",\"name\":\"A\",\"name\":\"B\"}", "duplicate")]
    [InlineData("{\"format\":\"lammecad-theme/1\",\"name\":\"A\",\"interface\":{\"accent\":\"url(x)\"}}", "color")]
    public void An_invalid_import_is_refused_with_its_rule_and_the_folder_is_not_modified(string content, string rule)
    {
        var s = Store();
        s.Save(T("Existant"));
        var before = Files();
        var src = Path.Combine(_root, "bad.vctheme");
        File.WriteAllText(src, content);
        Refusal(() => s.Import(src)).Rule.Should().Be(rule);
        Files().Should().Equal(before);
    }

    [Fact]
    public void Import_checks_the_size_before_reading_and_a_missing_file_is_an_io_refusal()
    {
        var s = Store();
        var big = Path.Combine(_root, "big.vctheme");
        File.WriteAllBytes(big, new byte[ThemeFileCodec.MaxBytes + 1]);
        Refusal(() => s.Import(big)).Rule.Should().Be("size");
        Refusal(() => s.Import(Path.Combine(_root, "missing.vctheme"))).Rule.Should().Be("io");
        Refusal(() => s.Import(_root)).Rule.Should().Be("io", "un dossier n'est pas un fichier");
        Files().Should().BeEmpty();
    }

    [Fact]
    public void Import_at_the_limit_is_refused_without_writing()
    {
        var s = Store();
        for (int i = 0; i < ThemeStore.MaxThemes; i++) s.Save(T("T" + i));
        var src = Path.Combine(_root, "n.vctheme");
        File.WriteAllBytes(src, ThemeFileCodec.Serialize(T("Nouveau")));
        Refusal(() => s.Import(src)).Rule.Should().Be("limit");
        Files().Should().HaveCount(200);
    }

    [Fact]
    public void Save_refuses_a_theme_that_would_not_be_readable_back()
    {
        var s = Store();
        // encre = papier : illisible, refusé par A5 comme à l'import
        var invisible = new ThemeFile("Invisible", new InterfaceAppearance(ThemeMode.Light), new FolioAppearance(FolioSource.FollowInterface, null,
            new FolioOverrides(Ink: new RgbColor(255, 255, 255))));
        Refusal(() => s.Save(invisible)).Rule.Should().Be("contrast");
        Files().Should().BeEmpty();
    }

    [Fact]
    public void Round_trip_save_list_find_gives_equal_themes()
    {
        var s = Store();
        var t = T("Atelier") with { Folio = new FolioAppearance(FolioSource.Preset, "dark", new FolioOverrides(Wire: new RgbColor(0x5A, 0x86, 0xFF))) };
        s.Save(t);
        s.List().Should().Equal(t);
        s.Find("ATELIER").Should().Be(t);
        s.Find("inconnu").Should().BeNull();
    }
}
