using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace LammeCAD.Application.Help;

/// <summary>Licence connue d'un paquet : vérifiée dans le fichier de licence ou le nuspec du paquet à la version indiquée.</summary>
/// <param name="License">Intitulé de la licence.</param>
/// <param name="Source">Fichier ou métadonnée du paquet où la licence a été lue.</param>
/// <param name="Test">Vrai pour un composant de test (non livré).</param>
/// <param name="VerifiedMajor">Version majeure vérifiée ; une autre version majeure dans les props fait échouer la génération.</param>
/// <param name="Commercial">Vrai si la licence est commerciale (interdit dans la table livrée).</param>
/// <param name="Conditional">Vrai si l'usage libre dépend de conditions (chiffre d'affaires, etc.) : à vérifier avant diffusion commerciale.</param>
public sealed record KnownLicense(string License, string Source, bool Test, int VerifiedMajor, bool Commercial = false, bool Conditional = false)
{
    /// <summary>Titulaires des droits, tels qu'écrits dans le paquet ou dans la licence du dépôt d'origine.</summary>
    public string Copyright { get; init; } = "";
    /// <summary>Textes de licence : chemins dans le paquet, ou <c>repo:fichier</c> (<c>build/licenses</c>) si le paquet n'en contient pas.</summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
}

/// <summary>Paquet NuGet dont des fichiers sont livrés avec l'application.</summary>
public sealed record ShippedPackage(string Id, string Version);

/// <summary>Génère <c>docs/user/fr/licences.md</c> depuis <c>Directory.Packages.props</c>, les paquets réellement livrés (<c>project.assets.json</c>) et une table de licences connues ; paquet ou version majeure inconnus : échec explicite.</summary>
public static class LicensesDoc
{
    private const string OpenTkCopyright = "Copyright (c) 2006-2020 Stefanos Apostolopoulos for the Open Toolkit library.";

    // À revérifier à chaque mise à jour de paquet (la table n'est pas un avis juridique).
    public static readonly IReadOnlyDictionary<string, KnownLicense> Known = new Dictionary<string, KnownLicense>(StringComparer.OrdinalIgnoreCase)
    {
        ["CommunityToolkit.Mvvm"] = new("MIT", "nuspec du paquet 8.3.2 (license expression)", false, 8) { Copyright = "(c) .NET Foundation and Contributors. All rights reserved.", Files = new[] { "License.md", "ThirdPartyNotices.txt" } },
        ["Dirkster.AvalonDock"] = new("Ms-PL", "fichier LICENSE du paquet 4.72.1", false, 4) { Copyright = "Copyright 2017-2023 Dirkster99/AvalonDock", Files = new[] { "LICENSE" } },
        ["Dirkster.AvalonDock.Themes.VS2013"] = new("Ms-PL", "fichier LICENSE du paquet 4.72.1", false, 4) { Copyright = "Copyright 2017-2023 Dirkster99/AvalonDock", Files = new[] { "LICENSE" } },
        ["SkiaSharp"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2) { Copyright = "Copyright (c) 2015-2016 Xamarin, Inc. ; Copyright (c) 2017-2018 Microsoft Corporation.", Files = new[] { "LICENSE.txt", "THIRD-PARTY-NOTICES.txt" } },
        ["SkiaSharp.NativeAssets.Win32"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2) { Copyright = "Copyright (c) 2015-2016 Xamarin, Inc. ; Copyright (c) 2017-2018 Microsoft Corporation.", Files = new[] { "LICENSE.txt", "THIRD-PARTY-NOTICES.txt" } },
        ["SkiaSharp.Views.Desktop.Common"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2) { Copyright = "Copyright (c) 2015-2016 Xamarin, Inc. ; Copyright (c) 2017-2018 Microsoft Corporation.", Files = new[] { "LICENSE.txt" } },
        ["SkiaSharp.Views.WPF"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2) { Copyright = "Copyright (c) 2015-2016 Xamarin, Inc. ; Copyright (c) 2017-2018 Microsoft Corporation.", Files = new[] { "LICENSE.txt" } },
        ["OpenTK.GLWpfControl"] = new("MIT", "nuspec du paquet 4.3.6 (license expression)", false, 4) { Copyright = "Copyright (c) 2022 Team OpenTK.", Files = new[] { "repo:MIT.txt" } },
        ["OpenTK"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Audio.OpenAL"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Compute"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Core"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Graphics"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Input"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Mathematics"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Windowing.Common"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Windowing.Desktop"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.Windowing.GraphicsLibraryFramework"] = new("MIT", "nuspec du paquet 4.9.4 (license expression)", false, 4) { Copyright = OpenTkCopyright, Files = new[] { "repo:MIT.txt" } },
        ["OpenTK.redist.glfw"] = new("Zlib", "fichier COPYING.md du paquet 3.4.0.44", false, 3) { Copyright = "Copyright (c) 2002-2006 Marcus Geelnard ; Copyright (c) 2006-2019 Camilla Löwy", Files = new[] { "COPYING.md" } },
        ["System.Runtime.CompilerServices.Unsafe"] = new("MIT", "nuspec du paquet 6.0.0 (license expression)", false, 6) { Copyright = "© Microsoft Corporation. All rights reserved.", Files = new[] { "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT" } },
        ["Microsoft.Data.Sqlite"] = new("MIT", "nuspec du paquet 8.0.10 (license expression)", false, 8) { Copyright = "Copyright (c) .NET Foundation and Contributors. All rights reserved.", Files = new[] { "repo:MIT.txt" } },
        ["Microsoft.Data.Sqlite.Core"] = new("MIT", "nuspec du paquet 8.0.10 (license expression)", false, 8) { Copyright = "Copyright (c) .NET Foundation and Contributors. All rights reserved.", Files = new[] { "repo:MIT.txt" } },
        ["Microsoft.Win32.SystemEvents"] = new("MIT", "nuspec du paquet 4.7.0 (license expression)", false, 4) { Copyright = "© Microsoft Corporation. All rights reserved.", Files = new[] { "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT" } },
        ["System.Drawing.Common"] = new("MIT", "nuspec du paquet 4.7.3 (license expression)", false, 4) { Copyright = "© Microsoft Corporation. All rights reserved.", Files = new[] { "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT" } },
        ["System.IO.Packaging"] = new("MIT", "nuspec du paquet 8.0.1 (license expression)", false, 8) { Copyright = "© Microsoft Corporation. All rights reserved.", Files = new[] { "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT" } },
        ["SQLitePCLRaw.bundle_e_sqlite3"] = new("Apache-2.0", "nuspec du paquet 2.1.14 (license expression)", false, 2) { Copyright = "Copyright 2014-2024 SourceGear, LLC", Files = new[] { "repo:Apache-2.0.txt" } },
        ["SQLitePCLRaw.core"] = new("Apache-2.0", "nuspec du paquet 2.1.14 (license expression)", false, 2) { Copyright = "Copyright 2014-2024 SourceGear, LLC", Files = new[] { "repo:Apache-2.0.txt" } },
        ["SQLitePCLRaw.lib.e_sqlite3"] = new("Apache-2.0", "nuspec du paquet 2.1.14 (license expression)", false, 2) { Copyright = "Copyright 2014-2024 SourceGear, LLC", Files = new[] { "repo:Apache-2.0.txt" } },
        ["SQLitePCLRaw.provider.e_sqlite3"] = new("Apache-2.0", "nuspec du paquet 2.1.14 (license expression)", false, 2) { Copyright = "Copyright 2014-2024 SourceGear, LLC", Files = new[] { "repo:Apache-2.0.txt" } },
        ["Dapper"] = new("Apache-2.0", "nuspec du paquet 2.1.35 (license expression)", false, 2) { Copyright = "2019 Stack Exchange, Inc.", Files = new[] { "repo:Apache-2.0.txt" } },
        ["netDxf"] = new("MIT", "nuspec du paquet 2023.11.10 (license expression)", false, 2023),
        ["ACadSharp"] = new("MIT", "nuspec du paquet 3.8.67 (license expression)", false, 3) { Copyright = "Copyright (c) 2026 Albert Domenech", Files = new[] { "repo:MIT.txt" } },
        ["ClosedXML"] = new("MIT", "nuspec du paquet 0.104.1 (license expression)", false, 0) { Copyright = "Copyright (c) 2016 ClosedXML", Files = new[] { "repo:MIT.txt" } },
        ["ClosedXML.Parser"] = new("MIT", "nuspec du paquet 1.2.0 (license expression)", false, 1) { Copyright = "Copyright (c) 2023, Jan Havlíček", Files = new[] { "repo:MIT.txt" } },
        ["DocumentFormat.OpenXml"] = new("MIT", "nuspec du paquet 3.0.1 (license expression)", false, 3) { Copyright = "Copyright (c) .NET Foundation and Contributors. All rights reserved.", Files = new[] { "repo:MIT.txt" } },
        ["DocumentFormat.OpenXml.Framework"] = new("MIT", "nuspec du paquet 3.0.1 (license expression)", false, 3) { Copyright = "Copyright (c) .NET Foundation and Contributors. All rights reserved.", Files = new[] { "repo:MIT.txt" } },
        ["ExcelNumberFormat"] = new("MIT", "nuspec du paquet 1.1.0 (license expression)", false, 1) { Copyright = "Copyright (c) 2017 andersnm", Files = new[] { "repo:MIT.txt" } },
        ["RBush"] = new("MIT", "nuspec du paquet 3.2.0 (license expression)", false, 3) { Copyright = "Copyright (c) 2017 viceroypenguin ; Copyright © 2017-2022 Turning Code, LLC (and others)", Files = new[] { "repo:MIT.txt" } },
        ["SixLabors.Fonts"] = new("Apache-2.0", "nuspec du paquet 1.0.0 (license expression) ; les versions 2.x ont une autre licence", false, 1) { Copyright = "Copyright (c) Six Labors", Files = new[] { "repo:Apache-2.0.txt" } },
        ["QuestPDF"] = new("QuestPDF Community (MIT) sous conditions ; licence payante au-delà de 1 M USD de chiffre d'affaires annuel", "PackageLicense.md du paquet 2024.10.3", false, 2024, Conditional: true) { Copyright = "Marcin Ziąbek, QuestPDF contributors", Files = new[] { "PackageLicense.md" } },
        ["Microsoft.NET.Test.Sdk"] = new("MIT", "nuspec du paquet 17.11.1 (license expression)", true, 17),
        ["xunit"] = new("Apache-2.0", "nuspec du paquet 2.9.2 (license expression)", true, 2),
        ["xunit.runner.visualstudio"] = new("Apache-2.0", "nuspec du paquet 2.8.2 (license expression)", true, 2),
        ["FluentAssertions"] = new("Apache-2.0", "nuspec du paquet 6.12.2 (license expression) ; la version 8 est commerciale", true, 6),
        ["FsCheck.Xunit"] = new("BSD-3-Clause", "licenseUrl du nuspec 2.16.6 (dépôt FsCheck, License.txt) ; à revérifier", true, 2),
        ["coverlet.collector"] = new("MIT", "nuspec du paquet 6.0.2 (license expression)", true, 6),
    };

    /// <summary>Licence connue du paquet à cette version majeure ; sinon échec explicite.</summary>
    internal static KnownLicense Check(string id, string version, IReadOnlyDictionary<string, KnownLicense> known)
    {
        if (!known.TryGetValue(id, out var k))
            throw new InvalidOperationException($"licence inconnue pour le paquet {id} {version} : l'ajouter à la table de licences connues après vérification");
        if (!int.TryParse(version.Split('.')[0], out var major) || major != k.VerifiedMajor)
            throw new InvalidOperationException($"le paquet {id} est en version {version} ; licence vérifiée pour la version majeure {k.VerifiedMajor} seulement : à revérifier");
        return k;
    }

    /// <summary>
    /// Paquets livrés sous Windows d'après un ou plusieurs <c>project.assets.json</c> : ceux qui apportent un fichier à l'exécution (géré ou natif win),
    /// et les paquets référencés directement. Les paquets sans fichier pour cette cible (façades) et les autres systèmes sont écartés.
    /// </summary>
    public static IReadOnlyList<ShippedPackage> ReadShipped(params string[] assetsJson)
    {
        var found = new SortedDictionary<string, ShippedPackage>(StringComparer.OrdinalIgnoreCase);
        foreach (var json in assetsJson)
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            var target = doc.RootElement.GetProperty("targets").EnumerateObject().First(t => !t.Name.Contains('/')).Value;   // cible sans identifiant de système
            var direct = doc.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject()
                .SelectMany(f => f.Value.TryGetProperty("dependencies", out var d) ? d.EnumerateObject().Select(x => x.Name) : []).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var lib in target.EnumerateObject().Where(l => l.Value.GetProperty("type").GetString() == "package"))
            {
                bool Has(string group, Func<JsonProperty, bool> ok) => lib.Value.TryGetProperty(group, out var g) && g.EnumerateObject().Any(ok);
                bool files = Has("runtime", p => !p.Name.EndsWith("/_._", StringComparison.Ordinal)) || Has("native", _ => true)
                    || Has("runtimeTargets", p => p.Value.GetProperty("rid").GetString()!.StartsWith("win", StringComparison.Ordinal));
                var parts = lib.Name.Split('/');
                if (!files && !direct.Contains(parts[0])) continue;
                if (found.TryGetValue(parts[0], out var other) && other.Version != parts[1])
                    throw new InvalidOperationException($"le paquet {parts[0]} est livré en deux versions : {other.Version} et {parts[1]}");
                found[parts[0]] = new ShippedPackage(parts[0], parts[1]);
            }
        }
        return found.Values.ToList();
    }

    public static string Generate(string propsXml, IReadOnlyList<ShippedPackage> shipped) => Generate(propsXml, shipped, Known);

    public static string Generate(string propsXml, IReadOnlyList<ShippedPackage> shipped, IReadOnlyDictionary<string, KnownLicense> known)
    {
        var pkgs = XDocument.Parse(propsXml).Descendants("PackageVersion")
            .Select(e => new ShippedPackage((string?)e.Attribute("Include") ?? throw new InvalidOperationException("PackageVersion sans Include"),
                                            (string?)e.Attribute("Version") ?? throw new InvalidOperationException("PackageVersion sans Version")))
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var p in pkgs.Concat(shipped)) Check(p.Id, p.Version, known);
        bool Ships(ShippedPackage p) => shipped.Any(s => s.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase));

        var sb = new StringBuilder();
        sb.Append("# Licences des composants tiers\n\n");
        sb.Append("<!-- Fichier généré depuis Directory.Packages.props, les paquets livrés et la table de licences connues : ne pas modifier à la main. -->\n\n");
        sb.Append("Licences relevées dans les paquets aux versions indiquées. Cette liste n'est pas un avis juridique ; la licence de LammeCAD lui-même n'est pas définie ici.\n\n");
        sb.Append($"Les textes complets des licences sont dans le fichier `{ThirdPartyNotices.FileName}`, installé avec l'application (Aide, `help.license.thirdparty`).\n");
        void Table(string title, IEnumerable<ShippedPackage> rows)
        {
            sb.Append($"\n## {title}\n\n| Paquet | Version | Licence | Source |\n|---|---|---|---|\n");
            foreach (var (id, version) in rows) sb.Append($"| {id} | {version} | {known[id].License} | {known[id].Source} |\n");
        }
        Table("Composants livrés avec l'application", shipped);
        sb.Append("\n## Composants natifs, polices et runtime livrés\n\n| Composant | Version | Licence |\n|---|---|---|\n");
        foreach (var n in ThirdPartyNotices.Natives) sb.Append($"| {n.Name} | {n.ShownVersion(shipped)} | {n.License} |\n");
        var unused = pkgs.Where(p => !known[p.Id].Test && !Ships(p)).ToList();
        if (unused.Count > 0) Table("Paquets déclarés, sans fichier livré", unused);
        Table("Composants de test (non livrés)", pkgs.Where(p => known[p.Id].Test));
        if (pkgs.Any(p => known[p.Id].Conditional))
            sb.Append("\n**QuestPDF** : l'usage gratuit est soumis à conditions (licence Community) ; à vérifier avant diffusion commerciale.\n");
        return sb.ToString();
    }
}
