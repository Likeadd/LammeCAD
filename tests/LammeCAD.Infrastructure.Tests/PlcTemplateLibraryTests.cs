using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.Infrastructure.Plc;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

public sealed class PlcTemplateLibraryTests
{
    private static string Json(string family, string key = "gen.di16", string type = "DI") => $$"""
        { "format": "lammecad-plc/1", "family": "{{family}}", "manufacturer": "Générique",
          "modules": [ { "key": "{{key}}", "name": "carte", "blocks": [ { "type": "{{type}}", "count": 16 } ] } ] }
        """;

    [Fact]
    public void Missing_or_empty_directory_gives_empty_library()
    {
        using var dir = new TempDir();
        PlcTemplateLibrary.Load(Path.Combine(dir.Path, "absent")).Files.Should().BeEmpty();
        var lib = PlcTemplateLibrary.Load(dir.Path);
        lib.Files.Should().BeEmpty();
        lib.Errors.Should().BeEmpty();
        lib.Search().Should().BeEmpty();
        lib.Families.Should().BeEmpty();
    }

    [Fact]
    public void Bad_files_are_reported_per_file_without_blocking_the_others()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.json"), Json("Alpha"));
        File.WriteAllText(dir.File("b.json"), "{ tronqué");
        File.WriteAllText(dir.File("c.json"), Json("Gamma", type: "7"));
        File.WriteAllText(dir.File("d.json"), Json("Alpha").Replace("lammecad-plc/1", "lammecad-plc/9", StringComparison.Ordinal));
        File.WriteAllText(dir.File("e.txt"), "ignoré");
        using var locked = new FileStream(dir.File("f.json"), FileMode.Create, FileAccess.Write, FileShare.None); // en cours d'écriture
        var lib = PlcTemplateLibrary.Load(dir.Path);
        lib.Files.Should().ContainSingle().Which.Family.Should().Be("Alpha");
        lib.Errors.Select(e => e.File).Should().BeEquivalentTo("b.json", "c.json", "d.json", "f.json");
        lib.Errors.Should().OnlyContain(e => e.Message.Length > 0);
    }

    [Fact]
    public void Search_by_family_and_io_type()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.json"), Json("Alpha", "a.di", "DI"));
        File.WriteAllText(dir.File("b.json"), Json("Beta", "b.do", "DO"));
        File.WriteAllText(dir.File("c.json"), Json("Beta", "b.ai", "AI"));
        var lib = PlcTemplateLibrary.Load(dir.Path);
        lib.Errors.Should().BeEmpty();
        lib.Families.Should().Equal("Alpha", "Beta");
        lib.Search("beta").Select(m => m.Module.Key).Should().Equal("b.do", "b.ai");
        lib.Search(type: IoType.DI).Select(m => m.Module.Key).Should().Equal("a.di");
        lib.Search("Beta", IoType.AI).Should().ContainSingle().Which.File.Should().Be("c.json");
        lib.Search("Zeta").Should().BeEmpty();
        lib.FindFamily("ALPHA")!.Find("a.di").Should().NotBeNull();
        lib.FindFamily("nope").Should().BeNull();
    }

    [Fact]
    public void Shipped_assets_plc_templates_load_without_error()
    {
        var root = AppContext.BaseDirectory;
        string? assets = null;
        for (var d = new DirectoryInfo(root); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "assets", "plc"))) { assets = Path.Combine(d.FullName, "assets", "plc"); break; }
        if (assets == null) return; // dossier pas (encore) livré

        var lib = PlcTemplateLibrary.Load(assets);
        lib.Errors.Should().BeEmpty("chaque modèle livré doit se charger");
        foreach (var f in lib.Files)
        {
            var again = PlcTemplateJson.Parse(PlcTemplateJson.Write(f));
            again.Modules.Should().Equal(f.Modules);
            f.Modules.Should().NotBeEmpty();
        }
    }
}
