using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Power;

/// <summary>Constructeurs et scénarios communs (spec phase 7 § Critères d'acceptation).</summary>
internal static class PowerKit
{
    public static Board B(string tag, double ks = 1, int phases = 3, double rated = 0, EntityId? supply = null) =>
        new() { Id = EntityId.New(), Tag = tag, Ks = ks, PhaseCount = phases, RatedCurrent = rated, SupplyCircuit = supply };

    public static Circuit C(Board b, string tag, double kw, int n = 1, double pf = 1, double ku = 1, double eta = 1, PhaseSet ph = PhaseSet.None,
        bool locked = false, LoadKind kind = LoadKind.Other, double? imposed = null, double rating = 0) => new()
        {
            Id = EntityId.New(), BoardId = b.Id, Tag = tag, Designation = $"Départ {tag}", PhaseCount = n, Phases = ph, PhasesLocked = locked,
            Load = new CircuitLoad { Kind = kind, Power = kw, PowerFactor = pf, Ku = ku, Efficiency = eta, DesignCurrent = imposed },
            Protection = new CircuitProtection { Rating = rating, Curve = "C", BreakingCapacity = 6 },
            Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "C" },
        };

    /// <summary>
    /// TD doré (U = 400 V, V = 230 V, Ks = 0,8) : 9 mono (C8 verrouillé L1, C9 verrouillé L2, 7 à affecter), 3 tri
    /// (C12 chauffage 9 kW, M1 moteur 7,5 kW cos 0,85 η 0,9 Ku 0,75, M2 moteur 4 kW cos 0,8 η 0,85). Créés dans le désordre.
    /// </summary>
    public static (List<Entity> Es, Board Td, Dictionary<string, Circuit> C) GoldenTd()
    {
        var td = B("TD1", ks: 0.8, rated: 63);
        var cs = new[]
        {
            C(td, "M2", 4, n: 3, pf: 0.8, eta: 0.85, kind: LoadKind.Motor, rating: 10),
            C(td, "C5", 3.68, ku: 0.3, kind: LoadKind.Socket, rating: 16),
            C(td, "C1", 1.2, kind: LoadKind.Lighting, rating: 10),
            C(td, "C9", 4.6, ku: 0.5, ph: PhaseSet.L2, locked: true, rating: 20),
            C(td, "C12", 9, n: 3, kind: LoadKind.Heating, rating: 16),
            C(td, "C3", 3.68, ku: 0.5, kind: LoadKind.Socket, rating: 16),
            C(td, "C7", 2.5, kind: LoadKind.Heating, rating: 16),
            C(td, "C2", 0.8, kind: LoadKind.Lighting, rating: 10),
            C(td, "M1", 7.5, n: 3, pf: 0.85, ku: 0.75, eta: 0.9, kind: LoadKind.Motor, rating: 16),
            C(td, "C8", 3, ph: PhaseSet.L1, locked: true, rating: 16),
            C(td, "C4", 3.68, ku: 0.4, kind: LoadKind.Socket, rating: 16),
            C(td, "C6", 2, kind: LoadKind.Heating, rating: 10),
        };
        var es = new List<Entity> { td };
        es.AddRange(cs);
        return (es, td, cs.ToDictionary(c => c.Tag));
    }

    public static EntityId Id(Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        return new EntityId(new Guid(b));
    }

    /// <summary>1-4 tableaux (hiérarchie aléatoire, boucles possibles), 0-30 circuits variés, verrous, courants imposés.</summary>
    public static List<Entity> Scenario(Random r)
    {
        var es = new List<Entity>();
        var boards = new List<Board>();
        int nb = r.Next(1, 5);
        for (int i = 0; i < nb; i++)
            boards.Add(new Board { Id = Id(r), Tag = r.Next(4) == 0 ? "TD" : $"TD{r.Next(1, 12)}", Ks = r.Next(1, 11) / 10.0, PhaseCount = r.Next(5) == 0 ? 1 : 3, RatedCurrent = r.Next(3) * 40 });
        var circuits = new List<Circuit>();
        int nc = r.Next(0, 31);
        for (int i = 0; i < nc; i++)
        {
            var b = boards[r.Next(nb)];
            int n = r.Next(4) == 0 ? 3 : r.Next(5) == 0 ? 2 : 1;
            bool locked = r.Next(4) == 0;
            var ph = PhaseSet.None;
            if (locked || r.Next(3) == 0)
                ph = n == 3 ? PhaseSet.All : n == 2 ? new[] { PhaseSet.L1 | PhaseSet.L2, PhaseSet.L2 | PhaseSet.L3, PhaseSet.L1 | PhaseSet.L3 }[r.Next(3)]
                    : new[] { PhaseSet.L1, PhaseSet.L2, PhaseSet.L3 }[r.Next(3)];
            circuits.Add(new Circuit
            {
                Id = Id(r), BoardId = b.Id, Tag = $"C{r.Next(1, 40)}", Order = r.Next(3), PhaseCount = n, Phases = ph, PhasesLocked = locked,
                Load = new CircuitLoad
                {
                    Kind = (LoadKind)r.Next(5), Power = Math.Round(r.NextDouble() * 20, 2), PowerFactor = 0.5 + (r.Next(6) / 10.0),
                    Ku = r.Next(11) / 10.0, Efficiency = 0.7 + (r.Next(4) / 10.0), DesignCurrent = r.Next(8) == 0 ? r.Next(1, 50) : null,
                },
                Protection = new CircuitProtection { Kind = (ProtectionKind)r.Next(6), Rating = r.Next(0, 5) * 10, Curve = "C" },
                Cable = new CircuitCable { Reference = "R2V", CrossSection = r.Next(0, 4) * 2.5, Length = r.Next(0, 80) },
            });
        }
        // hiérarchie : certains tableaux alimentés par un circuit (boucles possibles)
        for (int i = 0; i < nb && circuits.Count > 0; i++)
            if (r.Next(2) == 0) boards[i] = boards[i] with { SupplyCircuit = circuits[r.Next(circuits.Count)].Id };
        es.AddRange(boards);
        es.AddRange(circuits);
        if (r.Next(6) == 0) es.Add(new Circuit { Id = Id(r), BoardId = Id(r), Tag = "orphelin" });
        return es;
    }

    /// <summary>Vrais symboles unifilaires du dépôt (assets/symbols/iec/sld_*.json).</summary>
    public static InMemorySymbolCatalog SldCatalog()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LammeCAD.slnx"))) d = d.Parent;
        if (d == null) throw new DirectoryNotFoundException("racine du dépôt introuvable");
        var catalog = new InMemorySymbolCatalog();
        foreach (var f in Directory.GetFiles(Path.Combine(d.FullName, "assets", "symbols", "iec"), "sld_*.json").Order(StringComparer.Ordinal))
            foreach (var s in SymbolJson.ParseLibrary(File.ReadAllText(f)).Symbols) catalog.Add(s);
        return catalog;
    }
}
