using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Spec 14 I10/A8 : champs <c>Jumper</c>, <c>Gender</c>, <c>MateId</c> optionnels — aller-retour et ancien fichier sans les champs.</summary>
public class TerminalFieldsPersistenceTests
{
    [Fact]
    public void Fields_round_trip_and_an_old_file_without_them_reads_the_defaults()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("C");
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X10", Kind = TerminalStripKind.Connector, Gender = ConnectorGender.Male, MateId = EntityId.New() };
        var term = new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = "1", Levels = ValueList.Of(new TerminalLevel { Jumper = "C1" }) };
        using (var tx = doc.Begin("x")) { tx.Add(strip); tx.Add(term); tx.Commit(); }
        var path = t.File("c.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        back.Get<TerminalStrip>(strip.Id).Should().Be(strip);
        back.Get<Terminal>(term.Id).Should().Be(term);

        // fichier écrit avant P13 : aucune de ces propriétés dans le JSON
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            c.CreateFunction("oldjson", (string s) => Regex.Replace(s, ",\"(Jumper|Gender|MateId)\":(\"[^\"]*\"|null|[0-9]+)", ""));
            using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE entities SET json = oldjson(json)";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT count(*) FROM entities WHERE json LIKE '%Jumper%' OR json LIKE '%MateId%'";
            ((long)cmd.ExecuteScalar()!).Should().Be(0);
        }
        var old = ProjectStore.Open(path);
        old.Get<TerminalStrip>(strip.Id).Should().Be(strip with { Gender = ConnectorGender.None, MateId = null });
        old.Get<Terminal>(term.Id)!.Levels[0].Jumper.Should().Be("");
    }
}
