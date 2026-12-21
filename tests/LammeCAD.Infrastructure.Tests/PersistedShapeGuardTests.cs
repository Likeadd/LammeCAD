using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>
/// Garde-fou du format (ADR-0001) : la forme JSON persistée des entités (types polymorphes, membres et leurs types, valeurs d'énumération) est figée
/// dans <c>references/persisted-shape.txt</c> avec la version de format qui l'a introduite. Un membre ou un type ajouté sans hausse de
/// <see cref="ProjectStore.CurrentVersion"/> fait échouer ce test : un ancien lecteur l'ignorerait puis l'effacerait en réenregistrant
/// (cas des borniers V6, corrigé par le format v5). La référence ne se régénère (LAMMECAD_UPDATE_REFERENCES=1) qu'après la hausse de version.
/// </summary>
public class PersistedShapeGuardTests
{
    private static string ReferencePath() => Path.Combine(RealSymbols.Root(), "tests", "LammeCAD.Infrastructure.Tests", "references", "persisted-shape.txt");

    /// <summary>Lignes triées « Type.membre : type » et « Enum = valeurs » atteignables depuis <see cref="Entity"/>.</summary>
    internal static IReadOnlyList<string> Shape()
    {
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<Type>();
        var options = DomainJson.Options;
        options.MakeReadOnly(populateMissingResolver: true);
        void Walk(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (!seen.Add(t) || t.IsPrimitive || t == typeof(string) || t == typeof(decimal) || t == typeof(object)) return;
            if (t.IsEnum) { lines.Add($"{Name(t)} = {string.Join(", ", Enum.GetNames(t))}"); return; }
            if (t.IsArray) { Walk(t.GetElementType()!); return; }
            foreach (var arg in t.IsGenericType ? t.GetGenericArguments() : Type.EmptyTypes) Walk(arg);
            var info = options.GetTypeInfo(t);
            if (info.Kind != JsonTypeInfoKind.Object) return;
            if (info.PolymorphismOptions is { } poly)
                foreach (var d in poly.DerivedTypes) { lines.Add($"{Name(t)} <- {d.TypeDiscriminator} : {Name(d.DerivedType)}"); Walk(d.DerivedType); }
            foreach (var p in info.Properties)
            {
                lines.Add($"{Name(t)}.{p.Name} : {Name(p.PropertyType)}");
                Walk(p.PropertyType);
            }
        }
        Walk(typeof(Entity));
        return lines.ToList();
    }

    private static string Name(Type t) =>
        t.IsGenericType ? $"{t.Name[..t.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(",", t.GetGenericArguments().Select(Name))}>" : t.Name;

    private static (int Version, List<string> Lines) Read(string path)
    {
        var all = File.ReadAllLines(path, Encoding.UTF8).ToList();
        all[0].Should().StartWith("format ");
        return (int.Parse(all[0]["format ".Length..], System.Globalization.CultureInfo.InvariantCulture), all.Skip(1).ToList());
    }

    [Fact]
    public void Kind_is_read_from_the_leading_discriminator_and_equals_a_full_parse()
    {
        var doc = LammeCAD.Application.Documents.ProjectDocument.CreateNew("K");
        var folio = doc.Folios.First();
        var entities = new Entity[]
        {
            doc.Info!, folio,
            new Wire { Id = EntityId.New(), FolioId = folio.Id, Points = ValueList.Of(new LammeCAD.Domain.Geometry.Point2(0, 0), new LammeCAD.Domain.Geometry.Point2(10, 0)) },
            new TerminalStrip { Id = EntityId.New(), Tag = new string('é', 2000) },
        };
        foreach (var e in entities)
        {
            var json = DomainJson.Serialize(e);
            using var d = System.Text.Json.JsonDocument.Parse(json);
            ProjectStore.KindOf(json).Should().Be(d.RootElement.GetProperty("$kind").GetString());
        }
        ProjectStore.KindOf("{\"a\":1,\"$kind\":\"wire\"}").Should().Be("wire", "discriminant non placé en tête : analyse complète");
    }

    [Fact]
    public void Persisted_json_shape_matches_the_reference_of_the_current_format_version()
    {
        var shape = Shape();
        shape.Should().Contain(l => l.StartsWith("Terminal.MaxWiresPerSide", StringComparison.Ordinal), "le parcours atteint les membres des entités dérivées");
        var path = ReferencePath();
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1")
        {
            if (File.Exists(path))
            {
                var (version, old) = Read(path);
                (old.SequenceEqual(shape) || ProjectStore.CurrentVersion > version).Should().BeTrue(
                    $"la forme persistée a changé : incrémenter ProjectStore.CurrentVersion (actuellement {ProjectStore.CurrentVersion}) avec sa migration avant de régénérer la référence");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, new[] { $"format {ProjectStore.CurrentVersion}" }.Concat(shape), new UTF8Encoding(false));
        }
        File.Exists(path).Should().BeTrue("référence absente : la régénérer avec LAMMECAD_UPDATE_REFERENCES=1");
        var (refVersion, lines) = Read(path);
        refVersion.Should().Be(ProjectStore.CurrentVersion, "la référence est régénérée à chaque hausse de version de format");
        var added = shape.Except(lines).ToList();
        var removed = lines.Except(shape).ToList();
        (added.Count + removed.Count).Should().Be(0,
            $"forme JSON persistée modifiée sans hausse de ProjectStore.CurrentVersion (ADR-0001) ; ajouts : {string.Join(" | ", added)} ; retraits : {string.Join(" | ", removed)}");
    }
}
