using LammeCAD.Application.Cables;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Reports;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.TestSupport;

/// <summary>Projet d'exemple des folios de fin de dossier : un bornier de 30 bornes, 12 câbles, 80 fils numérotés, des composants avec articles (données fictives).</summary>
internal sealed class EndFolioProject
{
    public ProjectDocument Doc { get; } = ProjectDocument.CreateNew("Exemple fin de dossier");
    public InMemorySymbolCatalog Catalog { get; } = ElectricalScene.Catalog();
    public InMemoryArticleCatalog Articles { get; } = new(new[]
    {
        new Article { Reference = "DEMO-BORNE-4", Manufacturer = "Fabricant fictif A", Designation = "Borne à vis 4 mm² traversante", Unit = ArticleUnit.Piece },
        new Article { Reference = "DEMO-CONT-9", Manufacturer = "Fabricant fictif B", Designation = "Contacteur 9 A, bobine 24 V", Unit = ArticleUnit.Piece },
        new Article { Reference = "DEMO-DISJ-16", Manufacturer = "Fabricant fictif B", Designation = "Disjoncteur modulaire 1P 16 A courbe C", Unit = ArticleUnit.Piece },
    });
    public PotentialService Potentials { get; }
    public TerminalService Terminals { get; }
    public CableService Cables { get; }
    public EndFolioService Service { get; }
    public EntityId Folio { get; }
    public TerminalStrip X1 { get; private set; } = null!;
    public TerminalStrip X2 { get; private set; } = null!;

    public EndFolioProject(int terminals = 30, int cables = 12, int wires = 80)
    {
        Potentials = new PotentialService(Doc, Catalog);
        Terminals = new TerminalService(Doc, Catalog, Potentials);
        Cables = new CableService(Doc, Catalog, Potentials);
        Service = new EndFolioService(Doc, Catalog, Potentials, () => Articles);
        Folio = Doc.Folios.First().Id;

        var scene = ElectricalScene.DrawCabling(Doc, Folio, terminals);
        X1 = Terminals.CreateStrip("X1");
        X2 = Terminals.CreateStrip("X2");
        var t1 = Terminals.AddTerminals(X1.Id, terminals);
        var t2 = Terminals.AddTerminals(X2.Id, 6);
        Terminals.LinkSymbols(t1.Select(t => t.Id).ToList(), scene.Top.Select(s => s.Id).ToList());
        Terminals.LinkSymbols(t2.Select(t => t.Id).ToList(), scene.Bottom.Take(6).Select(s => s.Id).ToList());

        using (var tx = Doc.Begin("fixture"))
        {
            foreach (var t in Doc.All<Terminal>().Where(t => t.StripId == X1.Id)) tx.Update(t with { ArticleRef = "DEMO-BORNE-4" });
            // 30 fils dessinés numérotés puis fils supplémentaires jusqu'à `wires`
            int n = 0;
            foreach (var w in scene.Wires) tx.Update(w with { Number = (++n).ToString() });
            for (; n < wires;)
            {
                n++;
                double x = 20 + ((n % 40) * 9);
                tx.Add(new Wire { Id = EntityId.New(), FolioId = Folio, Points = ValueList.Of(new Point2(x, 230), new Point2(x, 250)), WireType = "H07V-K 1,5 mm²", Number = n.ToString() });
            }
            for (int k = 1; k <= 3; k++) tx.Add(new Component { Id = EntityId.New(), Tag = "K" + k, FunctionCode = "K", ArticleRef = "DEMO-CONT-9" });
            tx.Add(new Component { Id = EntityId.New(), Tag = "F1", FunctionCode = "F", ArticleRef = "DEMO-DISJ-16" });
            tx.Commit();
        }
        for (int i = 1; i <= cables; i++)
        {
            var c = Cables.Create(new CableSpec($"W{i:00}", 4, 1.5, true), "H07RN-F", X1.Id, X2.Id);
            if (i % 2 == 0)
            {
                using var tx = Doc.Begin("longueur");
                tx.Update(Doc.Get<Cable>(c.Id)! with { Length = 10 + i });
                tx.Commit();
            }
        }
        Cables.AssignWires(Doc.All<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).First().Id, scene.Wires.Take(4).Select(w => w.Id).ToList());
    }

    public Dictionary<EntityId, string> Snapshot() => Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    /// <summary>Folios générés d'un groupe (ordre des pages).</summary>
    public List<Folio> GroupFolios(string group) => Doc.Folios.Where(f => LammeCAD.Domain.Reports.EndFolioMarks.GroupOf(f) is { } g && LammeCAD.Domain.Reports.EndFolioMarks.BaseOf(g) == group).OrderBy(f => f.Number).ToList();

    /// <summary>
    /// Folio généré ANCIEN (sans relevé des éléments générés, comme un projet d'une version antérieure) dont une entité générée est retouchée :
    /// ce cas bloque encore la mise à jour (refus, puis détachement sur demande).
    /// </summary>
    public void MakeLegacyAndEdit(EntityId folioId)
    {
        var folio = Doc.Get<Folio>(folioId)!;
        var generated = Doc.EntitiesOf(folioId).OfType<TextItem>().First(t => t.Layer.StartsWith("gen.", StringComparison.Ordinal));
        using var tx = Doc.Begin("ancien folio retouché");
        tx.Update(folio with { Properties = folio.Properties.Without(LammeCAD.Domain.Reports.EndFolioMarks.ItemsKey) });
        tx.Update(generated with { Text = generated.Text + " (retouché)" });
        tx.Commit();
    }

    public string StripGroup(TerminalStrip s) => "terminal:" + s.Id;
}
