using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Format .vcad v4 (P26) : lecture des v2 et v3 inchangée, écriture toujours en v4, version supérieure refusée « version plus récente ».</summary>
public class ProjectFormatVersionTests
{
    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static int UserVersion(string path)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        return Convert.ToInt32(SqliteFile.Scalar(c, "PRAGMA user_version"));
    }

    private static void SetUserVersion(string path, int v)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite);
        SqliteFile.Exec(c, $"PRAGMA user_version = {v}");
    }

    /// <summary>Projet utilisant le contenu postérieur à la v2 : logo (imageAsset), révision du cartouche, classe de fil.</summary>
    private static ProjectDocument Rich()
    {
        var doc = ProjectDocument.CreateNew("P");
        var ed = new TitleBlockEditor(doc);
        ed.SetLogo(ImageKit.PngHeader(40, 20), "logo.png");
        ed.NewRevision(new NewRevisionRequest("", "2026-11-30", "JD", "création"));
        var folio = doc.Folios.First();
        using var tx = doc.Begin("fil");
        tx.Add(new Wire { Id = EntityId.New(), FolioId = folio.Id, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)), Class = "power" });
        tx.Commit();
        return doc;
    }

    [Fact]
    public void Every_save_writes_the_current_version_even_without_any_v5_content()
    {
        using var t = new TempDir();
        ProjectStore.CurrentVersion.Should().Be(5);
        var path = t.File("simple.vcad");
        ProjectStore.Save(ProjectDocument.CreateNew("A"), path);
        UserVersion(path).Should().Be(ProjectStore.CurrentVersion);
        ProjectStore.OpenProject(path).SchemaVersion.Should().Be(5);
    }

    [Fact]
    public void V3_content_round_trips_exactly()
    {
        using var t = new TempDir();
        var doc = Rich();
        var path = t.File("v3.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.OpenProject(path);
        back.Warnings.Should().BeEmpty();
        back.Document.Count.Should().Be(doc.Count);
        foreach (var e in doc.Entities) back.Document.Get(e.Id).Should().Be(e);
        back.Document.Info!.Revisions.Should().ContainSingle().Which.Fingerprints.Count.Should().Be(1);
        back.Document.All<Wire>().Single().Class.Should().Be("power");
        back.Document.All<ImageAsset>().Should().ContainSingle();
    }

    [Fact]
    public void A_v2_file_opens_unchanged_on_a_temporary_copy_and_is_written_back_as_v4()
    {
        using var t = new TempDir();
        var doc = Rich();
        var path = t.File("v2.vcad");
        ProjectStore.Save(doc, path);
        SetUserVersion(path, 2);   // fichier tel qu'écrit par P10–P23 (même schéma SQL, contenu JSON identique)
        var before = Sha(path);

        var file = ProjectStore.OpenProject(path);
        file.SchemaVersion.Should().Be(2);
        file.Warnings.Should().BeEmpty();
        file.Document.Count.Should().Be(doc.Count);
        foreach (var e in doc.Entities) file.Document.Get(e.Id).Should().Be(e);
        ProjectStore.OpenReadOnly(path).Document.Count.Should().Be(doc.Count);
        Sha(path).Should().Be(before, "la migration est faite sur une copie : le fichier v2 n'est pas modifié à l'ouverture");

        ProjectStore.Save(file.Document, file.Revisions, path);
        UserVersion(path).Should().Be(ProjectStore.CurrentVersion);
    }

    [Fact]
    public void A_v4_file_is_refused_as_newer_by_a_reader_that_only_knows_v2()
    {
        // même code de lecture qu'en P9–P23 (version > cible → UnsupportedVersionException) avec la cible et les migrations de l'époque
        using var t = new TempDir();
        var path = t.File("v3.vcad");
        ProjectStore.Save(Rich(), path);
        var v2Reader = new IMigration[] { new MigrationV0ToV1(), new MigrationV1ToV2() };
        var act = () => ProjectStore.Open(path, v2Reader, targetVersion: 2);
        var ex = act.Should().Throw<UnsupportedVersionException>().Which;
        (ex.Found, ex.Supported).Should().Be((5, 2));
        ex.Message.Should().Contain("version plus récente");
    }

    [Fact]
    public void A_future_v6_file_is_refused_cleanly_with_the_newer_version_message_and_left_intact()
    {
        using var t = new TempDir();
        var path = t.File("v6.vcad");
        ProjectStore.Save(Rich(), path);
        SetUserVersion(path, 6);
        var before = Sha(path);

        var open = () => ProjectStore.OpenProject(path);
        var ex = open.Should().Throw<UnsupportedVersionException>().Which;
        (ex.Found, ex.Supported).Should().Be((6, 5));
        ex.Message.Should().Be("fichier enregistré par une version plus récente de LammeCAD (format 6, ce logiciel lit jusqu'au format 5) : mettre l'application à jour");
        var ro = () => ProjectStore.OpenReadOnly(path);
        ro.Should().Throw<UnsupportedVersionException>();
        var plain = () => ProjectStore.Open(path);
        plain.Should().Throw<UnsupportedVersionException>();
        Sha(path).Should().Be(before);
    }

    [Fact]
    public void Migration_v2_to_v3_changes_no_sql_schema()
    {
        using var t = new TempDir();
        var path = t.File("s.vcad");
        ProjectStore.Save(Rich(), path);
        string Schema()
        {
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT group_concat(sql, ';') FROM (SELECT sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name)";
            return (string)cmd.ExecuteScalar()!;
        }
        var before = Schema();
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) new MigrationV2ToV3().Apply(c);
        Schema().Should().Be(before);
        new MigrationV2ToV3().From.Should().Be(2);
    }

    /// <summary>Projet de la v3 : une armoire, une vue de face (aucun membre propre à la v4).</summary>
    private static ProjectDocument WithFaceView(out LayoutView view)
    {
        var doc = ProjectDocument.CreateNew("P");
        var enc = new Enclosure { Id = EntityId.New(), Location = "A1", Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750 };
        var folio = new Folio { Id = EntityId.New(), Number = 2, Name = "Implantation", Kind = FolioKind.Layout };
        view = new LayoutView { Id = EntityId.New(), FolioId = folio.Id, EnclosureId = enc.Id, Face = LayoutFace.Front, Origin = new Point2(20, 20) };
        using var tx = doc.Begin("seed");
        tx.Add(folio);
        tx.Add(enc);
        tx.Add(view);
        tx.Commit();
        return doc;
    }

    [Fact]
    public void A_v3_file_without_the_projection_member_opens_unchanged_and_is_written_back_as_v4()
    {
        using var t = new TempDir();
        var doc = WithFaceView(out var view);
        var path = t.File("v3.vcad");
        ProjectStore.Save(doc, path);
        SetUserVersion(path, 3);   // fichier tel qu'écrit par P24–P25 : la vue de face n'a pas de membre « projection »
        var before = Sha(path);

        var file = ProjectStore.OpenProject(path);
        file.SchemaVersion.Should().Be(3);
        file.Warnings.Should().BeEmpty();
        file.Document.Get<LayoutView>(view.Id)!.Projection.Should().Be(LayoutProjection.Face);
        foreach (var e in doc.Entities) file.Document.Get(e.Id).Should().Be(e);
        Sha(path).Should().Be(before, "la migration est faite sur une copie");

        ProjectStore.Save(file.Document, file.Revisions, path);
        UserVersion(path).Should().Be(ProjectStore.CurrentVersion);
    }

    [Fact]
    public void A_v4_file_with_a_side_view_and_a_drilling_plan_round_trips_exactly()
    {
        using var t = new TempDir();
        var doc = WithFaceView(out var view);
        using (var tx = doc.Begin("vues"))
        {
            tx.Add(view with { Id = EntityId.New(), Projection = LayoutProjection.Left, ScaleDenominator = 5 });
            tx.Add(view with { Id = EntityId.New(), Projection = LayoutProjection.Drilling, ScaleDenominator = 5 });
            tx.Commit();
        }
        var path = t.File("v4.vcad");
        ProjectStore.Save(doc, path);
        UserVersion(path).Should().Be(ProjectStore.CurrentVersion);
        var back = ProjectStore.OpenProject(path);
        back.Warnings.Should().BeEmpty();
        foreach (var e in doc.Entities) back.Document.Get(e.Id).Should().Be(e);
        back.Document.All<LayoutView>().Select(v => v.Projection).Should().BeEquivalentTo(new[] { LayoutProjection.Face, LayoutProjection.Left, LayoutProjection.Drilling });
    }

    [Fact]
    public void A_v4_file_is_refused_as_newer_by_a_reader_that_only_knows_v3()
    {
        using var t = new TempDir();
        var path = t.File("v4.vcad");
        ProjectStore.Save(WithFaceView(out _), path);
        var v3Reader = new IMigration[] { new MigrationV0ToV1(), new MigrationV1ToV2(), new MigrationV2ToV3() };
        var act = () => ProjectStore.Open(path, v3Reader, targetVersion: 3);
        var ex = act.Should().Throw<UnsupportedVersionException>().Which;
        (ex.Found, ex.Supported).Should().Be((5, 3));
        ex.Message.Should().Contain("version plus récente");
    }

    [Fact]
    public void Migration_v3_to_v4_changes_no_sql_schema()
    {
        using var t = new TempDir();
        var path = t.File("s.vcad");
        ProjectStore.Save(WithFaceView(out _), path);
        string Schema()
        {
            using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT group_concat(sql, ';') FROM (SELECT sql FROM sqlite_master WHERE sql IS NOT NULL ORDER BY name)";
            return (string)cmd.ExecuteScalar()!;
        }
        var before = Schema();
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) new MigrationV3ToV4().Apply(c);
        Schema().Should().Be(before);
        new MigrationV3ToV4().From.Should().Be(3);
        ProjectStore.DefaultMigrations.Select(m => m.From).Should().Equal(0, 1, 2, 3, 4);
    }

    /// <summary>Bornier V6 (ADR-0023) : étages nommés, ponts L2/R2, rangs de pont et limite de fils.</summary>
    private static ProjectDocument WithV6Terminal(out TerminalStrip strip, out Terminal terminal)
    {
        var doc = ProjectDocument.CreateNew("P");
        strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1", FirstLevel = "A", LevelOrder = LevelOrder.ByLevel };
        terminal = new Terminal
        {
            Id = EntityId.New(), StripId = strip.Id, Number = "1", BridgeRanksLeft = 2, BridgeRanksRight = 3, MaxWiresPerSide = 2,
            Levels = ValueList.Of(new TerminalLevel { Bridge = "P1" }.WithBridge("R2", "P7").WithBridge("L2", "P8")),
        };
        using var tx = doc.Begin("seed");
        tx.Add(strip);
        tx.Add(terminal);
        tx.Commit();
        return doc;
    }

    [Fact]
    public void Terminal_v6_members_round_trip_exactly()
    {
        using var t = new TempDir();
        var doc = WithV6Terminal(out var strip, out var terminal);
        var path = t.File("v5.vcad");
        ProjectStore.Save(doc, path);
        UserVersion(path).Should().Be(5);
        var back = ProjectStore.OpenProject(path);
        back.Warnings.Should().BeEmpty();
        back.Document.Get<TerminalStrip>(strip.Id).Should().Be(strip);
        var b = back.Document.Get<Terminal>(terminal.Id)!;
        b.Should().Be(terminal);
        (b.BridgeRanksLeft, b.BridgeRanksRight, b.MaxWiresPerSide).Should().Be((2, 3, 2));
        b.Levels[0].BridgeAt("R2").Should().Be("P7");
        b.Levels[0].BridgeAt("L2").Should().Be("P8");
    }

    [Fact]
    public void A_v5_file_is_refused_as_newer_by_a_reader_that_only_knows_v4()
    {
        // v0.3.1 lit le format 4 et ignorait les membres des borniers V6 sans erreur, puis les effaçait en réenregistrant : il doit refuser le fichier
        using var t = new TempDir();
        var path = t.File("v5.vcad");
        ProjectStore.Save(WithV6Terminal(out _, out _), path);
        var before = Sha(path);
        var v4Reader = new IMigration[] { new MigrationV0ToV1(), new MigrationV1ToV2(), new MigrationV2ToV3(), new MigrationV3ToV4() };
        var act = () => ProjectStore.Open(path, v4Reader, targetVersion: 4);
        var ex = act.Should().Throw<UnsupportedVersionException>().Which;
        (ex.Found, ex.Supported).Should().Be((5, 4));
        ex.Message.Should().Contain("version plus récente");
        Sha(path).Should().Be(before);
    }

    [Fact]
    public void A_v4_file_without_the_v6_terminal_members_opens_unchanged_and_is_written_back_as_v5()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        var terminal = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Bridge = "P1" }) };
        using (var tx = doc.Begin("seed")) { tx.Add(strip); tx.Add(terminal); tx.Commit(); }
        var path = t.File("v4.vcad");
        ProjectStore.Save(doc, path);
        SetUserVersion(path, 4);   // fichier tel qu'écrit par v0.3.1 : borne sans membre V6
        var before = Sha(path);

        var file = ProjectStore.OpenProject(path);
        file.SchemaVersion.Should().Be(4);
        file.Warnings.Should().BeEmpty();
        foreach (var e in doc.Entities) file.Document.Get(e.Id).Should().Be(e);
        file.Document.Get<Terminal>(terminal.Id)!.BridgeRanksLeft.Should().Be(1);
        Sha(path).Should().Be(before, "la migration est faite sur une copie");

        ProjectStore.Save(file.Document, file.Revisions, path);
        UserVersion(path).Should().Be(5);
    }
}
