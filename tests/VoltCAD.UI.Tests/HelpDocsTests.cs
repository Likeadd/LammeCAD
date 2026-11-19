using System.Text.RegularExpressions;
using FluentAssertions;
using VoltCAD.Application.Help;
using Xunit;

namespace VoltCAD.UI.Tests;

public class HelpDocsTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "VoltCAD.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("racine de la solution introuvable");
    }

    private static string DocsDir => Path.Combine(Root(), "docs", "user", "fr");
    private static string Norm(string s) => s.Replace("\r\n", "\n");

    [Fact]
    public void E1_raccourcis_md_equals_generator_output()
    {
        using var rig = new Rig();
        var expected = ShortcutsDoc.Generate(rig.Vm().Registry);
        var path = Path.Combine(DocsDir, "raccourcis.md");
        if (Environment.GetEnvironmentVariable("VOLTCAD_REGEN_DOCS") == "1") File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
        Norm(File.ReadAllText(path)).Should().Be(expected);
    }

    [Fact]
    public void E3_every_command_id_cited_in_the_user_docs_exists_in_the_registry()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        var idPattern = new Regex(@"`([a-z]+(?:\.[a-z0-9-]+)+)`");
        // Ids déclarés « à faire » dans PARITY.md : les pages peuvent les citer pour dire qu'ils ne sont pas disponibles.
        var notAvailable = Regex.Matches(File.ReadAllText(Path.Combine(Root(), "docs", "PARITY.md")), @"\|\s*`([a-z0-9.-]+)`\s*\|[^|]*\|\s*à faire\s*\|")
            .Select(m => m.Groups[1].Value).ToHashSet();
        var missing = new List<string>();
        foreach (var f in Directory.GetFiles(DocsDir, "*.md"))
            foreach (Match m in idPattern.Matches(File.ReadAllText(f)))
            {
                var id = m.Groups[1].Value;
                if (id.EndsWith(".md", StringComparison.Ordinal) || id.EndsWith(".vcad", StringComparison.Ordinal)) continue;
                if (reg.Find(id) == null && !notAvailable.Contains(id)) missing.Add($"{Path.GetFileName(f)}: {id}");
            }
        missing.Should().BeEmpty("ids cités absents du registre");
    }

    [Fact]
    public void E4_no_broken_relative_link_in_user_docs()
    {
        var docs = Path.Combine(Root(), "docs");
        var link = new Regex(@"\]\(([^)\s]+)\)");
        foreach (var f in Directory.GetFiles(Path.Combine(docs, "user"), "*.md", SearchOption.AllDirectories))
            foreach (Match m in link.Matches(File.ReadAllText(f)))
            {
                var target = m.Groups[1].Value;
                if (Regex.IsMatch(target, @"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase) || target.StartsWith('#')) continue;
                var path = target.Split('#')[0];
                File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(f)!, path))).Should().BeTrue($"{Path.GetFileName(f)} : lien cassé {target}");
            }
    }

    [Fact]
    public void Help_commands_are_registered_and_show_the_expected_information()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        foreach (var id in new[] { "help.docs.open", "help.shortcuts.show", "help.license.info", "help.about" })
            vm.Registry.Find(id).Should().NotBeNull(id);

        vm.Registry.Execute("help.about").Should().BeTrue();
        ui.Messages[^1].Should().StartWith("info: VoltCAD ").And.Contain("QuestPDF").And.Contain("à vérifier avant diffusion commerciale");
        ui.Messages[^1].Should().NotContain("{0}");

        vm.Registry.Execute("help.license.info").Should().BeTrue();
        ui.Messages[^1].Should().Contain("QuestPDF").And.Contain("1 M USD").And.Contain("n'est pas définie");

        vm.Registry.Execute("help.shortcuts.show").Should().BeTrue();
        ui.Messages[^1].Should().Contain("Enregistrer : Ctrl+S");
    }

    [Fact]
    public void Docs_open_launches_index_when_present_and_warns_when_missing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.DocsDirectory = Path.Combine(rig.Root, "nodocs");
        vm.Registry.Execute("help.docs.open");
        ui.OpenedDocuments.Should().BeEmpty();
        ui.Messages[^1].Should().StartWith("warn: Documentation introuvable");

        vm.DocsDirectory = DocsDir;
        vm.Registry.Execute("help.docs.open");
        ui.OpenedDocuments.Should().ContainSingle().Which.Should().EndWith("index.md");
    }
}
