using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec P12 § 6 : <c>Wire.Color</c> (champ ajouté) — anciens fichiers relus sans le champ, aller-retour, entrée non fiable refusée.</summary>
public class WireColorPersistenceTests
{
    private static (ProjectDocument Doc, Wire Red, Wire Plain) Doc()
    {
        var doc = ProjectDocument.CreateNew("C");
        var folio = doc.Folios.First().Id;
        var red = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(0, 0), new Point2(10, 0)), Color = "RD" };
        var plain = new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(0, 10), new Point2(10, 10)) };
        using var tx = doc.Begin("w");
        tx.Add(red);
        tx.Add(plain);
        tx.Commit();
        return (doc, red, plain);
    }

    private static int Exec(string path, string sql)
    {
        SqliteConnection.ClearAllPools();
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Color_round_trips_and_an_old_file_without_the_field_reads_an_empty_color()
    {
        using var t = new TempDir();
        var (doc, red, plain) = Doc();
        var path = t.File("c.vcad");
        ProjectStore.Save(doc, path);
        ProjectStore.Open(path).Get<Wire>(red.Id)!.Color.Should().Be("RD");

        // fichier écrit avant P12 : aucune propriété « Color » dans le JSON des fils
        Exec(path, "UPDATE entities SET json = replace(replace(json, ',\"Color\":\"RD\"', ''), ',\"Color\":\"\"', '') WHERE kind = 'wire'").Should().Be(2);
        var old = ProjectStore.Open(path);
        old.Get<Wire>(red.Id)!.Color.Should().Be("");
        old.Get<Wire>(plain.Id)!.Should().Be(plain);
        ProjectStore.Save(old, path);
        ProjectStore.Open(path).Get<Wire>(plain.Id)!.Should().Be(plain);
    }

    [Fact]
    public void Unknown_or_null_color_in_a_file_is_refused_at_opening()
    {
        using var t = new TempDir();
        var (doc, _, _) = Doc();
        var path = t.File("bad.vcad");
        ProjectStore.Save(doc, path);
        Exec(path, "UPDATE entities SET json = replace(json, '\"Color\":\"RD\"', '\"Color\":\"PURPLE\"') WHERE kind = 'wire'").Should().Be(2);
        var open = () => ProjectStore.Open(path);
        open.Should().Throw<ProjectCorruptedException>();
        Exec(path, "UPDATE entities SET json = replace(json, '\"Color\":\"PURPLE\"', '\"Color\":null') WHERE kind = 'wire'");
        open.Should().Throw<ProjectCorruptedException>();
    }
}
