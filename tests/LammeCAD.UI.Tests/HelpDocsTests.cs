using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Help;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class HelpDocsTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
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
        if (Environment.GetEnvironmentVariable("LAMMECAD_REGEN_DOCS") == "1") File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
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
        foreach (var lang in Languages)
            foreach (var f in Directory.GetFiles(Path.Combine(Root(), "docs", "user", lang), "*.md"))
                foreach (Match m in idPattern.Matches(File.ReadAllText(f)))
                {
                    var id = m.Groups[1].Value;
                    if (id.EndsWith(".md", StringComparison.Ordinal) || id.EndsWith(".vcad", StringComparison.Ordinal)) continue;
                    if (reg.Find(id) == null && !notAvailable.Contains(id)) missing.Add($"{lang}/{Path.GetFileName(f)}: {id}");
                }
        missing.Should().BeEmpty("ids cités absents du registre");
    }

    private static readonly string[] Languages = { "fr", "en", "de", "es" };

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("es")]
    public void E5_translated_docs_have_same_files_and_command_ids_as_french(string lang)
    {
        var idPattern = new Regex(@"`([a-z]+(?:\.[a-z0-9-]+)+)`");
        var fr = Directory.GetFiles(DocsDir, "*.md").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var dir = Path.Combine(Root(), "docs", "user", lang);
        var tr = Directory.GetFiles(dir, "*.md").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        tr.Should().Equal(fr, $"docs/user/{lang} doit contenir les mêmes pages que docs/user/fr");
        if (lang == "en") return; // l'anglais (P26) a ses propres écarts de rédaction ; seuls les fichiers sont comparés
        foreach (var name in fr)
        {
            static HashSet<string> Ids(string path, Regex rx) => rx.Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value).ToHashSet();
            var expected = Ids(Path.Combine(DocsDir, name!), idPattern);
            var actual = Ids(Path.Combine(dir, name!), idPattern);
            actual.Should().BeEquivalentTo(expected, $"{lang}/{name} : identifiants identiques à la version française");
        }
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
        ui.Messages[^1].Should().StartWith("info: LammeCAD ").And.Contain("QuestPDF").And.Contain("à vérifier avant diffusion commerciale");
        ui.Messages[^1].Should().NotContain("{0}");

        vm.Registry.Execute("help.license.info").Should().BeTrue();
        ui.Messages[^1].Should().Contain("QuestPDF").And.Contain("1 M USD").And.Contain("propriétaire");

        vm.Registry.Execute("help.shortcuts.show").Should().BeTrue();
        ui.Messages[^1].Should().Contain("Enregistrer : Ctrl+S");
    }

    [Fact]
    public void About_opens_the_third_party_notices_shipped_next_to_the_application()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        File.Exists(vm.ThirdPartyNoticesPath).Should().BeTrue("THIRD-PARTY-NOTICES.txt est copié à côté de l'exécutable");
        vm.Registry.Execute("help.about").Should().BeTrue();
        ui.OpenedDocuments.Should().BeEmpty();
        ui.AboutLicenses!.Invoke();
        ui.OpenedDocuments.Should().Equal(vm.ThirdPartyNoticesPath);

        vm.ThirdPartyNoticesPath = Path.Combine(rig.Root, "absent.txt");
        vm.DocsDirectory = DocsDir;
        vm.Registry.Execute("help.license.thirdparty").Should().BeTrue();
        ui.OpenedDocuments[^1].Should().EndWith("licences.md", "à défaut du fichier, la page de la documentation");
    }

    [Fact]
    public void About_window_shows_the_licences_button_which_keeps_the_window_open() => StaHost.Run(() =>
    {
        int opened = 0;
        var w = new MessageWindow("LammeCAD", "LammeCAD", MessageButtons.Ok, MessageKind.Info, ("Licences", () => opened++)) { ShowActivated = false };
        w.Show();
        try
        {
            static IEnumerable<System.Windows.Controls.Button> Buttons(System.Windows.DependencyObject d) => System.Windows.LogicalTreeHelper.GetChildren(d).OfType<System.Windows.DependencyObject>()
                .SelectMany(c => c is System.Windows.Controls.Button b ? [b] : Buttons(c));
            var buttons = Buttons(w).ToList();
            buttons.Should().HaveCount(2);
            buttons.Single(b => Equals(b.Content, "Licences")).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            opened.Should().Be(1);
            w.IsVisible.Should().BeTrue();
        }
        finally { w.Close(); }
        return 0;
    });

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

    [Fact]
    public void The_event_log_keeps_the_journal_lines_and_opens_from_the_help_menu()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Log("message témoin du journal");
        vm.Registry.Execute("help.log.open").Should().BeTrue();
        var path = ui.OpenedDocuments.Should().ContainSingle().Which;
        path.Should().Be(Path.Combine(rig.Settings, "events.log"));
        using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        new StreamReader(read).ReadToEnd().Should().Contain("  message témoin du journal");

        var noLog = new MainViewModel(new MainViewModelOptions { Ui = ui, UiSettingsDirectory = rig.Settings });
        noLog.EventLog.Should().BeNull();
        noLog.Registry.Execute("help.log.open");
        ui.Messages[^1].Should().StartWith("warn: ");
        ui.OpenedDocuments.Should().HaveCount(1);
    }

    [Fact]
    public void Default_docs_follow_the_ui_language_and_fall_back_to_french()
    {
        var root = Path.Combine(Path.GetTempPath(), "lammecad-docs-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var l in new[] { "fr", "de" })
            {
                Directory.CreateDirectory(Path.Combine(root, "docs", "user", l));
                File.WriteAllText(Path.Combine(root, "docs", "user", l, "index.md"), "#");
            }
            LammeCAD.UI.ViewModels.MainViewModel.DefaultDocsDirectory(root, "de").Should().Be(Path.Combine(root, "docs", "user", "de"));
            LammeCAD.UI.ViewModels.MainViewModel.DefaultDocsDirectory(root, "es").Should().Be(Path.Combine(root, "docs", "user", "fr"));
        }
        finally { Directory.Delete(root, true); }
    }
}
