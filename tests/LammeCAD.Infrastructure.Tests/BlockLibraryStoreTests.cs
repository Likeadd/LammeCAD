using System.Text;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Blocks;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P14 § 5 (L4-c) : bibliothèque utilisateur de fichiers <c>.vblock</c> (C6, C7, I13, I14).</summary>
public sealed class BlockLibraryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-blocks-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = new();

    public BlockLibraryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private BlockLibraryStore Store(Action<string>? beforeReplace = null) => new(_dir, _log.Add, beforeReplace);

    private static Block Make(string name, string category = "Commande", int n = 3)
    {
        var f = new ClipboardFragment(1, Enumerable.Range(0, n).Select(i => (FolioEntity)new TextItem { Id = EntityId.New(), FolioId = EntityId.New(), Position = new Point2(i, i), Text = "t" + i }).ToValueList(),
            ValueList<Component>.Empty, new Point2(0, 0), 5, "");
        return new Block(new BlockHeader(name, "d", category, new DateTimeOffset(2026, 11, 21, 8, 0, 0, TimeSpan.Zero)), f);
    }

    private string[] Files() => Directory.GetFiles(_dir);

    [Fact]
    public void Save_then_list_and_load_round_trip_with_an_ascii_derived_file_name()
    {
        var s = Store();
        var b = Make("Démarreur étoile-triangle / Ü");
        s.Save(b, overwrite: false).Should().BeNull();
        Files().Should().ContainSingle();
        Path.GetFileName(Files()[0]).Should().MatchRegex("^[a-z0-9_-]+\\.vblock$");
        var list = s.List();
        list.Should().ContainSingle().Which.Header.Should().Be(b.Header);
        s.Load(b.Header.Name).Value.Should().Be(b);
        s.Load("DÉMARREUR ÉTOILE-TRIANGLE / Ü").IsOk.Should().BeTrue("la recherche est insensible à la casse");
    }

    private static Block MakeUnreadable(string name)
    {
        var f = new ClipboardFragment(1, new[] { (FolioEntity)new TextItem { Id = EntityId.New(), FolioId = EntityId.New(), Position = new Point2(0, 0), Text = new string('x', 5000) } }.ToValueList(),
            ValueList<Component>.Empty, new Point2(0, 0), 5, "");
        return new Block(new BlockHeader(name, "d", "c", new DateTimeOffset(2026, 11, 21, 8, 0, 0, TimeSpan.Zero)), f);
    }

    [Fact]
    public void M1_unreadable_block_is_refused_and_the_old_file_stays_byte_identical()
    {
        var s = Store();
        s.Save(Make("Bloc"), false).Should().BeNull();
        var file = Files().Single();
        var before = File.ReadAllBytes(file);
        s.Save(MakeUnreadable("Bloc"), overwrite: true).Should().NotBeNullOrWhiteSpace();
        File.ReadAllBytes(file).Should().Equal(before);
        s.Save(MakeUnreadable("Autre"), false).Should().NotBeNullOrWhiteSpace();
        Files().Should().ContainSingle();
        s.List().Should().ContainSingle().Which.Header.Name.Should().Be("Bloc");
    }

    [Fact]
    public void M4_load_reads_only_the_requested_file_and_the_listing_is_cached_until_a_write()
    {
        var s = Store();
        for (int i = 0; i < 5; i++) s.Save(Make("B" + i), false).Should().BeNull();
        s.List().Should().HaveCount(5);
        var before = s.FilesDecoded;
        s.List().Should().HaveCount(5);
        s.Load("B3").IsOk.Should().BeTrue();
        s.FilesDecoded.Should().Be(before + 1, "List est servi par le cache, Load ne décode que son fichier");
        s.Save(Make("B9"), false).Should().BeNull();
        s.List().Should().HaveCount(6);
        s.Delete("B0").Should().BeNull();
        s.List().Select(e => e.Header.Name).Should().NotContain("B0");
        File.WriteAllBytes(Path.Combine(_dir, "ext.vblock"), BlockCodec.Encode(Make("Externe")));
        s.List().Select(e => e.Header.Name).Should().Contain("Externe", "un fichier ajouté hors du magasin invalide le cache");
    }

    [Fact]
    public void Missing_directory_lists_nothing_and_save_creates_it()
    {
        var sub = Path.Combine(_dir, "a", "b");
        var s = new BlockLibraryStore(sub, _log.Add);
        s.List().Should().BeEmpty();
        s.Save(Make("x"), false).Should().BeNull();
        Directory.Exists(sub).Should().BeTrue();
    }

    [Fact]
    public void Unique_name_is_case_insensitive_and_overwrite_replaces_in_place()
    {
        var s = Store();
        s.Save(Make("Bloc", n: 1), false).Should().BeNull();
        s.Save(Make("BLOC", n: 2), false).Should().NotBeNullOrWhiteSpace();
        Files().Should().ContainSingle();
        s.Save(Make("BLOC", n: 2), true).Should().BeNull();
        Files().Should().ContainSingle();
        s.Load("bloc").Value!.Fragment.Items.Should().HaveCount(2);
        s.List().Single().Header.Name.Should().Be("BLOC");
    }

    [Fact]
    public void File_names_colliding_after_derivation_get_a_suffix_and_reserved_names_are_avoided()
    {
        var s = Store();
        s.Save(Make("A b"), false).Should().BeNull();
        s.Save(Make("A-b"), false).Should().BeNull();
        s.Save(Make("A_b!"), false).Should().BeNull();
        s.Save(Make("CON"), false).Should().BeNull();
        s.Save(Make("été"), false).Should().BeNull();
        s.Save(Make("日本"), false).Should().BeNull();
        Files().Should().HaveCount(6);
        Files().Select(Path.GetFileNameWithoutExtension).Should().OnlyContain(n => n!.Length > 0 && n != "con");
        s.List().Select(e => e.Header.Name).Should().BeEquivalentTo("A b", "A-b", "A_b!", "CON", "été", "日本");
    }

    [Fact]
    public void C6_two_files_with_the_same_name_list_only_one_and_journal_the_other()
    {
        var s = Store();
        var bytes = BlockCodec.Encode(Make("Doublon"));
        File.WriteAllBytes(Path.Combine(_dir, "a.vblock"), bytes);
        File.WriteAllBytes(Path.Combine(_dir, "b.vblock"), BlockCodec.Encode(Make("DOUBLON")));
        var list = s.List();
        list.Should().ContainSingle();
        list[0].FileName.Should().Be("a.vblock");
        _log.Should().ContainSingle(l => l.Contains("b.vblock"));
    }

    [Fact]
    public void Unreadable_and_oversized_files_are_omitted_and_journaled_without_being_read()
    {
        var s = Store();
        s.Save(Make("Bon"), false).Should().BeNull();
        File.WriteAllText(Path.Combine(_dir, "mauvais.vblock"), "pas du json");
        using (var fs = File.Create(Path.Combine(_dir, "gros.vblock"))) fs.SetLength(BlockCodec.MaxBytes + 1);
        File.WriteAllText(Path.Combine(_dir, "autre.txt"), "ignoré");
        s.List().Select(e => e.Header.Name).Should().Equal("Bon");
        _log.Should().Contain(l => l.Contains("mauvais.vblock"));
        _log.Should().Contain(l => l.Contains("gros.vblock") && l.Contains("volumineux"));
        _log.Should().NotContain(l => l.Contains("autre.txt"));
    }

    [Fact]
    public void List_is_capped_at_one_thousand_blocks_and_sorted_by_name()
    {
        var bytes = (string name) => BlockCodec.Encode(Make(name, n: 1));
        for (int i = 0; i < 1005; i++) File.WriteAllBytes(Path.Combine(_dir, $"f{i:D4}.vblock"), bytes("B" + i.ToString("D4")));
        var list = Store().List();
        list.Should().HaveCount(1000);
        list.Select(e => e.Header.Name).Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase);
        _log.Should().Contain(l => l.Contains("1000"));
    }

    [Fact]
    public void C7_interrupted_write_keeps_the_old_file_and_leaves_no_temporary_file()
    {
        var old = Make("Stable", n: 1);
        Store().Save(old, false).Should().BeNull();
        var path = Files().Single();
        var before = File.ReadAllBytes(path);

        var failing = Store(tmp => { File.Exists(tmp).Should().BeTrue(); throw new IOException("coupure"); });
        var err = failing.Save(Make("Stable", n: 5), overwrite: true);

        err.Should().Contain("coupure");
        File.ReadAllBytes(path).Should().Equal(before);
        Files().Should().ContainSingle().Which.Should().Be(path);
        Store().Load("Stable").Value.Should().Be(old);
    }

    [Fact]
    public void Failed_first_write_creates_nothing()
    {
        var failing = Store(_ => throw new IOException("disque plein"));
        failing.Save(Make("Neuf"), false).Should().Contain("disque plein");
        Files().Should().BeEmpty();
    }

    [Fact]
    public void Invalid_header_is_refused_and_nothing_is_written()
    {
        var s = Store();
        s.Save(Make(""), false).Should().NotBeNullOrWhiteSpace();
        s.Save(Make(new string('n', 65)), false).Should().NotBeNullOrWhiteSpace();
        Files().Should().BeEmpty();
    }

    [Fact]
    public void Rename_rewrites_the_header_atomically_and_refuses_collisions_and_unknown_names()
    {
        var s = Store();
        s.Save(Make("Un"), false);
        s.Save(Make("Deux"), false);
        s.Rename("Un", "deux").Should().NotBeNullOrWhiteSpace();
        s.Rename("Absent", "Trois").Should().NotBeNullOrWhiteSpace();
        s.Rename("Un", "").Should().NotBeNullOrWhiteSpace();
        s.Rename("Un", "UN").Should().BeNull("un changement de casse du même bloc est permis");
        s.Rename("UN", "Trois").Should().BeNull();
        s.List().Select(e => e.Header.Name).Should().BeEquivalentTo("Trois", "Deux");
        s.Load("Trois").Value!.Fragment.Should().NotBeNull();
        Files().Should().HaveCount(2);
    }

    [Fact]
    public void Delete_removes_the_file_and_refuses_unknown_names()
    {
        var s = Store();
        s.Save(Make("A"), false);
        s.Delete("B").Should().NotBeNullOrWhiteSpace();
        s.Delete("a").Should().BeNull();
        Files().Should().BeEmpty();
        s.List().Should().BeEmpty();
    }

    [Fact]
    public void Import_decodes_then_saves_and_never_copies_raw_bytes()
    {
        var s = Store();
        var src = Path.Combine(Path.GetTempPath(), "imp-" + Guid.NewGuid().ToString("N") + ".vblock");
        try
        {
            var b = Make("Importé");
            // octets valides mais non canoniques (espaces superflus) : la copie enregistrée est ré-encodée
            File.WriteAllText(src, " " + Encoding.UTF8.GetString(BlockCodec.Encode(b)) + " ");
            var r = s.Import(src);
            r.IsOk.Should().BeTrue(r.Error);
            r.Value.Should().Be(b);
            File.ReadAllBytes(Files().Single()).Should().Equal(BlockCodec.Encode(b));
            s.Import(src).IsOk.Should().BeFalse("nom déjà pris");
        }
        finally { File.Delete(src); }
    }

    [Fact]
    public void Import_refuses_hostile_oversized_and_missing_files_entirely()
    {
        var s = Store();
        var dir = Path.Combine(Path.GetTempPath(), "imp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var bad = Path.Combine(dir, "bad.vblock");
            File.WriteAllText(bad, "{\"format\":\"lammecad.block\",\"version\":2}");
            s.Import(bad).Error.Should().Contain("plus récente");
            var big = Path.Combine(dir, "big.vblock");
            using (var fs = File.Create(big)) fs.SetLength(5L * 1024 * 1024 + 1024 * 1024);
            s.Import(big).Error.Should().Contain("volumineux");
            s.Import(Path.Combine(dir, "absent.vblock")).IsOk.Should().BeFalse();
            s.Import(dir).IsOk.Should().BeFalse();
            Files().Should().BeEmpty();
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Export_writes_the_canonical_encoding_atomically_and_refuses_unknown_blocks()
    {
        var s = Store();
        var b = Make("Sortie");
        s.Save(b, false);
        var outDir = Path.Combine(_dir, "out");
        Directory.CreateDirectory(outDir);
        var path = Path.Combine(outDir, "copie.vblock");
        s.Export("sortie", path).Should().BeNull();
        File.ReadAllBytes(path).Should().Equal(BlockCodec.Encode(b));
        Directory.GetFiles(outDir).Should().ContainSingle();
        s.Export("inconnu", Path.Combine(outDir, "x.vblock")).Should().NotBeNullOrWhiteSpace();
        s.Export("Sortie", Path.Combine(outDir, "flux.vblock:evil")).Should().NotBeNullOrWhiteSpace();
        Directory.GetFiles(outDir).Should().ContainSingle();
        s.Export("Sortie", Path.Combine(outDir, "absent-dir", "x.vblock")).Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Default_directory_is_under_appdata_lammecad_blocks()
    {
        BlockLibraryStore.DefaultDirectory.Should().EndWith(Path.Combine("LammeCAD", "blocks"));
    }
}
