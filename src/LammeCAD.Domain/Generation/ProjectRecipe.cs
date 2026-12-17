
namespace LammeCAD.Domain.Generation;

/// <summary>Sous-macro à poser sur un point d'option de la macro parente.</summary>
public sealed record RecipeFill(string Point, string Macro, ValueMap Values, string Option, int Line);

/// <summary>Macro à poser sur le folio (placement automatique, côte à côte) ; <see cref="Option"/> vide = standard.</summary>
public sealed record RecipeMacro(string Name, ValueMap Values, string Option, ValueList<RecipeFill> Fills, int Line);

/// <summary>Folio à créer : nom, titre, groupe (section du dossier), option, macros dans l'ordre.</summary>
public sealed record RecipeFolio(string Name, string Title, string Group, string Option, ValueList<RecipeMacro> Macros, int Line);

/// <summary>
/// Description d'un projet à générer (V6) : propriétés du dossier, folios groupés, macros et sous-macros sur leurs points d'option. Les éléments
/// portant une option ne sont générés que si elle est choisie (projets « 150 % » : standard + options retenues).
/// </summary>
public sealed record ProjectRecipe(ValueMap Properties, ValueList<RecipeFolio> Folios)
{
    /// <summary>Options citées (ordre de première apparition, sans doublon, casse ignorée).</summary>
    public IReadOnlyList<string> Options()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        void Add(string o) { if (o.Length > 0 && seen.Add(o)) list.Add(o); }
        foreach (var f in Folios)
        {
            Add(f.Option);
            foreach (var m in f.Macros)
            {
                Add(m.Option);
                foreach (var x in m.Fills) Add(x.Option);
            }
        }
        return list;
    }

    /// <summary>Recette réduite au standard et aux options choisies (casse ignorée) ; un folio vidé de ses macros est conservé.</summary>
    public ProjectRecipe Filter(IEnumerable<string> chosen)
    {
        var keep = new HashSet<string>(chosen ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        bool In(string o) => o.Length == 0 || keep.Contains(o);
        return this with
        {
            Folios = Folios.Where(f => In(f.Option)).Select(f => f with
            {
                Macros = f.Macros.Where(m => In(m.Option)).Select(m => m with { Fills = m.Fills.Where(x => In(x.Option)).ToValueList() }).ToValueList(),
            }).ToValueList(),
        };
    }
}

