using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Plugins;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public class PluginLoaderTests
{
    private static string Demo => Path.Combine(AppContext.BaseDirectory, "plugins");
    private static readonly IReadOnlyDictionary<string, string> NoApproval = new Dictionary<string, string>();

    private static string Manifest(string id = "x.p", string extra = "\"rules\": [\"rules.json\"]") =>
        "{ \"format\": \"lammecad-plugin/1\", \"id\": \"" + id + "\", \"name\": \"n\", \"version\": \"1\", " + extra + " }";

    private const string GoodRules = "{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } } ] }";

    private static string Plugin(TempDir t, string id, string manifest, string? rules = GoodRules, params (string Name, string Content)[] extra)
    {
        var d = Path.Combine(t.Path, id);
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "plugin.json"), manifest);
        if (rules != null) File.WriteAllText(Path.Combine(d, "rules.json"), rules);
        foreach (var (n, c) in extra) File.WriteAllText(Path.Combine(d, n), c);
        return d;
    }

    private static LoadedPlugin Single(string root, IReadOnlyDictionary<string, string>? approved = null, string? diag = null)
    {
        var (plugins, diags) = PluginLoader.Discover(root, approved ?? NoApproval);
        if (diag != null) diags.Select(d => d.Message).Should().Contain(m => m.Contains(diag, StringComparison.Ordinal), string.Join(" | ", diags.Select(d => d.Message)));
        return plugins.Single();
    }

    [Fact]
    public void G6_demo_plugin_pending_then_approved_gives_the_exact_findings_on_G1()
    {
        var pending = Single(Demo);
        pending.State.Should().Be(PluginState.PendingApproval);
        pending.Rules.Rules.Should().BeEmpty("seule une extension approuvée fournit des règles");
        pending.DeclaredRules.Should().Be(4);
        var approved = Single(Demo, new Dictionary<string, string> { ["demo.rules"] = pending.ContentSha256 });
        approved.State.Should().Be(PluginState.Approved);
        var rules = approved.Rules.ToRules("demo.rules");
        var ctx = new VerificationContext(VerificationFixtures.G1(), VerificationFixtures.Symbols(), LayoutKit.ArticleCatalog(),
            new LammeCAD.Domain.Potentials.PotentialEngine(VerificationFixtures.Symbols()).Compute(VerificationFixtures.G1().OfType<LammeCAD.Domain.Entities.FolioEntity>()), null, null, null, rules);
        var report = ProjectVerifier.Run(ctx, id => id.StartsWith("plugin.", StringComparison.Ordinal));
        report.Findings.Select(f => $"{f.Severity} {f.RuleId} {f.Detail}").Should().Equal(
            "Error plugin.demo.rules.section-range section = 1.5 hors de [2 ; 240]",
            "Warning plugin.demo.rules.tag-pattern tag = « K1 » ne respecte pas le motif",
            "Warning plugin.demo.rules.tag-pattern tag = « K1 » ne respecte pas le motif",
            "Warning plugin.demo.rules.unique-tag tag en double : K1",
            "Warning plugin.demo.rules.unique-tag tag en double : K1",
            "Info plugin.demo.rules.terminal-article article absent");
    }

    [Fact]
    public void A_plugin_modified_by_one_byte_becomes_Changed_and_provides_no_rule()
    {
        using var t = new TempDir();
        var dir = Plugin(t, "x.p", Manifest());
        var hash = Single(t.Path).ContentSha256;
        var approved = new Dictionary<string, string> { ["x.p"] = hash };
        Single(t.Path, approved).State.Should().Be(PluginState.Approved);
        File.AppendAllText(Path.Combine(dir, "rules.json"), " ");
        var changed = Single(t.Path, approved, "modifiée depuis son approbation");
        changed.State.Should().Be(PluginState.Changed);
        changed.Rules.Rules.Should().BeEmpty();
        changed.ContentSha256.Should().NotBe(hash);
    }

    [Fact]
    public void The_hash_covers_names_and_bytes_in_ordinal_order()
    {
        var a = PluginLoader.Hash(new Dictionary<string, byte[]> { ["b.json"] = new byte[] { 2 }, ["a.json"] = new byte[] { 1 } });
        var b = PluginLoader.Hash(new Dictionary<string, byte[]> { ["a.json"] = new byte[] { 1 }, ["b.json"] = new byte[] { 2 } });
        a.Should().Be(b).And.MatchRegex("^[0-9a-f]{64}$");
        PluginLoader.Hash(new Dictionary<string, byte[]> { ["a.json"] = new byte[] { 1 }, ["c.json"] = new byte[] { 2 } }).Should().NotBe(a);
    }

    [Theory]
    [InlineData("\"rules\": [\"..\\\\x.json\"]", "nom de fichier de règles invalide")]
    [InlineData("\"rules\": [\"C:\\\\x.json\"]", "nom de fichier de règles invalide")]
    [InlineData("\"rules\": [\"absent.json\"]", "introuvable")]
    public void Unsafe_or_missing_referenced_files_make_the_plugin_invalid(string extra, string message)
    {
        using var t = new TempDir();
        Plugin(t, "x.p", Manifest("x.p", extra));
        Single(t.Path, null, message).State.Should().Be(PluginState.Invalid);
    }

    [Fact]
    public void Folder_name_must_equal_the_identifier_and_duplicate_keys_are_refused()
    {
        using var t = new TempDir();
        Plugin(t, "autre.nom", Manifest("x.p"));
        Single(t.Path, null, "diffère du nom du dossier").State.Should().Be(PluginState.Invalid);
        using var t2 = new TempDir();
        Plugin(t2, "x.p", Manifest("x.p").Replace("\"name\"", "\"id\": \"x.p\", \"name\""));
        Single(t2.Path).State.Should().Be(PluginState.Invalid);
    }

    [Fact]
    public void Rules_files_over_one_mebibyte_are_refused_by_size_before_reading()
    {
        using var t = new TempDir();
        var dir = Plugin(t, "x.p", Manifest(), rules: null);
        using (var f = File.Create(Path.Combine(dir, "rules.json"))) f.SetLength((1024 * 1024) + 1);
        Single(t.Path, null, "plus de 1024 Kio").State.Should().Be(PluginState.Invalid);
    }

    [Theory]
    [InlineData("{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"r\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"pattern\", \"pattern\": \"(\" } } ] }", "motif refusé")]
    [InlineData("{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"r\", \"source\": \"Issues\", \"field\": \"kind\", \"check\": { \"kind\": \"required\" } } ] }", "source Issues")]
    [InlineData("{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"r\", \"source\": \"Components\", \"field\": \"nope\", \"check\": { \"kind\": \"required\" } } ] }", "champ inconnu")]
    [InlineData("{ \"format\": \"lammecad-rules/1\", \"rules\": [ { \"id\": \"r\", \"id\": \"s\", \"source\": \"Components\", \"field\": \"tag\", \"check\": { \"kind\": \"required\" } } ] }", "illisibles")]
    public void An_invalid_rule_invalidates_the_whole_plugin_with_its_message(string rules, string message)
    {
        using var t = new TempDir();
        Plugin(t, "x.p", Manifest(), rules);
        Single(t.Path, null, message).State.Should().Be(PluginState.Invalid);
    }

    [Fact]
    public void A_junction_is_refused_as_plugin_folder()
    {
        using var t = new TempDir();
        using var target = new TempDir();
        Directory.CreateDirectory(Path.Combine(target.Path, "x.p"));
        File.WriteAllText(Path.Combine(target.Path, "x.p", "plugin.json"), Manifest());
        File.WriteAllText(Path.Combine(target.Path, "x.p", "rules.json"), GoodRules);
        var link = Path.Combine(t.Path, "x.p");
        if (!TryJunction(link, Path.Combine(target.Path, "x.p"))) return;   // jonction impossible sur ce système
        try { Single(t.Path, null, "point d'analyse").State.Should().Be(PluginState.Invalid); }
        finally { Directory.Delete(link); }
    }

    private static bool TryJunction(string link, string target)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
            p!.WaitForExit();
            return p.ExitCode == 0 && Directory.Exists(link);
        }
        catch (Exception) { return false; }
    }

    [Fact]
    public void Executable_files_are_ignored_and_reported_and_no_assembly_is_loaded()
    {
        using var t = new TempDir();
        Plugin(t, "x.p", Manifest(), GoodRules, ("evil.dll", "MZ pas un assembly"), ("run.ps1", "calc"), ("notes.txt", "x"));
        var before = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.FullName).ToHashSet();
        var (plugins, diags) = PluginLoader.Discover(t.Path, NoApproval);
        plugins.Single().State.Should().Be(PluginState.PendingApproval);
        diags.Where(d => d.Message == PluginLoader.ExecutableWarning).Select(d => d.Path).Should().BeEquivalentTo("x.p/evil.dll", "x.p/run.ps1");
        diags.Should().Contain(d => d.Path == "x.p/notes.txt" && d.Severity == Severity.Info);
        AppDomain.CurrentDomain.GetAssemblies().Where(a => !before.Contains(a.FullName)).Where(a => a.IsDynamic == false && (a.Location.StartsWith(t.Path, StringComparison.OrdinalIgnoreCase) || a.GetName().Name == "evil"))
            .Should().BeEmpty("aucune assembly d'extension chargée");
    }

    [Fact]
    public void A_plugin_without_rules_or_exports_loads_with_an_information_diagnostic()
    {
        using var t = new TempDir();
        Plugin(t, "x.p", Manifest("x.p", "\"description\": \"vide\""), rules: null);
        Single(t.Path, null, "sans règles ni exports").State.Should().Be(PluginState.PendingApproval);
    }

    [Fact]
    public void Missing_root_gives_nothing_and_an_approval_without_folder_loads_nothing()
    {
        var (p, d) = PluginLoader.Discover(Path.Combine(Path.GetTempPath(), "lammecad-absent-" + Guid.NewGuid().ToString("N")), NoApproval);
        p.Should().BeEmpty();
        d.Should().BeEmpty();
        using var t = new TempDir();
        PluginLoader.Discover(t.Path, new Dictionary<string, string> { ["x.p"] = "abc" }).Plugins.Should().BeEmpty();
    }

    [Fact]
    public void Export_runs_through_the_existing_writers()
    {
        using var t = new TempDir();
        var report = "{ \"format\": \"lammecad-report/1\", \"key\": \"comp\", \"title\": \"Composants\", \"source\": \"Components\", \"columns\": [ { \"field\": \"tag\" } ] }";
        Plugin(t, "x.p", Manifest("x.p", "\"rules\": [], \"exports\": [ { \"id\": \"comp-csv\", \"title\": \"Composants\", \"report\": \"comp.json\", \"formats\": [\"csv\", \"json\"] } ]"), null, ("comp.json", report));
        var first = Single(t.Path);
        var p = Single(t.Path, new Dictionary<string, string> { ["x.p"] = first.ContentSha256 });
        var es = VerificationFixtures.G1();
        var csv = Path.Combine(t.Path, "o.csv");
        PluginExports.Run(p, "comp-csv", es, VerificationFixtures.Symbols(), null, null, "csv", csv);
        File.ReadAllText(csv).Should().Contain("K1").And.Contain("Q1");
        var json = Path.Combine(t.Path, "o.json");
        PluginExports.Run(p, "comp-csv", es, VerificationFixtures.Symbols(), null, null, "json", json);
        File.ReadAllText(json).Should().Contain("lammecad-table/1");
        FluentActions.Invoking(() => PluginExports.Run(p, "comp-csv", es, VerificationFixtures.Symbols(), null, null, "pdf", Path.Combine(t.Path, "o.pdf"))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PluginExports.Run(first, "comp-csv", es, VerificationFixtures.Symbols(), null, null, "csv", csv)).Should().Throw<InvalidOperationException>();
    }
}
