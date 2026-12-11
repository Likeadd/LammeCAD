using LammeCAD.Application.Localization;
using LammeCAD.Application.SymbolEditing;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Blocks;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Macros;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Blocs et macros des bases : chaque base de l'utilisateur a son dossier de blocs et son dossier de macros (la base personnelle garde les dossiers
/// historiques). Seuls ceux des bases actives du projet sont proposés ; à nom égal, la base la plus prioritaire l'emporte.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Durée pendant laquelle la liste d'un dossier partagé est gardée : une rafale d'affichage (vignettes, recherche) ne relit pas le réseau.</summary>
    private static readonly TimeSpan SharedListLife = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, BlockLibraryStore> _blockStores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MacroLibraryStore> _macroStores = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long At, object List)> _sharedLists = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Le contenu d'une base a changé (symbole, bloc ou macro).</summary>
    public event Action? BaseContentChanged;

    public BlockLibraryStore BlocksOf(SymbolBase b)
    {
        var dir = b.IsPersonal ? _opt.BlocksDirectory ?? BlockLibraryStore.DefaultDirectory : Path.Combine(b.Directory, SymbolBaseRegistry.BlocksFolder);
        return _blockStores.TryGetValue(dir, out var s) ? s : _blockStores[dir] = new BlockLibraryStore(dir, Log);
    }

    public MacroLibraryStore MacrosOf(SymbolBase b)
    {
        var dir = b.IsPersonal ? _opt.MacrosDirectory ?? MacroLibraryStore.DefaultDirectory : Path.Combine(b.Directory, SymbolBaseRegistry.MacrosFolder);
        return _macroStores.TryGetValue(dir, out var s) ? s : _macroStores[dir] = new MacroLibraryStore(dir, Log);
    }

    /// <summary>Blocs de la base de travail (création, import).</summary>
    public BlockLibraryStore BlockStore => BlocksOf(WorkingBase);

    /// <summary>Macros de la base de travail (création, import).</summary>
    public MacroLibraryStore MacroStore => MacrosOf(WorkingBase);

    private IReadOnlyList<T> Listed<T>(SymbolBase b, string directory, Func<IReadOnlyList<T>> read)
    {
        if (!b.IsShared) return read();
        if (_sharedLists.TryGetValue(directory, out var hit) && Environment.TickCount64 - hit.At < SharedListLife.TotalMilliseconds) return (IReadOnlyList<T>)hit.List;
        var list = read();
        _sharedLists[directory] = (Environment.TickCount64, list);
        return list;
    }

    private static List<(SymbolBase Base, T Entry)> Merge<T>(IEnumerable<SymbolBase> bases, Func<SymbolBase, IReadOnlyList<T>> list, Func<T, string> name)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<(SymbolBase, T)>();
        foreach (var b in bases)
            foreach (var e in list(b))
                if (seen.Add(name(e))) result.Add((b, e));
        return result;
    }

    /// <summary>Blocs proposés dans ce projet, avec leur base.</summary>
    public IReadOnlyList<(SymbolBase Base, BlockEntry Entry)> BlockEntries() =>
        Merge(ActiveUserBases(), b => Listed(b, BlocksOf(b).Directory, BlocksOf(b).List), e => e.Header.Name);

    /// <summary>Macros de bibliothèque proposées dans ce projet, avec leur base (hors macros du projet et de départ).</summary>
    public IReadOnlyList<(SymbolBase Base, LibraryEntry<MacroHeader> Entry)> MacroEntries() =>
        Merge(ActiveUserBases(), b => Listed(b, MacrosOf(b).Directory, MacrosOf(b).Entries), e => e.Header.Name);

    private SymbolBase? BlockOwner(string name) => BlockEntries().FirstOrDefault(e => string.Equals(e.Entry.Header.Name, name, StringComparison.OrdinalIgnoreCase)).Base;
    private SymbolBase? MacroOwner(string name) => MacroEntries().FirstOrDefault(e => string.Equals(e.Entry.Header.Name, name, StringComparison.OrdinalIgnoreCase)).Base;

    /// <summary>Magasin où vit ce bloc (base active la plus prioritaire), sinon celui de la base de travail (qui répondra « introuvable »).</summary>
    private BlockLibraryStore BlockStoreOf(string name) => BlocksOf(BlockOwner(name) ?? WorkingBase);
    private MacroLibraryStore MacroStoreOf(string name) => MacrosOf(MacroOwner(name) ?? WorkingBase);

    /// <summary>Plusieurs bases de l'utilisateur sont actives : le nom de la base est alors affiché et demandé.</summary>
    internal bool ShowBaseNames => ActiveUserBases().Skip(1).Any();

    /// <summary>Les macros de départ appartiennent à la base livrée IEC (elles en utilisent les symboles).</summary>
    internal bool OffersStarterMacros => !_hiddenStandards.Contains(SymbolStandard.Iec);

    private SymbolBase TargetBase(string? id) => UserBases.FirstOrDefault(b => b.Id == id && b.IsAvailable) ?? WorkingBase;

    /// <summary>Champ « Enregistrer dans » des formulaires de création ; nul s'il n'y a pas de choix à faire.</summary>
    private (FormField? Field, Func<string> Id) BaseChoice()
    {
        var bases = ActiveUserBases().ToList();
        var chosen = WorkingBase;
        if (bases.Count < 2) return (null, () => chosen.Id);
        return (new FormField(Text.Get("bases.dest"), () => chosen.Name, v => chosen = bases.FirstOrDefault(b => b.Name == v) ?? chosen, bases.Select(b => b.Name).ToList()), () => chosen.Id);
    }

    /// <summary>Une base qui vient de recevoir un élément est rendue active : l'élément est proposé aussitôt.</summary>
    private void EnsureActive(SymbolBase b)
    {
        if (Doc.IsReadOnly || Doc.InTransaction || ActiveBases().Any(a => a.Id == b.Id)) return;
        SetActiveBases(ActiveBases().Select(a => a.Id).Append(b.Id));
    }

    /// <summary>
    /// Joint à la base les symboles utilisateur dont un bloc ou une macro a besoin et qu'elle n'a pas : la base se suffit à elle-même sur un autre
    /// poste. Un symbole déjà présent n'est jamais remplacé. Retourne le motif d'un échec, ou nul.
    /// </summary>
    internal string? CarrySymbols(ClipboardFragment fragment, SymbolBase into, Func<string, SymbolDefinition?> find)
    {
        var store = SymbolBases.Store(into);
        var have = store.List().Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var needed = fragment.Items.OfType<SymbolInstance>().Select(s => s.SymbolKey).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(k => k.StartsWith(SymbolEditorRules.UserPrefix, StringComparison.Ordinal) && !have.Contains(k)).Select(find).Where(d => d != null).Select(d => d!).ToList();
        foreach (var d in needed) if (store.Save(d, overwrite: false) is { } err) return err;
        if (needed.Count > 0) Log(Text.Format("bases.carried", needed.Count, into.Name));
        return null;
    }

    /// <summary>Après l'enregistrement d'un bloc ou d'une macro : symboles joints, base active, listes à jour.</summary>
    private void AfterStored(SymbolBase into, ClipboardFragment fragment)
    {
        if (CarrySymbols(fragment, into, Catalog.Find) is { } err) Refuse(err);
        EnsureActive(into);
        NoteBaseContent();
    }

    /// <summary>Contenu d'une base modifié : caches oubliés, panneau des macros et fenêtre des bases à jour.</summary>
    internal void NoteBaseContent()
    {
        _sharedLists.Clear();
        _macros?.Refresh();
        BaseContentChanged?.Invoke();
    }
}
