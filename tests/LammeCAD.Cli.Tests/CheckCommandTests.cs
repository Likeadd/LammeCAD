using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Cli.Tests;

[Collection("cli")]
public class CheckCommandTests
{
    private static string Ref(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "references", name));

    [Fact]
    public void G5_check_json_on_G1_exits_1_and_matches_the_reference_byte_for_byte()
    {
        using var w = new Workspace();
        var r = w.Run("check", "g1.vcad", "--format", "json", "--symbols", w.Symbols);
        r.Code.Should().Be(1);
        r.Err.Should().BeEmpty();
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "LammeCAD.slnx"))) root = root.Parent;
            File.WriteAllText(Path.Combine(root!.FullName, "tests", "LammeCAD.Cli.Tests", "references", "g1-check.json"), r.Out, new System.Text.UTF8Encoding(false));
        }
        r.Out.Should().Be(Ref("g1-check.json"));
    }

    [Fact]
    public void Fail_on_never_exits_0_and_fail_on_levels_follow_the_worst_severity()
    {
        using var w = new Workspace();
        w.Run("check", "g1.vcad", "--fail-on", "never", "--symbols", w.Symbols).Code.Should().Be(0);
        w.Run("check", "g1.vcad", "--fail-on", "error", "--symbols", w.Symbols, "--rules", "cable.no-cores").Code.Should().Be(0);
        w.Run("check", "g1.vcad", "--fail-on", "warning", "--symbols", w.Symbols, "--rules", "cable.no-cores").Code.Should().Be(1);
        w.Run("check", "g1.vcad", "--fail-on", "info", "--symbols", w.Symbols, "--rules", "device.no-article").Code.Should().Be(1);
    }

    [Fact]
    public void Text_output_lists_findings_summary_disclaimers_and_skipped_rules()
    {
        using var w = new Workspace();
        var r = w.Run("check", "g1.vcad", "--symbols", w.Symbols);
        r.Code.Should().Be(1);
        r.Out.Should().Contain("Erreur\tpotential.short-circuit\t").And.Contain("Résumé : 4 erreur(s), 5 avertissement(s), 2 information(s)")
            .And.Contain("Avertissement : Contrôle géométrique indicatif").And.Contain("catalogue d'articles absent");
    }

    [Fact]
    public void A_project_without_findings_exits_0()
    {
        using var w = new Workspace();
        w.Save("vide.vcad", new Entity[] { new ProjectInfo { Id = VerificationFixtures.Id(1) }, new Folio { Id = VerificationFixtures.Id(2) } });
        w.Run("check", "vide.vcad", "--symbols", w.Symbols).Code.Should().Be(0);
    }

    [Fact]
    public void Control_characters_from_the_file_never_reach_the_terminal()
    {
        using var w = new Workspace();
        var es = VerificationFixtures.G1();
        var i = es.FindIndex(e => e is Cable);
        es[i] = ((Cable)es[i]) with { Tag = "W\u001b[31mROUGE\u009b" };
        w.Save("esc.vcad", es);
        var text = w.Run("check", "esc.vcad", "--symbols", w.Symbols, "--rules", "cable.no-cores");
        text.Out.Should().Contain("W\uFFFD[31mROUGE\uFFFD").And.NotContain("\u001b").And.NotContain("\u009b");
        var json = w.Run("check", "esc.vcad", "--symbols", w.Symbols, "--rules", "cable.no-cores", "--format", "json");
        json.Out.Should().Contain("\\u001B").And.NotContain("\u001b");
    }

    [Fact]
    public void Usage_errors_exit_2_with_a_message_on_stderr_only()
    {
        using var w = new Workspace();
        foreach (var args in new[]
        {
            new[] { "check" }, new[] { "check", "g1.vcad", "--bogus" }, new[] { "check", "g1.vcad", "--format", "xml" }, new[] { "check", "g1.vcad", "--fail-on", "x" },
            new[] { "check", "g1.vcad", "--rules", "inconnue.regle" }, new[] { "check", "a.vcad", "b.vcad" }, new[] { "nope" }, Array.Empty<string>(), new[] { "check", "g1.vcad", "--format" },
        })
        {
            var r = w.Run(args);
            r.Code.Should().Be(2, string.Join(' ', args));
            r.Out.Should().BeEmpty();
            r.Err.Should().Contain("lammecad :").And.Contain("Usage");
        }
    }

    [Fact]
    public void Unreadable_inputs_exit_3_and_incomplete_environment_exits_6()
    {
        using var w = new Workspace();
        var bytes = File.ReadAllBytes(w.P("g1.vcad"));
        File.WriteAllBytes(w.P("cut.vcad"), bytes.AsSpan(0, bytes.Length / 2).ToArray());
        File.WriteAllText(w.P("junk.vcad"), "pas une base");
        w.Run("check", "cut.vcad", "--symbols", w.Symbols).Code.Should().Be(3);
        w.Run("check", "junk.vcad", "--symbols", w.Symbols).Code.Should().Be(3);
        w.Run("check", "absent.vcad", "--symbols", w.Symbols).Code.Should().Be(3);
        w.Run("check", "g1.vcad", "--symbols", "pas-de-dossier").Code.Should().Be(6);
        w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--catalog", "absent.vlib").Code.Should().Be(6);
        File.WriteAllText(w.P("bad.vlib"), "x");
        w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--catalog", "bad.vlib").Code.Should().Be(6);
    }

    [Fact]
    public void A_locked_project_gives_a_warning_on_stderr_and_is_still_analysed()
    {
        using var w = new Workspace();
        using var lk = new FileStream(w.P("g1.vcad") + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        // le .lock existe déjà : l'invariant « aucun fichier nouveau » est vérifié après sa création
        var r = w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--format", "json");
        r.Err.Should().Contain("avertissement").And.Contain("dernière version enregistrée");
        r.Code.Should().Be(1);
    }

    [Fact]
    public void Plugins_flag_applies_declarative_rules_and_invalid_plugins_exit_5()
    {
        using var w = new Workspace();
        var src = Path.Combine(AppContext.BaseDirectory, "plugins");
        Directory.CreateDirectory(w.P("plugins"));
        var dst = Path.Combine(w.P("plugins"), "demo.rules");
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(Path.Combine(src, "demo.rules"))) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
        var r = w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--plugins", "plugins", "--format", "json", "--fail-on", "warning", "--rules", "plugin.demo.rules.tag-pattern");
        r.Code.Should().Be(1);
        r.Out.Should().Contain("plugin.demo.rules.tag-pattern");
        File.WriteAllText(Path.Combine(dst, "rules.json"), "{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"x\", \"source\": \"Issues\", \"field\": \"kind\", \"check\": { \"kind\": \"required\" } } ] }");
        var bad = w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--plugins", "plugins");
        bad.Code.Should().Be(5);
        bad.Out.Should().BeEmpty();
        w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--plugins", "absent").Code.Should().Be(5);
    }

    [Fact]
    public void Rules_option_limits_the_analysis_and_paths_with_spaces_and_accents_work()
    {
        using var w = new Workspace();
        File.Copy(w.P("g1.vcad"), w.P("projet é à.vcad"));
        var r = w.Run("check", "projet é à.vcad", "--symbols", w.Symbols, "--rules", "tag.duplicate-tag,cable.no-cores", "--format", "json");
        r.Out.Should().Contain("\"path\": \"projet é à.vcad\"").And.Contain("tag.duplicate-tag").And.NotContain("potential.short-circuit\",\n      \"severity\": \"error\",\n      \"module\": \"potential\",\n      \"subject\"");
    }

    [Fact]
    public void Help_and_version_exit_0_on_stdout()
    {
        using var w = new Workspace();
        var v = w.Run("--version");
        v.Code.Should().Be(0);
        v.Out.Should().StartWith("lammecad ");
        w.Run("--help").Out.Should().Contain("lammecad check");
        w.Run("check", "--help").Out.Should().Contain("--fail-on");
        w.Run("export", "--help").Code.Should().Be(0);
        w.Run("diff", "--help").Code.Should().Be(0);
    }

    [Fact]
    public void Check_export_xlsx_via_the_export_command_is_a_valid_workbook()
    {
        using var w = new Workspace();
        w.Run("export", "g1.vcad", "--check", "--out", "r.xlsx", "--symbols", w.Symbols).Code.Should().Be(0);
        using var wb = new XLWorkbook(w.P("r.xlsx"));
        wb.Worksheet(1).LastRowUsed()!.RowNumber().Should().Be(12);
    }
}
