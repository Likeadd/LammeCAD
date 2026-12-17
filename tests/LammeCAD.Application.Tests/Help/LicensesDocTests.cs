using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Help;
using Xunit;

namespace LammeCAD.Application.Tests.Help;

public class HelpDocGeneratorTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("racine de la solution introuvable");
    }

    private static string Norm(string s) => s.Replace("\r\n", "\n");

    private static string Props() => File.ReadAllText(Path.Combine(Root(), "Directory.Packages.props"));

    private static string Assets(string project)
    {
        var path = Path.Combine(Root(), "src", project, "obj", "project.assets.json");
        return File.Exists(path) ? File.ReadAllText(path) : throw new FileNotFoundException("compiler la solution avant ce test (dotnet build LammeCAD.slnx)", path);
    }

    /// <summary>Paquets livrés : application et outil en ligne de commande.</summary>
    private static IReadOnlyList<ShippedPackage> Shipped() => LicensesDoc.ReadShipped(Assets("LammeCAD.UI"), Assets("LammeCAD.Cli"));

    /// <summary>Texte de licence : dossier du paquet dans le cache NuGet, ou <c>build/licenses</c>.</summary>
    private static string ReadLicense(string file)
    {
        if (file.StartsWith("repo:", StringComparison.Ordinal)) return File.ReadAllText(Path.Combine(Root(), "build", "licenses", file[5..]));
        var parts = file[4..].Split('/', 2);
        var version = Shipped().Single(p => p.Id.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).Version;
        using var assets = System.Text.Json.JsonDocument.Parse(Assets("LammeCAD.UI"));
        return assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(f => Path.Combine(f.Name, parts[0].ToLowerInvariant(), version, parts[1]))
            .Where(File.Exists).Select(File.ReadAllText).FirstOrDefault() ?? throw new FileNotFoundException("texte de licence absent du paquet", file);
    }

    [Fact]
    public void Third_party_notices_equal_generator_output_and_hold_every_licence_text()
    {
        var path = Path.Combine(Root(), ThirdPartyNotices.FileName);
        var expected = ThirdPartyNotices.Generate(Shipped(), ReadLicense);
        if (Environment.GetEnvironmentVariable("LAMMECAD_REGEN_DOCS") == "1") File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
        (Norm(File.ReadAllText(path)) == expected).Should().BeTrue("THIRD-PARTY-NOTICES.txt doit être régénéré avec LAMMECAD_REGEN_DOCS=1");
        foreach (var p in Shipped()) expected.Should().Contain($"* {p.Id}\n    Version   : {p.Version}\n");
        foreach (var t in new[] { "Microsoft Public License (Ms-PL)", "Apache License", "SIL OPEN FONT LICENSE Version 1.1", "Permission is hereby granted, free of charge", "MICROSOFT .NET LIBRARY", "Redistribution and use in source and binary forms", "SQLite" })
            expected.Should().Contain(t);
    }

    [Fact]
    public void Shipped_packages_include_transitive_and_native_ones_and_exclude_facades_and_other_systems()
    {
        Shipped().Select(p => p.Id).Should().Contain(["DocumentFormat.OpenXml", "DocumentFormat.OpenXml.Framework", "ClosedXML.Parser", "ExcelNumberFormat", "RBush", "SixLabors.Fonts",
            "SQLitePCLRaw.core", "SQLitePCLRaw.lib.e_sqlite3", "Microsoft.Data.Sqlite.Core", "SkiaSharp.NativeAssets.Win32", "SkiaSharp.Views.Desktop.Common"])
            .And.NotContain(["SkiaSharp.NativeAssets.macOS", "System.Memory", "xunit", "FluentAssertions"]);
    }

    [Fact]
    public void A_shipped_package_without_a_known_licence_or_without_its_text_fails_explicitly()
    {
        var unknown = () => ThirdPartyNotices.Generate([new ShippedPackage("Mystere.Transitif", "1.0.0")], ReadLicense);
        unknown.Should().Throw<InvalidOperationException>().WithMessage("*licence inconnue*Mystere.Transitif*");
        var fonts2 = () => LicensesDoc.Generate(Props(), [new ShippedPackage("SixLabors.Fonts", "2.0.0")]);
        fonts2.Should().Throw<InvalidOperationException>().WithMessage("*SixLabors.Fonts*2.0.0*");
        var noText = () => ThirdPartyNotices.Generate(Shipped(), _ => "");
        noText.Should().Throw<InvalidOperationException>().WithMessage("*texte de licence vide*");
        var incomplete = () => ThirdPartyNotices.Generate([new ShippedPackage("netDxf", "2023.11.10")], ReadLicense);
        incomplete.Should().Throw<InvalidOperationException>().WithMessage("*mentions incomplètes*netDxf*");
    }

    [Fact]
    public void E2_licences_md_equals_generator_output_and_no_commercial_license()
    {
        var path = Path.Combine(Root(), "docs", "user", "fr", "licences.md");
        var expected = LicensesDoc.Generate(Props(), Shipped());
        if (Environment.GetEnvironmentVariable("LAMMECAD_REGEN_DOCS") == "1") File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
        Norm(File.ReadAllText(path)).Should().Be(expected);
        LicensesDoc.Known.Values.Should().OnlyContain(k => !k.Commercial);
        expected.Should().Contain("| FluentAssertions | 6.12.2 | Apache-2.0 |");
        expected.Should().Contain("à vérifier avant diffusion commerciale");
    }

    [Fact]
    public void Unknown_package_or_unverified_major_version_fails_explicitly()
    {
        const string unknown = "<Project><ItemGroup><PackageVersion Include=\"Mystere.Lib\" Version=\"1.0.0\" /></ItemGroup></Project>";
        var act = () => LicensesDoc.Generate(unknown, []);
        act.Should().Throw<InvalidOperationException>().WithMessage("*licence inconnue*Mystere.Lib*");

        const string v8 = "<Project><ItemGroup><PackageVersion Include=\"FluentAssertions\" Version=\"8.0.1\" /></ItemGroup></Project>";
        var act2 = () => LicensesDoc.Generate(v8, []);
        act2.Should().Throw<InvalidOperationException>().WithMessage("*FluentAssertions*8.0.1*");
    }

    [Fact]
    public void Every_package_of_the_props_has_a_known_license_and_questpdf_is_flagged_conditional()
    {
        LicensesDoc.Known["QuestPDF"].Conditional.Should().BeTrue();
        var act = () => LicensesDoc.Generate(Props(), Shipped());
        act.Should().NotThrow();
    }

    [Fact]
    public void Shortcuts_generator_lists_only_default_shortcuts_sorted_by_menu_with_french_titles()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        r.Register(new CommandDef("draw.rect", "Rectangle", "Insertion", "F-02"), _ => { });
        r.Register(new CommandDef("edit.undo", "Annuler", "Édition", "F-02", "Ctrl+Z"), _ => { });
        r.SetShortcut("file.save", "Ctrl+Alt+S");   // une redéfinition n'altère pas le document généré
        var md = ShortcutsDoc.Generate(r);
        md.Should().Contain("| Enregistrer | `file.save` | `Ctrl+S` |").And.Contain("| Annuler | `edit.undo` | `Ctrl+Z` |");
        md.Should().NotContain("draw.rect").And.NotContain("Ctrl+Alt+S");
        md.IndexOf("## Fichier", StringComparison.Ordinal).Should().BeLessThan(md.IndexOf("## Édition", StringComparison.Ordinal));
        ShortcutsDoc.PlainText(r).Should().Contain("Enregistrer : Ctrl+Alt+S");
    }
}
