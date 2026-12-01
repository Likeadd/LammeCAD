namespace LammeCAD.Application.Navigation;

/// <summary>Domaine de la seconde rangée de la barre supérieure : identifiant stable, clé de titre, menus du registre (valeurs françaises de <c>CommandDef.Menu</c>).</summary>
public sealed record NavDomain(string Id, string TitleKey, IReadOnlyList<string> Menus);

/// <summary>Répartition pure des menus du registre dans les neuf domaines (spec 18 § 4). Tout menu non listé appartient au domaine « Projet ».</summary>
public static class NavigationCatalog
{
    private static NavDomain D(string id, params string[] menus) => new(id, "nav." + id, menus);

    public static IReadOnlyList<NavDomain> Domains { get; } = new[]
    {
        D("project", "Fichier", "Édition", "Affichage", "Révisions", "Outils", "Fenêtre", "Aide"),
        D("schematic", "Insertion", "Tableaux et circuits"),
        D("components", "Composants", "Catalogue d'articles"),
        D("terminals", "Borniers/Connecteurs"),
        D("wires", "Fils/Câbles"),
        D("plc", "Automates"),
        D("layout", "Implantation"),
        D("reports", "Rapports"),
        D("verification", "Vérification"),
    };

    public static NavDomain? Find(string? id) => Domains.FirstOrDefault(d => d.Id == id);

    public static NavDomain DomainOf(string menu) => Domains.FirstOrDefault(d => d.Menus.Contains(menu)) ?? Domains[0];

    /// <summary>Identifiants des commandes d'un domaine : menus dans l'ordre du domaine (menus non listés à la fin), puis ordre d'entrée.</summary>
    public static IReadOnlyList<string> CommandsOf(NavDomain domain, IEnumerable<(string Id, string Menu)> commands)
    {
        int Rank(string menu)
        {
            for (int i = 0; i < domain.Menus.Count; i++)
                if (domain.Menus[i] == menu) return i;
            return domain.Menus.Count;
        }
        return commands.Where(c => DomainOf(c.Menu).Id == domain.Id).OrderBy(c => Rank(c.Menu)).Select(c => c.Id).ToList();
    }
}
