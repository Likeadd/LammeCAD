using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using LammeCAD.TestSupport;

namespace LammeCAD.Domain.Tests.Verification;

/// <summary>Outils communs des tests du vérificateur de projet (P9).</summary>
internal static class Vk
{
    public static int N(EntityId? id) => id is { } x ? BitConverter.ToInt32(x.Value.ToByteArray(), 0) : -1;

    /// <summary>Ligne canonique d'un constat : gravité, règle, sujet (numéro d'Id fixe), détail.</summary>
    public static string Line(Finding f) => $"{f.Severity} {f.RuleId} #{N(f.Subject)} {f.Detail}";

    public static PotentialResult Potentials(IEnumerable<Entity> es, ISymbolCatalog symbols) =>
        new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());

    public static VerificationContext Ctx(IEnumerable<Entity> es, ISymbolCatalog symbols, bool potentials = true, IArticleCatalog? articles = null,
        IReadOnlyList<IVerificationRule>? extra = null, VerificationSettings? settings = null)
    {
        var list = es.ToList();
        return new VerificationContext(list, symbols, articles, potentials ? Potentials(list, symbols) : null, settings, null, null, extra);
    }

    public static VerificationReport RunG1(Func<string, bool>? filter = null, bool potentials = true, bool articles = true) =>
        ProjectVerifier.Run(Ctx(VerificationFixtures.G1(), VerificationFixtures.Symbols(), potentials, articles ? LayoutKit.ArticleCatalog() : null), filter);

    /// <summary>Catalogue qui compte les accès à <c>All</c> (une construction de <c>DeviceModel</c> = un accès).</summary>
    public sealed class CountingCatalog : ISymbolCatalog
    {
        private readonly ISymbolCatalog _inner;
        public CountingCatalog(ISymbolCatalog inner) => _inner = inner;
        public int AllCalls { get; private set; }
        public int FindCalls { get; private set; }
        public SymbolDefinition? Find(string key) { FindCalls++; return _inner.Find(key); }
        public IEnumerable<SymbolDefinition> All { get { AllCalls++; return _inner.All; } }
    }

    public static List<Entity> Shuffle(List<Entity> es, int seed)
    {
        var r = new Random(seed);
        return es.OrderBy(_ => r.Next()).ToList();
    }
}
