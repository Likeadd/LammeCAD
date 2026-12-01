using LammeCAD.Domain;
using LammeCAD.Domain.Macros;
using LammeCAD.Infrastructure.Blocks;

namespace LammeCAD.Infrastructure.Macros;

/// <summary>
/// Bibliothèque <b>utilisateur</b> de macros (spec 20 § 3) : un fichier <c>.vmacro</c> par macro (défaut <c>%APPDATA%\LammeCAD\macros</c>).
/// Fichiers non fiables : taille bornée avant lecture, <see cref="MacroCodec.TryDecode"/>, refus intégral ; écriture atomique ; nom unique
/// insensible à la casse ; fichier illisible ou en double omis et journalisé. Même moteur que les blocs (<see cref="LibraryFileStore{T,THeader}"/>).
/// </summary>
public sealed class MacroLibraryStore
{
    public const string Extension = ".vmacro";

    private static readonly LibraryFileFormat<Macro, MacroHeader> Format = new(
        Extension, MacroCodec.MaxBytes, "macro", "p20",
        MacroCodec.Encode, bytes => MacroCodec.TryDecode(bytes),
        m => m.Header, h => h.Name, MacroRules.ValidateHeader,
        (m, h) => m with { Header = h }, (h, name) => h with { Name = name });

    private readonly LibraryFileStore<Macro, MacroHeader> _store;

    /// <param name="directory">Dossier de la bibliothèque (nul : <see cref="DefaultDirectory"/>).</param>
    /// <param name="log">Journal des fichiers omis (nul : ignoré).</param>
    /// <param name="beforeReplace">Point d'observation (tests) appelé avec le temporaire complet juste avant le remplacement.</param>
    public MacroLibraryStore(string? directory = null, Action<string>? log = null, Action<string>? beforeReplace = null) =>
        _store = new LibraryFileStore<Macro, MacroHeader>(directory ?? DefaultDirectory, Format, log, beforeReplace);

    public string Directory => _store.Directory;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "macros");

    /// <summary>En-têtes des macros valides, triées par nom (au plus 1 000).</summary>
    public IReadOnlyList<MacroHeader> List() => _store.List().Select(e => e.Header).ToList();

    public Result<Macro, string> Load(string name) => _store.Load(name);

    /// <summary>Entrées (en-tête, fichier, taille, date d'écriture) triées par nom ; sert de clé de cache aux macros décodées.</summary>
    public IReadOnlyList<LibraryEntry<MacroHeader>> Entries() => _store.List();

    /// <summary>Macro d'une entrée de <see cref="Entries"/> (lecture de ce seul fichier).</summary>
    public Result<Macro, string> Load(LibraryEntry<MacroHeader> entry) => _store.Load(entry);

    public string? Save(Macro macro, bool overwrite) => _store.Save(macro, overwrite);

    /// <summary>Réécrit la macro de ce nom (modification de l'en-tête : catégorie, description, variables, repérage).</summary>
    public string? Replace(string name, Macro macro) => _store.Replace(name, macro);

    public string? Rename(string oldName, string newName) => _store.Rename(oldName, newName);

    public string? Delete(string name) => _store.Delete(name);

    /// <summary>Importe un fichier externe : décodage complet puis enregistrement (jamais une copie brute).</summary>
    public Result<Macro, string> Import(string path) => _store.Import(path);

    public string? Export(string name, string path) => _store.Export(name, path);

    /// <summary>Exporte une macro quelconque (macro de départ comprise) vers un fichier <c>.vmacro</c>.</summary>
    public string? Export(Macro macro, string path) => _store.Export(macro, path);
}
