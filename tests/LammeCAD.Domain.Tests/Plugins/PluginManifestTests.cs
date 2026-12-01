using FluentAssertions;
using LammeCAD.Domain.Plugins;
using Xunit;

namespace LammeCAD.Domain.Tests.Plugins;

public class PluginManifestTests
{
    private const string Valid = """
        { "format": "lammecad-plugin/1", "id": "demo.rules", "name": "Démo", "version": "1.0.0", "description": "Règles de démonstration",
          "rules": ["rules.json"], "exports": [ { "id": "io-list-csv", "title": "Liste d'E/S", "report": "io.report.json", "formats": ["csv", "xlsx", "pdf", "json"] } ] }
        """;

    [Fact]
    public void A_valid_manifest_is_read()
    {
        var m = PluginManifest.Parse(Valid, "demo.rules");
        m.Id.Should().Be("demo.rules");
        m.Rules.Should().Equal("rules.json");
        m.Exports.Single().Formats.Should().Equal("csv", "xlsx", "pdf", "json");
        m.ReferencedFiles().Should().Equal("io.report.json", "rules.json");
    }

    [Theory]
    [InlineData("{ \"format\": \"lammecad-plugin/2\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\" }", "format inconnu")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"Demo\", \"name\": \"n\", \"version\": \"1\" }", "identifiant invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo\", \"name\": \"n\", \"version\": \"1\" }", "identifiant invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"autre.dossier\", \"name\": \"n\", \"version\": \"1\" }", "diffère du nom du dossier")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"rules\": [\"..\\\\x.json\"] }", "nom de fichier de règles invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"rules\": [\"C:\\\\x.json\"] }", "nom de fichier de règles invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"rules\": [\"sub/x.json\"] }", "nom de fichier de règles invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"rules\": [\"x.dll\"] }", "nom de fichier de règles invalide")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"exports\": [ { \"id\": \"e\", \"title\": \"t\", \"report\": \"r.json\", \"formats\": [\"dxf\"] } ] }", "format d'export inconnu")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"exports\": [ { \"id\": \"e\", \"title\": \"t\", \"report\": \"r.json\", \"formats\": [] } ] }", "formats")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"code\": \"x.dll\" }", "propriété inconnue")]
    [InlineData("{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\" }", "illisible")]
    [InlineData("pas du json", "illisible")]
    public void Invalid_manifests_are_refused_with_their_message(string json, string message) =>
        FluentActions.Invoking(() => PluginManifest.Parse(json, "demo.rules")).Should().Throw<InvalidDataException>().WithMessage($"*{message}*");

    [Fact]
    public void More_than_thirty_two_referenced_files_or_a_big_manifest_are_refused()
    {
        var files = string.Join(", ", Enumerable.Range(0, 33).Select(i => $"\"r{i}.json\""));
        var json = "{ \"format\": \"lammecad-plugin/1\", \"id\": \"demo.rules\", \"name\": \"n\", \"version\": \"1\", \"rules\": [" + files + "] }";
        FluentActions.Invoking(() => PluginManifest.Parse(json, "demo.rules")).Should().Throw<InvalidDataException>().WithMessage("*32*");
        FluentActions.Invoking(() => PluginManifest.Parse(new string(' ', PluginManifest.MaxBytes + 1), "demo.rules")).Should().Throw<InvalidDataException>().WithMessage("*64 Kio*");
    }

    [Theory]
    [InlineData("rules.json", true)]
    [InlineData("a-b_c.1.json", true)]
    [InlineData("..\\x.json", false)]
    [InlineData("../x.json", false)]
    [InlineData("C:\\x.json", false)]
    [InlineData("x.json ", false)]
    [InlineData("a..json", false)]
    [InlineData("x.txt", false)]
    public void Safe_file_names_are_simple_json_names(string name, bool ok) => PluginManifest.IsSafeFileName(name).Should().Be(ok);
}
