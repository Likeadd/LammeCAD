using FluentAssertions;
using LammeCAD.Cli;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Plugins;
using Xunit;

namespace LammeCAD.Cli.Tests;

/// <summary>Non-régressions de la revue P9 : M1 (flux NTFS), m2 (bidirectionnel), m3, m4, m5. <c>Workspace.Run</c> vérifie l'invariant 8 (empreinte, taille, date).</summary>
[Collection("cli")]
public class ReviewP9Tests
{
    [Theory]
    [InlineData("g1.vcad:x.csv")] [InlineData("G1.VCAD:x.csv")] [InlineData("g3.vcad:flux")] [InlineData("r.csv:s")] [InlineData("g1.vcad::$DATA")]
    public void M1_alternate_data_stream_targets_exit_4_and_leave_the_project_untouched(string target)
    {
        using var w = new Workspace();
        var r = w.Run("export", "g1.vcad", "--check", "--out", target, "--format", "csv", "--force", "--symbols", w.Symbols);
        r.Code.Should().Be(4, target);
        File.Exists(w.P("r.csv")).Should().BeFalse("aucun fichier de base n'est créé par un flux");
        File.Exists(w.P("x.csv")).Should().BeFalse();
    }

    [Fact]
    public void M1_the_table_writer_itself_refuses_a_colon_in_the_file_name()
    {
        using var w = new Workspace();
        var act = () => LammeCAD.Infrastructure.Export.ExportFormats.WriteText(w.P("g1.vcad:x.csv"), "x");
        act.Should().Throw<IOException>();
    }

    [Fact]
    public void M1_a_normal_target_with_a_drive_letter_is_still_accepted()
    {
        using var w = new Workspace();
        w.Run("export", "g1.vcad", "--check", "--out", w.P("ok.csv"), "--symbols", w.Symbols).Code.Should().Be(0);
        File.Exists(w.P("ok.csv")).Should().BeTrue();
    }

    [Fact]
    public void M2_bidirectional_formatting_characters_and_lone_surrogates_are_neutralised()
    {
        var bad = new[] { 0x202E, 0x2066, 0x200F, 0x061C, 0x2028, 0x2029, 0x202A, 0x202C, 0x2069, 0x200E }.Select(c => ((char)c).ToString());
        var rlo = "Q1" + string.Concat(bad) + "x";
        var cleaned = CliText.Clean(rlo);
        cleaned.Should().Be("Q1" + new string(CliText.Replacement, 10) + "x");
        CliText.Clean("a\uD800b\uDC00c").Should().Be("a�b�c");
        CliText.Clean("emoji \U0001F600 é").Should().Be("emoji \U0001F600 é", "une paire de substitution valide est conservée");
        CliText.Clean("ثم ‪").Should().NotContain("‪");
    }

    [Fact]
    public void M3_an_unreadable_report_definition_exits_3_not_4()
    {
        using var w = new Workspace();
        File.WriteAllText(w.P("def.json"), "{}");
        using var locked = new FileStream(w.P("def.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        w.Run("export", "g1.vcad", "--report", "def.json", "--out", "x.csv", "--symbols", w.Symbols).Code.Should().Be(3);
        File.Exists(w.P("x.csv")).Should().BeFalse();
    }

    [Fact]
    public void M4_an_unknown_builtin_rule_is_a_usage_error_before_the_file_is_opened_while_plugin_ids_wait_for_the_extensions()
    {
        using var w = new Workspace();
        w.Run("check", "absent.vcad", "--rules", "bogus.rule").Code.Should().Be(2);
        w.Run("check", "g1.vcad", "--rules", "bogus.rule", "--symbols", w.Symbols).Code.Should().Be(2);
        w.Run("check", "absent.vcad", "--rules", "plugin.demo.x").Code.Should().Be(3, "les identifiants d'extension ne sont connus qu'après l'ouverture");
        w.Run("check", "g1.vcad", "--rules", "plugin.demo.x", "--symbols", w.Symbols).Code.Should().Be(2, "inconnu après chargement des extensions");
    }

    [Fact]
    public void M5_a_plugin_modified_between_the_two_discoveries_exits_5_instead_of_being_silently_skipped()
    {
        using var w = new Workspace();
        var src = Path.Combine(AppContext.BaseDirectory, "plugins", "demo.rules");
        var dst = Path.Combine(w.P("plugins"), "demo.rules");
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
        var real = CliCommon.Discover;
        int calls = 0;
        CliCommon.Discover = (root, approved) =>
        {
            var result = real(root, approved);
            if (++calls == 1) File.AppendAllText(Path.Combine(dst, "rules.json"), " ");   // modification concurrente entre les deux lectures
            return result;
        };
        try
        {
            var r = w.Run("check", "g1.vcad", "--symbols", w.Symbols, "--plugins", "plugins");
            r.Code.Should().Be(5);
            r.Err.Should().Contain("modifiée pendant la lecture");
            r.Out.Should().BeEmpty();
        }
        finally { CliCommon.Discover = real; }
    }
}
