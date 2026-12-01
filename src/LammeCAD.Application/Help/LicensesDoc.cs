using System.Text;
using System.Xml.Linq;

namespace LammeCAD.Application.Help;

/// <summary>Licence connue d'un paquet : vérifiée dans le fichier de licence ou le nuspec du paquet à la version indiquée.</summary>
/// <param name="License">Intitulé de la licence.</param>
/// <param name="Source">Fichier ou métadonnée du paquet où la licence a été lue.</param>
/// <param name="Test">Vrai pour un composant de test (non livré).</param>
/// <param name="VerifiedMajor">Version majeure vérifiée ; une autre version majeure dans les props fait échouer la génération.</param>
/// <param name="Commercial">Vrai si la licence est commerciale (interdit dans la table livrée).</param>
/// <param name="Conditional">Vrai si l'usage libre dépend de conditions (chiffre d'affaires, etc.) : à vérifier avant diffusion commerciale.</param>
public sealed record KnownLicense(string License, string Source, bool Test, int VerifiedMajor, bool Commercial = false, bool Conditional = false);

/// <summary>Génère <c>docs/user/fr/licences.md</c> depuis <c>Directory.Packages.props</c> et une table de licences connues ; paquet ou version majeure inconnus : échec explicite.</summary>
public static class LicensesDoc
{
    // À revérifier à chaque mise à jour de paquet (la table n'est pas un avis juridique).
    public static readonly IReadOnlyDictionary<string, KnownLicense> Known = new Dictionary<string, KnownLicense>(StringComparer.OrdinalIgnoreCase)
    {
        ["CommunityToolkit.Mvvm"] = new("MIT", "nuspec du paquet 8.3.2 (license expression)", false, 8),
        ["Dirkster.AvalonDock"] = new("Ms-PL", "fichier LICENSE du paquet 4.72.1", false, 4),
        ["Dirkster.AvalonDock.Themes.VS2013"] = new("Ms-PL", "fichier LICENSE du paquet 4.72.1", false, 4),
        ["SkiaSharp"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2),
        ["SkiaSharp.Views.WPF"] = new("MIT", "nuspec du paquet 2.88.9 (license expression)", false, 2),
        ["Microsoft.Data.Sqlite"] = new("MIT", "nuspec du paquet 8.0.10 (license expression)", false, 8),
        ["Dapper"] = new("Apache-2.0", "nuspec du paquet 2.1.35 (license expression)", false, 2),
        ["netDxf"] = new("MIT", "nuspec du paquet 2023.11.10 (license expression)", false, 2023),
        ["ClosedXML"] = new("MIT", "nuspec du paquet 0.104.1 (license expression)", false, 0),
        ["QuestPDF"] = new("QuestPDF Community (MIT) sous conditions ; licence payante au-delà de 1 M USD de chiffre d'affaires annuel",
            "PackageLicense.md du paquet 2024.10.3", false, 2024, Conditional: true),
        ["Microsoft.NET.Test.Sdk"] = new("MIT", "nuspec du paquet 17.11.1 (license expression)", true, 17),
        ["xunit"] = new("Apache-2.0", "nuspec du paquet 2.9.2 (license expression)", true, 2),
        ["xunit.runner.visualstudio"] = new("Apache-2.0", "nuspec du paquet 2.8.2 (license expression)", true, 2),
        ["FluentAssertions"] = new("Apache-2.0", "nuspec du paquet 6.12.2 (license expression) ; la version 8 est commerciale", true, 6),
        ["FsCheck.Xunit"] = new("BSD-3-Clause", "licenseUrl du nuspec 2.16.6 (dépôt FsCheck, License.txt) ; à revérifier", true, 2),
        ["coverlet.collector"] = new("MIT", "nuspec du paquet 6.0.2 (license expression)", true, 6),
    };

    public static string Generate(string propsXml) => Generate(propsXml, Known);

    public static string Generate(string propsXml, IReadOnlyDictionary<string, KnownLicense> known)
    {
        var pkgs = XDocument.Parse(propsXml).Descendants("PackageVersion")
            .Select(e => (Id: (string?)e.Attribute("Include") ?? throw new InvalidOperationException("PackageVersion sans Include"),
                          Version: (string?)e.Attribute("Version") ?? throw new InvalidOperationException("PackageVersion sans Version")))
            .OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var (id, version) in pkgs)
        {
            if (!known.TryGetValue(id, out var k))
                throw new InvalidOperationException($"licence inconnue pour le paquet {id} {version} : l'ajouter à la table de licences connues après vérification");
            if (!int.TryParse(version.Split('.')[0], out var major) || major != k.VerifiedMajor)
                throw new InvalidOperationException($"le paquet {id} est en version {version} ; licence vérifiée pour la version majeure {k.VerifiedMajor} seulement : à revérifier");
        }

        var sb = new StringBuilder();
        sb.Append("# Licences des composants tiers\n\n");
        sb.Append("<!-- Fichier généré depuis Directory.Packages.props et la table de licences connues : ne pas modifier à la main. -->\n\n");
        sb.Append("Licences relevées dans les paquets aux versions indiquées. Cette liste n'est pas un avis juridique ; la licence de LammeCAD lui-même n'est pas définie ici.\n");
        foreach (var (title, test) in new[] { ("Composants livrés avec l'application", false), ("Composants de test (non livrés)", true) })
        {
            sb.Append($"\n## {title}\n\n| Paquet | Version | Licence | Source |\n|---|---|---|---|\n");
            foreach (var (id, version) in pkgs.Where(p => known[p.Id].Test == test))
            {
                var k = known[id];
                sb.Append($"| {id} | {version} | {k.License} | {k.Source} |\n");
            }
        }
        if (pkgs.Any(p => known[p.Id].Conditional))
            sb.Append("\n**QuestPDF** : l'usage gratuit est soumis à conditions (licence Community) ; à vérifier avant diffusion commerciale.\n");
        return sb.ToString();
    }
}
