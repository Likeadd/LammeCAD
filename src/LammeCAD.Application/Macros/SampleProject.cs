using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Macros;

/// <summary>Folio du projet d'exemple : titre (clé de texte) et macros de départ posées, avec leur décalage en mm.</summary>
public sealed record SampleFolio(string TitleKey, IReadOnlyList<(string Macro, double X, double Y)> Macros);

/// <summary>
/// Projet d'exemple à explorer : quatre folios A3 montés avec les macros de départ, donc repérés, câblés et numérotés comme un projet réel.
/// Valeurs indicatives, à valider par un électricien ou un bureau d'études avant tout usage réel.
/// </summary>
public static class SampleProject
{
    public static IReadOnlyList<SampleFolio> Folios { get; } = new SampleFolio[]
    {
        new("sample.folio.supply", new[] { (StarterMacros.Supply24V, 50.0, 60.0), (StarterMacros.SafetyRelay, 140.0, 60.0), (StarterMacros.PilotLight, 330.0, 60.0) }),
        new("sample.folio.pump", new[] { (StarterMacros.PumpStation, 80.0, 70.0) }),
        new("sample.folio.conveyor", new[] { (StarterMacros.ReversingStarter, 80.0, 60.0) }),
        new("sample.folio.lighting", new[] { (StarterMacros.ImpulseLighting, 80.0, 60.0) }),
    };

    /// <summary>Document neuf, sans historique et sans modification en attente. Échec = message (symbole absent du catalogue, par exemple).</summary>
    public static Result<ProjectDocument, string> Build(ISymbolCatalog catalog, string name, Func<string, string> title)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(title);
        var used = Folios.SelectMany(f => f.Macros).SelectMany(m => StarterMacros.Find(m.Macro)!.Fragment.Items.OfType<SymbolInstance>());
        if (used.FirstOrDefault(s => catalog.Find(s.SymbolKey) == null) is { } missing) return Result<ProjectDocument, string>.Fail(missing.SymbolKey);
        var folios = Folios.Select((f, i) => new Folio { Id = EntityId.New(), Name = $"Folio {i + 1}", Number = i + 1, Title = title(f.TitleKey) }).ToList();
        var work = new ProjectDocument();
        work.Load(folios.Cast<Entity>().Prepend(new ProjectInfo { Id = EntityId.New(), Name = name }));
        var tagging = new TaggingService(work, catalog);
        var macros = new MacroService(work, catalog, new ClipboardService(work, catalog, tagging, new NoClipboard()), tagging);
        for (int i = 0; i < Folios.Count; i++)
            foreach (var (macro, x, y) in Folios[i].Macros)
            {
                var placed = macros.Insert(StarterMacros.Find(macro)!, folios[i].Id, new Vector2(x, y), 0, false, autoNumberWires: true);
                if (!placed.Ok) return Result<ProjectDocument, string>.Fail(placed.Message);
            }
        var doc = new ProjectDocument();
        doc.Load(work.Entities.ToList());
        return Result<ProjectDocument, string>.Ok(doc);
    }

    /// <summary>L'exemple ne touche jamais le presse-papiers du système.</summary>
    private sealed class NoClipboard : IClipboardPort
    {
        public bool Write(byte[] fragment, string text) => false;
        public byte[]? Read() => null;
    }
}
