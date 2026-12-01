using System.Text.Json;
using FluentAssertions;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Libraries;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Fichiers de symboles L5-a : construction de la bibliothèque complète et champ « source ».</summary>
public class SymbolAssetsTests
{
    private static readonly string[] NewFiles =
    {
        "symbols/iec/meas_a.json", "symbols/iec/safe_a.json", "symbols/iec/conn_a.json",
        "symbols/ansi/meas_a.json", "symbols/ansi/sens_a.json", "symbols/ansi/term_a.json", "symbols/ansi/elec_a.json",
    };

    private static string? FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        return d?.FullName;
    }

    private static IEnumerable<JsonElement> Symbols(string file)
    {
        var doc = JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.GetProperty("symbols").EnumerateArray().ToList();
    }

    [Fact]
    public void All_repository_symbol_files_build_into_one_library_with_unique_keys()
    {
        var root = FindRepoRoot();
        root.Should().NotBeNull("LammeCAD.slnx doit être trouvé en remontant depuis le dossier de sortie");
        var assets = Path.Combine(root!, "assets");
        using var t = new TempDir();
        var vlib = t.File("assets.vlib");

        int count = LibraryBuilder.Build(assets, vlib);

        var cat = new SqliteSymbolCatalog(vlib);
        cat.Count.Should().Be(count);
        SymbolValidator.ValidateLibrary(cat.All).Should().BeEmpty("clés uniques et géométrie valide sur toute la bibliothèque");

        var keys = NewFiles.SelectMany(f => Symbols(Path.Combine(assets, f))).Select(s => s.GetProperty("key").GetString()!).ToList();
        keys.Should().HaveCount(63);
        foreach (var k in keys) cat.Find(k).Should().NotBeNull($"{k} doit être dans la bibliothèque");
    }

    [Fact]
    public void Every_new_symbol_declares_a_non_empty_source()
    {
        var root = FindRepoRoot()!;
        var missing = new List<string>();
        foreach (var f in NewFiles)
            foreach (var s in Symbols(Path.Combine(root, "assets", f)))
            {
                var key = s.GetProperty("key").GetString()!;
                if (!s.TryGetProperty("source", out var src) || src.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(src.GetString()))
                    missing.Add(key);
            }
        missing.Should().BeEmpty();
    }
}
