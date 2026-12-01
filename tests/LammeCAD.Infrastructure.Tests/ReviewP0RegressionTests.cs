using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Recovery;
using LammeCAD.Infrastructure.Settings;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Non-régression de la revue P0 (docs/reviews/review-p0-critical.md) — chaque test échouait avant correction.</summary>
public class ReviewP0RegressionTests
{
    private static void Sql(string path, string sql)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite);
        SqliteFile.Exec(c, sql);
    }

    private static string SavedProject(TempDir t, out TextItem text)
    {
        var d = ProjectDocument.CreateNew("p");
        text = new TextItem { Id = EntityId.New(), FolioId = d.Folios.First().Id, Text = "a" };
        using (var tx = d.Begin("x")) { tx.Add(text); tx.Commit(); }
        var path = t.File("p.vcad");
        ProjectStore.Save(d, path);
        return path;
    }

    /// <summary>Recrée la table entities sans clé primaire ni NOT NULL (fichier modifié à la main).</summary>
    private static void LooseEntitiesTable(string path)
    {
        Sql(path, "CREATE TABLE e2(id TEXT, kind TEXT, folio_id TEXT, json TEXT)");
        Sql(path, "INSERT INTO e2 SELECT * FROM entities");
        Sql(path, "DROP TABLE entities");
        Sql(path, "ALTER TABLE e2 RENAME TO entities");
    }

    // ---------- M3 / M4 : ouverture d'un fichier non fiable ----------

    [Fact]
    public void M3_orphan_entity_is_refused_on_open()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        var orphan = DomainJson.Serialize(text with { FolioId = EntityId.New() }).Replace("'", "''");
        Sql(path, $"UPDATE entities SET json='{orphan}' WHERE id='{text.Id}'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>().WithMessage($"*{text.Id}*folio inconnu*");
    }

    [Fact]
    public void M3_invalid_shape_is_refused_on_open()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        var bad = new GraphicShape { Id = EntityId.New(), FolioId = text.FolioId, Kind = ShapeKind.Line, Points = ValueList<Point2>.Empty };
        Sql(path, $"INSERT INTO entities(id,kind,folio_id,json) VALUES('{bad.Id}','shape',NULL,'{DomainJson.Serialize(bad)}')");
        Sql(path, "UPDATE meta SET value='4' WHERE key='entity_count'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>().WithMessage("*forme Line invalide*");
    }

    [Fact]
    public void M3_duplicate_rows_with_same_id_are_refused()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        LooseEntitiesTable(path);
        Sql(path, $"INSERT INTO entities SELECT * FROM entities WHERE id='{text.Id}'");
        Sql(path, "UPDATE meta SET value='4' WHERE key='entity_count'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>().WithMessage("*double*");
    }

    [Fact]
    public void M4_null_guid_in_json_is_reported_as_corruption()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        var json = DomainJson.Serialize(text).Replace($"\"{text.FolioId}\"", "null");
        Sql(path, $"UPDATE entities SET json='{json}' WHERE id='{text.Id}'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void M4_null_json_column_is_reported_as_corruption()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        LooseEntitiesTable(path);
        Sql(path, $"UPDATE entities SET json=NULL WHERE id='{text.Id}'");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void M4_malformed_json_during_v0_migration_is_reported_as_corruption()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out var text);
        Sql(path, "CREATE TABLE e2(id TEXT PRIMARY KEY, kind TEXT, json TEXT)");
        Sql(path, "INSERT INTO e2 SELECT id, kind, json FROM entities");
        Sql(path, $"UPDATE e2 SET json='{{not json' WHERE id='{text.Id}'");
        Sql(path, "DROP TABLE entities");
        Sql(path, "ALTER TABLE e2 RENAME TO entities");
        Sql(path, "PRAGMA user_version=0");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void m9_entities_as_a_view_is_refused()
    {
        using var t = new TempDir();
        var path = SavedProject(t, out _);
        Sql(path, "ALTER TABLE entities RENAME TO e_real");
        Sql(path, "CREATE VIEW entities AS SELECT * FROM e_real");
        FluentActions.Invoking(() => ProjectStore.Open(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void m10_null_meta_value_does_not_break_recovery_scan()
    {
        using var t = new TempDir();
        var mgr = new AutosaveManager(t.File("auto"));
        var file = mgr.Write(ProjectDocument.CreateNew("a"), null);
        Sql(file, "INSERT INTO meta(key,value) VALUES('junk', NULL)");
        mgr.FindRecoverable().Should().ContainSingle();
        Sql(file, "UPDATE meta SET value=NULL WHERE key='saved_utc'");
        mgr.FindRecoverable().Should().BeEmpty();
    }

    // ---------- M6 : enregistrement pendant une transaction ----------

    [Fact]
    public void M6_save_during_open_transaction_is_refused_and_writes_nothing()
    {
        using var t = new TempDir();
        var d = ProjectDocument.CreateNew("p");
        var path = t.File("p.vcad");
        using (var tx = d.Begin("drag"))
        {
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = d.Folios.First().Id, Text = "phantom" });
            FluentActions.Invoking(() => ProjectStore.Save(d, path)).Should().Throw<InvalidOperationException>();
        }
        File.Exists(path).Should().BeFalse();
        Directory.GetFiles(t.Path).Should().BeEmpty();
    }

    // ---------- M7 : remplacement de fichier ----------

    [Fact]
    public void M7_failed_replace_that_moved_the_target_away_never_loses_both_versions()
    {
        using var t = new TempDir();
        var target = t.File("a.vcad");
        var tmp = t.File("a.vcad.new.tmp");
        File.WriteAllText(target, "old");
        File.WriteAllText(tmp, "new");
        // Simule ERROR_UNABLE_TO_MOVE_REPLACEMENT_2 : la cible est partie en sauvegarde, le remplaçant garde son nom.
        SqliteFile.ReplaceFile(tmp, target, (r, tg, b) => { File.Move(tg, b); throw new IOException("unable to move replacement"); });
        File.ReadAllText(target).Should().Be("new");
        Directory.GetFiles(t.Path).Should().ContainSingle();
    }

    [Fact]
    public void M7_when_replacement_cannot_be_moved_the_previous_version_is_restored()
    {
        using var t = new TempDir();
        var target = t.File("a.vcad");
        var tmp = t.File("a.vcad.new.tmp");
        File.WriteAllText(target, "old");
        File.WriteAllText(tmp, "new");
        using var hold = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read);   // ni déplaçable ni supprimable
        FluentActions.Invoking(() => SqliteFile.ReplaceFile(tmp, target, (r, tg, b) => { File.Move(tg, b); throw new IOException("x"); }))
            .Should().Throw<IOException>().WithMessage("*restaurée*");
        File.ReadAllText(target).Should().Be("old");
    }

    // ---------- M8 : copies de récupération par instance ----------

    [Fact]
    public void M8_untitled_documents_of_two_instances_do_not_share_a_file()
    {
        using var t = new TempDir();
        using var a = new AutosaveManager(t.File("auto"));
        using var b = new AutosaveManager(t.File("auto"));
        a.Write(ProjectDocument.CreateNew("a"), null).Should().NotBe(b.Write(ProjectDocument.CreateNew("b"), null));
    }

    [Fact]
    public void M8_live_copy_of_another_instance_is_neither_offered_nor_deleted()
    {
        using var t = new TempDir();
        var project = t.File("p.vcad");
        var doc = ProjectDocument.CreateNew("p");
        ProjectStore.Save(doc, project);
        File.SetLastWriteTimeUtc(project, DateTime.UtcNow.AddHours(-1));
        var a = new AutosaveManager(t.File("auto"));
        var copy = a.Write(doc, project);
        a.Write(doc, null);

        using var b = new AutosaveManager(t.File("auto"));
        b.FindRecoverable().Should().BeEmpty("A est vivante");
        b.Discard(project);
        b.Discard(null);
        File.Exists(copy).Should().BeTrue();

        a.Dispose();   // équivalent d'un arrêt brutal de A : la propriété est libérée, les copies restent
        var offered = b.FindRecoverable();
        offered.Should().HaveCount(2);
        b.Discard(null);   // simple fermeture : une copie seulement proposée (« plus tard ») n'est jamais supprimée (B1)
        b.FindRecoverable().Should().HaveCount(2);
        b.DiscardEntry(offered.Single(e => e.SourcePath == ""));   // refus explicite de restaurer la copie sans fichier
        b.FindRecoverable().Should().ContainSingle().Which.SourcePath.Should().Be(Path.GetFullPath(project));
    }

    // ---------- M9 : bibliothèque non fiable ----------

    private static string SymJson(string key) =>
        $@"{{ ""key"": ""{key}"", ""name"": ""S"", ""standard"": ""iec"", ""category"": ""C"", ""functionLetter"": ""K"", ""role"": ""generic"",
              ""keywords"": [], ""primitives"": [ {{ ""kind"": ""line"", ""pts"": [[0,-5],[0,5]] }} ] }}";

    private static string Library(TempDir t)
    {
        var json = t.File("a.json");
        File.WriteAllText(json, $@"{{ ""format"": ""lammecad-symbols/1"", ""symbols"": [ {SymJson("iec.a")} ] }}");
        var path = t.File("l.vlib");
        SymbolLibraryStore.Write(path, SymbolLibraryStore.ImportJsonFiles(new[] { json }));
        return path;
    }

    [Fact]
    public void M9_null_symbol_row_is_reported_as_corruption()
    {
        using var t = new TempDir();
        var path = Library(t);
        Sql(path, "INSERT INTO symbols(key,standard,category,json) VALUES('x','IEC','c','null')");
        Sql(path, "UPDATE meta SET value='2' WHERE key='count'");
        FluentActions.Invoking(() => new SqliteSymbolCatalog(path)).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void M9_duplicate_keys_and_invalid_symbols_are_refused()
    {
        using var t = new TempDir();
        var path = Library(t);
        Sql(path, "CREATE TABLE s2(key TEXT, standard TEXT, category TEXT, json TEXT)");
        Sql(path, "INSERT INTO s2 SELECT * FROM symbols");
        Sql(path, "INSERT INTO s2 SELECT * FROM symbols");
        Sql(path, "DROP TABLE symbols");
        Sql(path, "ALTER TABLE s2 RENAME TO symbols");
        Sql(path, "UPDATE meta SET value='2' WHERE key='count'");
        FluentActions.Invoking(() => new SqliteSymbolCatalog(path)).Should().Throw<LibraryValidationException>();

        var path2 = Library(t);
        var noPrimitive = SymJson("iec.a").Replace(@"[ { ""kind"": ""line"", ""pts"": [[0,-5],[0,5]] } ]", "[]").Replace("'", "''");
        Sql(path2, $"UPDATE symbols SET json='{noPrimitive}'");
        FluentActions.Invoking(() => SymbolLibraryStore.ReadAll(path2)).Should().Throw<LibraryValidationException>();
    }

    // ---------- m11 / m12 ----------

    [Fact]
    public void m11_settings_drop_null_recent_entries_and_leave_no_temp_file()
    {
        using var t = new TempDir();
        File.WriteAllText(t.File("settings.json"), @"{ ""RecentProjects"": [null, """", ""C:\\a.vcad""] }");
        var s = AppSettings.Load(t.Path);
        s.RecentProjects.Should().Equal(@"C:\a.vcad");
        s.Save(t.Path);
        s.Save(t.Path);
        Directory.GetFiles(t.Path).Should().ContainSingle();
    }

    [Fact]
    public void m12_oversized_symbol_file_is_refused_with_explicit_error()
    {
        using var t = new TempDir();
        var big = t.File("big.json");
        using (var fs = new FileStream(big, FileMode.Create)) fs.SetLength(SymbolLibraryStore.MaxJsonFileBytes + 1);
        FluentActions.Invoking(() => SymbolLibraryStore.ImportJsonFiles(new[] { big }))
            .Should().Throw<LibraryValidationException>().WithMessage("*16 Mo*");
    }
}
