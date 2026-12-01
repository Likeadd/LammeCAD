using System.Text;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class ImportMappingStoreTests
{
    private static ImportMapping M(string name, string header = "Code") =>
        new(name, ExchangeKind.Articles, new ValueMap(new Dictionary<string, string> { [header] = "reference" }));

    [Fact]
    public void Load_refuses_a_file_holding_a_profile_of_another_name()
    {
        using var dir = new TempDir();
        var store = new ImportMappingStore(dir.File("maps"));
        var path = store.Save(M("Alpha")).Value!;
        var beta = store.Save(M("Beta")).Value!;
        File.Copy(beta, path, overwrite: true);
        store.Load("Alpha").IsOk.Should().BeFalse();
        store.Load("Beta").IsOk.Should().BeTrue();
    }

    [Fact]
    public void Save_list_load_delete_roundtrip_with_atomic_write()
    {
        using var dir = new TempDir();
        var store = new ImportMappingStore(dir.File("maps"));
        store.List().Should().BeEmpty();
        var saved = store.Save(M("Mon profil"));
        saved.IsOk.Should().BeTrue(saved.Error);
        Path.GetFileName(saved.Value!).Should().EndWith(".mapping.json").And.MatchRegex("^[a-z0-9-]+\\.mapping\\.json$");
        Directory.GetFiles(dir.File("maps")).Should().ContainSingle("aucun temporaire résiduel");
        store.List().Should().Equal(M("Mon profil"));
        store.Load("mon PROFIL").IsOk.Should().BeTrue("le nom est comparé plié");
        store.Delete("Mon profil").Should().BeTrue();
        store.Delete("Mon profil").Should().BeFalse();
        store.List().Should().BeEmpty();
    }

    [Fact]
    public void Same_folded_name_overwrites_and_distinct_names_do_not_collide()
    {
        using var dir = new TempDir();
        var store = new ImportMappingStore(dir.File("m"));
        store.Save(M("Alpha", "A")).IsOk.Should().BeTrue();
        store.Save(M("ALPHA", "B")).IsOk.Should().BeTrue();
        store.Save(M("Alpha 2")).IsOk.Should().BeTrue();
        store.Save(M("Ünïcode ✓")).IsOk.Should().BeTrue();
        store.List().Select(m => m.Name).Should().Equal("ALPHA", "Alpha 2", "Ünïcode ✓");
        ImportMappingStore.FileNameOf("Ünïcode ✓").Should().MatchRegex("^[a-z0-9-]+\\.mapping\\.json$");
    }

    [Theory]
    [InlineData("")] [InlineData("a/b")] [InlineData("CON")] [InlineData("..\\evil")]
    public void Invalid_names_are_refused_and_nothing_is_written(string name)
    {
        using var dir = new TempDir();
        var store = new ImportMappingStore(dir.File("m"));
        store.Save(M(name)).IsOk.Should().BeFalse();
        store.Load(name).IsOk.Should().BeFalse();
        store.Delete(name).Should().BeFalse();
        Directory.Exists(dir.File("m")).Should().BeFalse();
    }

    [Fact]
    public void Hostile_files_are_omitted_and_logged_never_thrown()
    {
        using var dir = new TempDir();
        var map = dir.File("m");
        Directory.CreateDirectory(map);
        var log = new List<string>();
        var store = new ImportMappingStore(map, log.Add);
        store.Save(M("Bon")).IsOk.Should().BeTrue();
        File.WriteAllBytes(Path.Combine(map, "gros.mapping.json"), new byte[ImportMappingCodec.MaxBytes + 1]);
        File.WriteAllText(Path.Combine(map, "casse.mapping.json"), "{ pas du json", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(map, "futur.mapping.json"),
            "{ \"format\": \"lammecad.import-mapping\", \"version\": 2, \"name\": \"F\", \"kind\": \"articles\", \"columns\": {} }");
        File.WriteAllText(Path.Combine(map, "autre.txt"), "ignoré");
        store.List().Select(m => m.Name).Should().Equal("Bon");
        log.Should().HaveCount(3);
        log.Should().Contain(l => l.Contains("gros.mapping.json") && l.Contains("64"));
        log.Should().Contain(l => l.Contains("plus récente"));
    }

    [Fact]
    public void Write_failure_leaves_existing_profile_intact()
    {
        using var dir = new TempDir();
        var store = new ImportMappingStore(dir.File("m"));
        store.Save(M("P", "Avant")).IsOk.Should().BeTrue();
        var path = Path.Combine(dir.File("m"), ImportMappingStore.FileNameOf("P"));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = store.Save(M("P", "Apres"));
            r.IsOk.Should().BeFalse();
            r.Error.Should().Contain("impossible");
        }
        store.Load("P").Value!.Columns.Keys.Should().Equal("Avant");
        Directory.GetFiles(dir.File("m")).Should().ContainSingle("le temporaire est supprimé");
    }
}
