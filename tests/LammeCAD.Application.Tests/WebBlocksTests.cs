using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>
/// Les schémas types de l'atelier en ligne (<c>web/public/blocks.json</c>) sont les macros de départ de Windows : le fichier est généré ici et comparé.
/// Après un changement voulu des macros : <c>LAMMECAD_UPDATE_REFERENCES=1</c>, puis relire le diff.
/// </summary>
public class WebBlocksTests
{
    private static readonly string[] PowerKeys = { "breaker", "power3p", "vfd", "soft_starter", "motor", "term.single", "smps" };

    [Fact]
    public void Online_blocks_are_the_starter_macros()
    {
        var file = Path.Combine(RepositoryRoot(), "web", "public", "blocks.json");
        var json = new JsonObject
        {
            ["format"] = "lammecad-blocks/1",
            ["blocks"] = new JsonArray(StarterMacros.All.Select(m => (JsonNode)Block(m)).ToArray()),
        }.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
        if (Environment.GetEnvironmentVariable("LAMMECAD_UPDATE_REFERENCES") == "1") File.WriteAllText(file, json);
        File.ReadAllText(file).Replace("\r\n", "\n").Should().Be(json, "macros modifiées : régénérer avec LAMMECAD_UPDATE_REFERENCES=1");
    }

    private static JsonObject Block(Macro m)
    {
        var catalog = RealSymbols.FullIec();
        var items = m.Fragment.Items.ToList();
        var symbols = items.OfType<SymbolInstance>().ToList();
        var tags = Tags(m, symbols);
        var classes = WireClasses(items, catalog);
        var cableOf = m.Logic.Cores.Where(c => c.Wire != null).ToDictionary(c => c.Wire!.Value, c => m.Logic.Cables.Single(x => x.Id == c.CableId));
        string Variables(string text)
        {
            foreach (var v in m.Header.Variables) text = text.Replace("{{" + v.Name + "}}", v.Default, StringComparison.Ordinal);
            return text;
        }
        string Section(Cable c) => Variables(c.Attributes[MacroRules.CrossSectionAttribute]);
        string Fill(string text) => m.Logic.Cables.FirstOrDefault() is { } c
            ? Variables(text).Replace("{{@CABLE}}", $"W1 {c.Type} {c.CoreCount}G{Section(c)}", StringComparison.Ordinal) : Variables(text);

        var entities = new JsonArray();
        for (int i = 0; i < items.Count; i++)
        {
            var e = new JsonObject { ["id"] = $"e{i}" };
            switch (items[i])
            {
                case SymbolInstance s:
                    e["kind"] = "symbol"; e["symbolKey"] = s.SymbolKey; e["x"] = s.Position.X; e["y"] = s.Position.Y;
                    e["rotation"] = 0; e["mirror"] = false; e["tag"] = Fill(tags[s.Id]);
                    break;
                case Wire w:
                    e["kind"] = "wire"; e["wireClass"] = classes[w.Id];
                    e["points"] = new JsonArray(w.Points.Select(p => (JsonNode)new JsonObject { ["x"] = p.X, ["y"] = p.Y }).ToArray());
                    if (cableOf.TryGetValue(w.Id, out var cable)) { e["cable"] = "W1"; e["section"] = Section(cable); }
                    break;
                case TextItem t:
                    e["kind"] = "text"; e["x"] = t.Position.X; e["y"] = t.Position.Y; e["text"] = Fill(t.Text); e["height"] = t.Height;
                    break;
                default: throw new InvalidOperationException($"{m.Header.Name} : {items[i].GetType().Name} non prévu en ligne");
            }
            e["z"] = i + 1;
            entities.Add(e);
        }
        // sans la mention des articles DEMO, qui n'existent pas en ligne ; la réserve générale est affichée par la fenêtre
        var description = m.Header.Description[..m.Header.Description.IndexOf(" Valeurs et articles DEMO", StringComparison.Ordinal)];
        return new JsonObject { ["name"] = m.Header.Name, ["category"] = m.Header.Category, ["description"] = description, ["entities"] = entities };
    }

    /// <summary>Repères numérotés dans l'ordre des composants (« -KM? » → KM1, KM2), bornes « X1:1 », renvois = nom du potentiel.</summary>
    private static Dictionary<EntityId, string> Tags(Macro m, List<SymbolInstance> symbols)
    {
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        var ofComponent = new Dictionary<EntityId, string>();
        foreach (var c in m.Fragment.Components)
        {
            var letters = Regex.Match(c.Tag, "^-([A-Z]+)\\?$").Groups[1].Value;
            letters.Should().NotBeEmpty(c.Tag);
            counters[letters] = counters.GetValueOrDefault(letters) + 1;
            ofComponent[c.Id] = letters + counters[letters];
        }
        var terminals = m.Logic.Terminals.ToDictionary(t => t.Levels[0].Symbol!.Symbol, t => $"X1:{t.Number}");
        return symbols.ToDictionary(s => s.Id, s => s.ComponentId is { } id ? ofComponent[id] : terminals.GetValueOrDefault(s.Id) ?? s.Tag);
    }

    /// <summary>Classe de chaque fil d'après son potentiel : 0 V et neutre (renvoi ou broche N), puissance (phases, 24 V, appareils de puissance), sinon commande.</summary>
    private static Dictionary<EntityId, string> WireClasses(List<FolioEntity> items, ISymbolCatalog catalog)
    {
        var result = new Dictionary<EntityId, string>();
        foreach (var w in items.OfType<Wire>())
        {
            var pins = Connected(w, items, catalog);
            var net = pins.Select(p => p.Symbol).ToList();
            var labels = net.Where(s => s.SymbolKey.Contains("flag", StringComparison.Ordinal)).Select(s => s.Tag).ToList();
            result[w.Id] = labels.Any(l => l is "0V" or "N") || pins.Any(p => p.Pin.StartsWith('N')) ? "neutral"
                : labels.Count > 0 || net.Any(s => PowerKeys.Any(k => s.SymbolKey.Contains(k, StringComparison.Ordinal))) ? "power" : "control";
        }
        return result;
    }

    private static List<(SymbolInstance Symbol, string Pin)> Connected(Wire start, List<FolioEntity> items, ISymbolCatalog catalog)
    {
        var wires = items.OfType<Wire>().ToList();
        var seen = new HashSet<EntityId> { start.Id };
        var queue = new Queue<Wire>(new[] { start });
        while (queue.TryDequeue(out var w))
            foreach (var o in wires.Where(o => !seen.Contains(o.Id) && (Ends(w).Any(p => On(p, o)) || Ends(o).Any(p => On(p, w)))).ToList())
            {
                seen.Add(o.Id);
                queue.Enqueue(o);
            }
        var net = wires.Where(w => seen.Contains(w.Id)).ToList();
        return items.OfType<SymbolInstance>().SelectMany(s => catalog.Find(s.SymbolKey)!.ConnectionPoints
            .Where(c => net.Any(w => On(new Point2(s.Position.X + c.Position.X, s.Position.Y + c.Position.Y), w))).Select(c => (s, c.Id))).ToList();
    }

    private static Point2[] Ends(Wire w) => new[] { w.Points[0], w.Points[^1] };

    private static bool On(Point2 p, Wire w) => Enumerable.Range(1, w.Points.Count - 1).Any(i =>
        p.X >= Math.Min(w.Points[i - 1].X, w.Points[i].X) && p.X <= Math.Max(w.Points[i - 1].X, w.Points[i].X)
        && p.Y >= Math.Min(w.Points[i - 1].Y, w.Points[i].Y) && p.Y <= Math.Max(w.Points[i - 1].Y, w.Points[i].Y));

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
