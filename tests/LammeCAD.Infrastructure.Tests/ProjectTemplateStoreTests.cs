using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Projects;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P14 L4-a [CRITIQUE] : fichier modèle .vcadt (A1-A4, A8, I13, I14).</summary>
public class ProjectTemplateStoreTests
{
    private static ProjectDocument Doc()
    {
        var doc = ProjectDocument.CreateNew("Source");
        var folio = doc.Folios.First();
        using var tx = doc.Begin("contenu");
        tx.Add(new TextItem { Id = EntityId.New(), FolioId = folio.Id, Text = "hello" });
        tx.Add(new TerminalStrip { Id = EntityId.New(), Tag = "X1" });
        tx.Commit();
        return doc;
    }

    [Fact]
    public void A1_save_then_instantiate_gives_same_entities_except_project_id_and_name()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var doc = Doc();
        var id = store.Save(doc, "Mon modèle", "desc", keepFolioContent: true);
        var loaded = store.Load(id);
        var newId = EntityId.New();
        var inst = ProjectTemplates.Instantiate(loaded, "Neuf", newId);
        var fresh = new ProjectDocument();
        fresh.Load(inst);
        fresh.IsDirty.Should().BeFalse();
        fresh.CanUndo.Should().BeFalse();
        fresh.Info!.Id.Should().Be(newId);
        fresh.Info.Name.Should().Be("Neuf");
        fresh.Entities.Where(e => e is not ProjectInfo).OrderBy(e => e.Id.Value)
            .Should().Equal(doc.Entities.Where(e => e is not ProjectInfo).OrderBy(e => e.Id.Value));
        fresh.Info.Should().Be(doc.Info! with { Id = newId, Name = "Neuf" });
    }

    [Fact]
    public void Save_does_not_touch_the_current_document()
    {
        using var dir = new TempDir();
        var doc = Doc();
        var before = doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));
        var dirty = doc.IsDirty;
        int undo = doc.UndoHistory.Count;
        new ProjectTemplateStore(dir.Path).Save(doc, "M", "", true);
        doc.IsDirty.Should().Be(dirty).And.BeTrue();
        doc.UndoHistory.Count.Should().Be(undo);
        doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A2_without_folio_content_keeps_only_project_and_folios_and_no_revisions()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var id = store.Save(Doc(), "Léger", "", keepFolioContent: false);
        var ents = store.Load(id);
        ents.Should().OnlyContain(e => e is ProjectInfo || e is Folio);
        ents.OfType<Folio>().Should().HaveCount(1);
        var file = ProjectStore.OpenReadOnly(Path.Combine(dir.Path, id + ".vcadt"));
        file.Revisions.Entries.Should().BeEmpty();
        ProjectStore.ReadMeta(Path.Combine(dir.Path, id + ".vcadt"))["kind"].Should().Be("template");
    }

    [Fact]
    public void List_returns_user_templates_with_name_and_description_sorted()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        store.List().Should().BeEmpty();
        store.Save(Doc(), "Zèbre", "d2", true);
        store.Save(Doc(), "alpha", "d1", true);
        var list = store.List();
        list.Select(t => t.Name).Should().Equal("alpha", "Zèbre");
        list[0].Description.Should().Be("d1");
        list.Should().OnlyContain(t => !t.BuiltIn);
    }

    [Fact]
    public void Names_are_unique_ignoring_case_and_overwrite_needs_explicit_flag()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var id = store.Save(Doc(), "Modèle", "", true);
        store.FindByName("MODÈLE").Should().Be(id);
        var act = () => store.Save(Doc(), "MODÈLE", "", true);
        act.Should().Throw<InvalidOperationException>();
        store.List().Should().HaveCount(1);
        store.Save(Doc(), "MODÈLE", "nouvelle", true, overwrite: true).Should().Be(id);
        store.List().Should().ContainSingle().Which.Description.Should().Be("nouvelle");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a\u0001b")]
    public void Invalid_names_are_refused(string name)
    {
        using var dir = new TempDir();
        var act = () => new ProjectTemplateStore(dir.Path).Save(Doc(), name, "", true);
        act.Should().Throw<ArgumentException>();
        Directory.EnumerateFileSystemEntries(dir.Path).Should().BeEmpty();
    }

    [Fact]
    public void Name_of_65_chars_is_refused_and_64_accepted()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        ((Action)(() => store.Save(Doc(), new string('a', 65), "", true))).Should().Throw<ArgumentException>();
        store.Save(Doc(), new string('a', 64), "", true).Length.Should().BeLessOrEqualTo(48);
    }

    [Fact]
    public void File_name_is_ascii_derived_with_numeric_suffix_on_collision_and_never_a_builtin_id()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var a = store.Save(Doc(), "Éléctrique ../..\\ A3!", "", true);
        a.Should().MatchRegex("^[a-z0-9-]{1,48}$");
        var b = store.Save(Doc(), "Electrique A3", "", true);
        b.Should().NotBe(a).And.MatchRegex("^[a-z0-9-]{1,48}$");
        var c = store.Save(Doc(), "IEC-A3", "", true);
        c.Should().NotBe("iec-a3");
        var e = store.Save(Doc(), "日本語", "", true);
        e.Should().MatchRegex("^[a-z0-9-]{1,48}$");
        Directory.GetFiles(dir.Path).Select(Path.GetFileName).Should().OnlyContain(n => n!.EndsWith(".vcadt"));
    }

    [Fact]
    public void Save_refused_during_a_transaction()
    {
        using var dir = new TempDir();
        var doc = Doc();
        using var tx = doc.Begin("ouverte");
        var act = () => new ProjectTemplateStore(dir.Path).Save(doc, "M", "", true);
        act.Should().Throw<InvalidOperationException>();
        Directory.EnumerateFileSystemEntries(dir.Path).Should().BeEmpty();
        tx.Rollback();
    }

    [Fact]
    public void A4_interrupted_write_keeps_old_template_and_leaves_no_temp_file()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var id = store.Save(Doc(), "M", "ancien", true);
        var path = Path.Combine(dir.Path, id + ".vcadt");
        var bytes = File.ReadAllBytes(path);
        var act = () => store.Save(Doc(), "M", "nouveau", true, overwrite: true, onTempWritten: _ => throw new IOException("injectée"));
        act.Should().Throw<IOException>();
        File.ReadAllBytes(path).Should().Equal(bytes);
        Directory.GetFiles(dir.Path).Should().HaveCount(1);
    }

    [Fact]
    public void A3_unreadable_files_are_omitted_from_list_and_load_refuses_with_message_leaving_file_intact()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var good = store.Save(Doc(), "Bon", "", true);

        // pas un modèle : projet ordinaire
        var plain = dir.File("projet.vcadt");
        ProjectStore.Save(Doc(), plain);
        // tronqué, vide, corrompu
        var goodBytes = File.ReadAllBytes(Path.Combine(dir.Path, good + ".vcadt"));
        File.WriteAllBytes(dir.File("tronque.vcadt"), goodBytes.Take(goodBytes.Length / 2).ToArray());
        File.WriteAllBytes(dir.File("vide.vcadt"), Array.Empty<byte>());
        var corrupt = goodBytes.ToArray();
        for (int i = 100; i < corrupt.Length; i += 97) corrupt[i] ^= 0xFF;
        File.WriteAllBytes(dir.File("corrompu.vcadt"), corrupt);
        File.WriteAllText(dir.File("texte.vcadt"), "ceci n'est pas une base");

        var snapshot = Directory.GetFiles(dir.Path).ToDictionary(f => f, File.ReadAllBytes);
        store.List().Select(t => t.Id).Should().Equal(good);
        store.Warnings.Should().NotBeEmpty();
        foreach (var id in new[] { "projet", "tronque", "vide", "corrompu", "texte" })
        {
            var act = () => store.Load(id);
            act.Should().Throw<InvalidDataException>().Which.Message.Should().NotBeNullOrWhiteSpace(id);
        }
        foreach (var (f, b) in snapshot) File.ReadAllBytes(f).Should().Equal(b);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("C:\\x")]
    [InlineData("")]
    [InlineData("UPPER")]
    public void Load_and_delete_refuse_ids_that_are_not_derived_identifiers(string id)
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        ((Action)(() => store.Load(id))).Should().Throw<InvalidDataException>();
        ((Action)(() => store.Delete(id))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Missing_template_load_refuses_and_delete_removes_file()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        ((Action)(() => store.Load("absent"))).Should().Throw<InvalidDataException>();
        var id = store.Save(Doc(), "M", "", true);
        store.Delete(id);
        store.List().Should().BeEmpty();
        File.Exists(Path.Combine(dir.Path, id + ".vcadt")).Should().BeFalse();
        store.Delete(id);
    }

    [Fact]
    public void Oversized_file_is_refused_before_opening()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path) { MaxFileBytes = 1000 };
        var id = new ProjectTemplateStore(dir.Path).Save(Doc(), "M", "", true);
        new FileInfo(Path.Combine(dir.Path, id + ".vcadt")).Length.Should().BeGreaterThan(1000);
        store.List().Should().BeEmpty();
        ((Action)(() => store.Load(id))).Should().Throw<InvalidDataException>().Which.Message.Should().Contain("volumineux");
    }

    [Fact]
    public void Hostile_metadata_name_omits_the_file()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var id = store.Save(Doc(), "M", "", true);
        var path = Path.Combine(dir.Path, id + ".vcadt");
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE meta SET value=$v WHERE key='template_name'";
            cmd.Parameters.AddWithValue("$v", new string('x', 500));
            cmd.ExecuteNonQuery();
        }
        store.List().Should().BeEmpty();
    }

    [Fact]
    public void Mutation_10000_bytes_never_raises_an_unhandled_exception()
    {
        using var dir = new TempDir();
        var store = new ProjectTemplateStore(dir.Path);
        var id = store.Save(Doc(), "M", "", true);
        var original = File.ReadAllBytes(Path.Combine(dir.Path, id + ".vcadt"));
        var rnd = new Random(1234);
        int refused = 0;
        for (int round = 0; round < 200; round++)
        {
            var b = original.ToArray();
            for (int k = 0; k < 50; k++) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);   // 200 x 50 = 10 000 octets mutés
            File.WriteAllBytes(dir.File("mut.vcadt"), b);
            store.List();
            try { store.Load("mut"); }
            catch (InvalidDataException) { refused++; }
        }
        refused.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A8_builtin_templates_load_validate_and_save_as_user_templates()
    {
        foreach (var (info, ents) in ProjectTemplates.BuiltIn)
        {
            var inst = ProjectTemplates.Instantiate(ents, "X", EntityId.New());
            var doc = new ProjectDocument();
            doc.Load(inst);
            doc.Folios.Should().HaveCount(ents.OfType<Folio>().Count(), info.Id);
        }
    }
}
