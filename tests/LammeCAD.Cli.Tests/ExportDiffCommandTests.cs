using FluentAssertions;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Cli.Tests;

[Collection("cli")]
public class ExportCommandTests
{
    [Fact]
    public void G5_export_check_writes_then_refuses_to_overwrite_without_force()
    {
        using var w = new Workspace();
        w.Run("export", "g1.vcad", "--check", "--out", "r.xlsx", "--symbols", w.Symbols).Code.Should().Be(0);
        File.Exists(w.P("r.xlsx")).Should().BeTrue();
        var again = w.Run("export", "g1.vcad", "--check", "--out", "r.xlsx", "--symbols", w.Symbols);
        again.Code.Should().Be(4);
        again.Err.Should().Contain("--force");
        w.Run("export", "g1.vcad", "--check", "--out", "r.xlsx", "--force", "--symbols", w.Symbols).Code.Should().Be(0);
        Directory.GetFiles(w.Dir, "*.tmp").Should().BeEmpty();
    }

    [Theory]
    [InlineData("sortie.vcad")] [InlineData("sortie.VLIB")] [InlineData("g1.vcad")] [InlineData("G1.VCAD")] [InlineData("NUL")] [InlineData("con.csv")]
    [InlineData("\\\\.\\COM1")] [InlineData("\\\\?\\C:\\x.csv")] [InlineData("dossier-absent\\r.csv")] [InlineData("COM1.txt")]
    public void Forbidden_targets_exit_4_and_create_nothing(string target)
    {
        using var w = new Workspace();
        var before = Directory.GetFileSystemEntries(w.Dir).Length;
        var r = w.Run("export", "g1.vcad", "--check", "--out", target, "--format", "csv", "--symbols", w.Symbols);
        r.Code.Should().Be(4, target);
        Directory.GetFileSystemEntries(w.Dir).Length.Should().Be(before);
        Directory.Exists(w.P("dossier-absent")).Should().BeFalse("aucun dossier n'est créé");
    }

    [Fact]
    public void A_report_template_exports_to_csv_and_json_and_a_report_file_is_accepted()
    {
        using var w = new Workspace();
        w.Run("export", "g1.vcad", "--report", "components", "--out", "c.csv", "--symbols", w.Symbols).Code.Should().Be(0);
        File.ReadAllText(w.P("c.csv")).Should().Contain("K1");
        w.Run("export", "g1.vcad", "--report", "folios", "--out", "f.json", "--symbols", w.Symbols).Code.Should().Be(0);
        File.ReadAllText(w.P("f.json")).Should().Contain("lammecad-table/1");
        File.WriteAllText(w.P("def.json"), "{ \"format\": \"lammecad-report/1\", \"key\": \"c\", \"title\": \"C\", \"source\": \"Cables\", \"columns\": [ { \"field\": \"tag\" } ] }");
        w.Run("export", "g1.vcad", "--report", "def.json", "--out", "cab.csv", "--symbols", w.Symbols).Code.Should().Be(0);
        File.ReadAllText(w.P("cab.csv")).Should().Contain("W1");
        w.Run("export", "g1.vcad", "--report", "errors", "--out", "e.pdf", "--symbols", w.Symbols).Code.Should().Be(0);
    }

    [Fact]
    public void Usage_errors_exit_2()
    {
        using var w = new Workspace();
        w.Run("export", "g1.vcad", "--out", "x.csv").Code.Should().Be(2);
        w.Run("export", "g1.vcad", "--check", "--report", "bom", "--out", "x.csv").Code.Should().Be(2);
        w.Run("export", "g1.vcad", "--check").Code.Should().Be(2);
        w.Run("export", "g1.vcad", "--check", "--out", "x.unknown").Code.Should().Be(2);
        w.Run("export", "g1.vcad", "--report", "inconnu", "--out", "x.csv", "--symbols", w.Symbols).Code.Should().Be(2);
        w.Run("export", "g1.vcad", "--check", "--out", "x.csv", "--format", "dxf").Code.Should().Be(2);
    }
}

[Collection("cli")]
public class DiffCommandTests
{
    [Fact]
    public void G5_diff_of_G3_from_revision_R1_exits_1_and_matches_the_reference()
    {
        using var w = new Workspace();
        var r = w.Run("diff", "g3.vcad", "--from-revision", "R1", "--format", "json");
        r.Code.Should().Be(1);
        r.Out.Should().Be(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "references", "g3-diff.json")));
    }

    [Fact]
    public void Default_is_current_against_the_last_revision_by_name_or_id_and_text_output_is_readable()
    {
        using var w = new Workspace();
        var r = w.Run("diff", "g3.vcad");
        r.Code.Should().Be(1);
        r.Out.Should().Contain("De : révision « R1 »").And.Contain("+\tSymbolInstance\tQ2").And.Contain("-\tWire").And.Contain("~\tComponent\tK2\t").And.Contain("Tag")
            .And.Contain("Résumé : 1 ajoutée(s), 1 supprimée(s), 1 modifiée(s)");
        w.Run("diff", "g3.vcad", "--from-revision", RevisionFixtures.R1Id.ToString()).Code.Should().Be(1);
        w.Run("diff", "g3.vcad", "--from-revision", "r1", "--to-revision", "R1").Code.Should().Be(0);
    }

    [Fact]
    public void Two_files_are_compared_current_against_current_and_with_values_adds_entity_json()
    {
        using var w = new Workspace();
        w.Run("diff", "g1.vcad", "g1.vcad").Code.Should().Be(0);
        var r = w.Run("diff", "g1.vcad", "g3.vcad", "--format", "json", "--with-values");
        r.Code.Should().Be(1);
        r.Out.Should().Contain("\"kind\": \"file\"").And.Contain("\"before\"").And.Contain("\"after\"");
        w.Run("diff", "g1.vcad", "g3.vcad", "--format", "json").Out.Should().NotContain("\"before\"");
    }

    [Fact]
    public void Missing_or_corrupted_revisions_exit_3_and_bad_combinations_exit_2()
    {
        using var w = new Workspace();
        w.Run("diff", "g3.vcad", "--from-revision", "absente").Code.Should().Be(3);
        w.Run("diff", "g1.vcad").Code.Should().Be(3);   // aucune révision
        w.Run("diff", "g1.vcad", "g3.vcad", "--from-revision", "R1").Code.Should().Be(2);
        w.Run("diff").Code.Should().Be(2);
        w.Run("diff", "a", "b", "c").Code.Should().Be(2);
        w.Run("diff", "absent.vcad", "g1.vcad").Code.Should().Be(3);
    }
}
