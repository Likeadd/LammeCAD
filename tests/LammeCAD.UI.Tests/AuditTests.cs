using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Audit final P11 (spec 11-polish § 10) : G1 parité, G2 couches, tables normatives.</summary>
public class AuditTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("racine de la solution introuvable");
    }

    private sealed record ParityRow(int Line, string IdCell, string Status, string Note);

    /// <summary>Lignes à 5 colonnes de PARITY.md (commande, id, module, statut, test), hors en-têtes.</summary>
    private static List<ParityRow> ParityRows()
    {
        var rows = new List<ParityRow>();
        var lines = File.ReadAllLines(Path.Combine(Root(), "docs", "PARITY.md"));
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i].Trim();
            if (!l.StartsWith('|')) continue;
            var cells = l.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length != 5 || cells[3] == "Statut" || cells[3].StartsWith("---", StringComparison.Ordinal)) continue;
            rows.Add(new ParityRow(i + 1, cells[1], cells[3], cells[4]));
        }
        return rows;
    }

    /// <summary>Classe de test → contenus des fichiers qui la déclarent (tests/**, hors bin/obj).</summary>
    private static Dictionary<string, List<string>> TestClasses()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var sep = Path.DirectorySeparatorChar;
        foreach (var f in Directory.GetFiles(Path.Combine(Root(), "tests"), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{sep}bin{sep}", StringComparison.Ordinal) || f.Contains($"{sep}obj{sep}", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(text, @"\bclass\s+(\w+)"))
            {
                if (!map.TryGetValue(m.Groups[1].Value, out var list)) map[m.Groups[1].Value] = list = new List<string>();
                list.Add(text);
            }
        }
        return map;
    }

    [Fact]
    public void G1_parity_rows_are_consistent_with_the_tests_and_the_registry()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        var classes = TestClasses();
        var rows = ParityRows();
        var moduleLines = File.ReadAllLines(Path.Combine(Root(), "docs", "PARITY.md")).Count(l => Regex.IsMatch(l, @"\|\s*F-\d+\s*\|"));
        rows.Should().HaveCount(moduleLines, "toute ligne portant un module F-nn est lue").And.HaveCountGreaterThan(150);
        var errors = new List<string>();
        var allowed = new[] { "fait", "partiel", "à faire", "écart documenté" };
        foreach (var r in rows)
        {
            var at = $"PARITY.md l. {r.Line}";
            if (!allowed.Contains(r.Status)) { errors.Add($"{at} : statut inconnu « {r.Status} »"); continue; }

            var refs = Regex.Matches(r.Note, @"\b([A-Z]\w*Tests)(?:\.(\w+))?\b").ToList();
            foreach (var m in refs)
            {
                var cls = m.Groups[1].Value;
                if (!classes.TryGetValue(cls, out var files)) { errors.Add($"{at} : classe de test introuvable {cls}"); continue; }
                var method = m.Groups[2].Success ? m.Groups[2].Value : null;
                if (method != null && !files.Any(t => Regex.IsMatch(t, $@"\b(void|Task)\s+{Regex.Escape(method)}\s*\(")))
                    errors.Add($"{at} : test introuvable {cls}.{method}");
            }

            var id = Regex.Match(r.IdCell, "`([^`]+)`") is { Success: true } im ? im.Groups[1].Value : null;
            bool outsideRegistry = r.IdCell.StartsWith("(hors registre", StringComparison.Ordinal);
            switch (r.Status)
            {
                case "fait":
                    if (refs.Count == 0) errors.Add($"{at} : ligne « fait » sans test cité");
                    if (!outsideRegistry && (id == null || reg.Find(id) == null)) errors.Add($"{at} : « fait » mais id absent du registre ({r.IdCell})");
                    break;
                case "partiel":
                    if (r.Note.Length == 0) errors.Add($"{at} : ligne « partiel » sans lacune écrite");
                    if (!outsideRegistry && (id == null || reg.Find(id) == null)) errors.Add($"{at} : « partiel » mais id absent du registre ({r.IdCell})");
                    break;
                case "à faire":
                    if (!Regex.IsMatch(r.Note, @"^(hors v1|report)\b")) errors.Add($"{at} : ligne « à faire » non classée (hors v1 / report)");
                    if (id != null && reg.Find(id) != null) errors.Add($"{at} : « à faire » mais {id} est enregistré");
                    break;
            }
        }
        errors.Should().BeEmpty(string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void G1_parity_matrix_names_no_proprietary_product_or_format()
    {
        var text = File.ReadAllText(Path.Combine(Root(), "docs", "PARITY.md"));
        foreach (var word in new[] { "EPLAN", "AutoCAD", "SEE Electrical", "Zuken", "E3.series", "SolidWorks", "Elcad", "WSCAD", "DWG", ".dwg", "Caneco", "Ecodial" })
            text.Should().NotContainEquivalentOf(word);
    }

    private static readonly Dictionary<string, string[]> AllowedLayers = new()
    {
        ["Domain"] = Array.Empty<string>(),
        ["Application"] = new[] { "Domain" },
        ["Infrastructure"] = new[] { "Domain", "Application" },
        ["Rendering"] = new[] { "Domain", "Application" },
        ["Cli"] = new[] { "Domain", "Application", "Infrastructure" },
        ["UI"] = new[] { "Domain", "Application", "Infrastructure", "Rendering" },
    };

    [Fact]
    public void G2_layers_only_depend_downwards_in_project_references_and_source()
    {
        var src = Path.Combine(Root(), "src");
        var sep = Path.DirectorySeparatorChar;
        var errors = new List<string>();
        Directory.GetDirectories(src).Select(Path.GetFileName).Where(n => n!.StartsWith("LammeCAD.", StringComparison.Ordinal))
            .Select(n => n!["LammeCAD.".Length..]).Should().BeEquivalentTo(AllowedLayers.Keys, "tout projet de src/ est classé");
        foreach (var (layer, allowed) in AllowedLayers)
        {
            var dir = Path.Combine(src, "LammeCAD." + layer);
            var csproj = XDocument.Load(Path.Combine(dir, $"LammeCAD.{layer}.csproj"));
            foreach (var pr in csproj.Descendants("ProjectReference"))
            {
                var target = Path.GetFileNameWithoutExtension(pr.Attribute("Include")!.Value)["LammeCAD.".Length..];
                if (!allowed.Contains(target)) errors.Add($"{layer}.csproj référence {target}");
            }
            if (layer == "Domain" && csproj.Descendants("PackageReference").Any()) errors.Add("Domain référence un paquet NuGet");

            foreach (var f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains($"{sep}bin{sep}", StringComparison.Ordinal) || f.Contains($"{sep}obj{sep}", StringComparison.Ordinal)) continue;
                var text = File.ReadAllText(f);
                foreach (Match m in Regex.Matches(text, @"\bLammeCAD\.(Domain|Application|Infrastructure|Rendering|UI|Cli)\b"))
                    if (m.Groups[1].Value != layer && !allowed.Contains(m.Groups[1].Value))
                        errors.Add($"{Path.GetRelativePath(src, f)} : LammeCAD.{m.Groups[1].Value}");
                if (layer is "Domain" or "Application"
                    && Regex.IsMatch(text, @"^\s*using\s+(SkiaSharp|System\.Windows|Microsoft\.Data\.Sqlite|Dapper|ClosedXML|QuestPDF|netDxf)\b", RegexOptions.Multiline))
                    errors.Add($"{Path.GetRelativePath(src, f)} : dépendance technique dans {layer}");
            }
        }
        errors.Should().BeEmpty(string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void Normative_tables_carry_a_source_and_the_validation_warning()
    {
        var domain = Path.Combine(Root(), "src", "LammeCAD.Domain");
        var files = Directory.GetFiles(Path.Combine(domain, "Calc", "Tables"), "*.cs").ToList();
        files.Should().NotBeEmpty();
        files.AddRange(new[]
        {
            Path.Combine(domain, "Calc", "Selectivity.cs"),
            Path.Combine(domain, "Cables", "CableCheck.cs"),
            Path.Combine(domain, "Tagging", "TagSettings.cs"),
            Path.Combine(domain, "Verification", "BuiltInAdapters.cs"),
            Path.Combine(Root(), "src", "LammeCAD.Infrastructure", "Export", "DxfExport.cs"),
        });
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            text.Should().Contain("À VALIDER", Path.GetFileName(f));
            Regex.IsMatch(text, @"Source\s*=|source\s*:").Should().BeTrue($"{Path.GetFileName(f)} porte une source");
        }
    }
}
