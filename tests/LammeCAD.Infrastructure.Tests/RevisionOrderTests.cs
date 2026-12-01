using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>L'ordre de relecture des révisions suit leur création, jamais leur identifiant (Guid aléatoire).</summary>
[Collection("revision-limits")]
public class RevisionOrderTests
{
    private sealed class Clock : IClock
    {
        private int _n;
        public DateTimeOffset UtcNow => new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(_n++);
    }

    private static (ProjectDocument Doc, RevisionLog Log) Make(int count)
    {
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        var svc = new RevisionService(doc, log, new Clock(), () => "");
        for (int i = 1; i <= count; i++) svc.Create("R" + i, "");
        return (doc, log);
    }

    private static void Exec(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string[] Names(string path) =>
        ProjectStore.OpenProject(path).Revisions.Entries.Select(e => e.Info.Name).ToArray();

    [Fact]
    public void A_revision_created_later_is_read_after_an_earlier_one_whatever_its_id()
    {
        using var t = new TempDir();
        var (doc, log) = Make(3);
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        // identifiants forcés à l'inverse de l'ordre de création
        Exec(path, "UPDATE revisions SET id='ffffffff-0000-0000-0000-000000000000' WHERE name='R1';" +
                   "UPDATE revisions SET id='80000000-0000-0000-0000-000000000000' WHERE name='R2';" +
                   "UPDATE revisions SET id='00000000-0000-0000-0000-000000000001' WHERE name='R3';");
        Names(path).Should().Equal("R1", "R2", "R3");
    }

    [Fact]
    public void A_p9_file_without_extra_column_opens_with_a_stable_order_even_on_equal_dates()
    {
        using var t = new TempDir();
        var (doc, log) = Make(2);
        var path = t.File("p.vcad");
        ProjectStore.Save(doc, log, path);
        // dates égales : le départage est l'ordre d'insertion (rowid), pas l'identifiant
        Exec(path, "UPDATE revisions SET created_utc='2026-01-01T00:00:00.0000000Z'; " +
                   "UPDATE revisions SET id='ffffffff-0000-0000-0000-000000000000' WHERE name='R1';" +
                   "UPDATE revisions SET id='00000000-0000-0000-0000-000000000001' WHERE name='R2';");
        var first = Names(path);
        for (int i = 0; i < 5; i++) Names(path).Should().Equal(first);
        first.Should().BeEquivalentTo(new[] { "R1", "R2" });
    }
}
