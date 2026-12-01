using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;

namespace LammeCAD.Infrastructure.Blocks;

/// <summary>Bloc de la bibliothèque : en-tête (faisant foi pour le nom) et nom du fichier <c>.vblock</c> dans le dossier de la bibliothèque.</summary>
public sealed record BlockEntry(BlockHeader Header, string FileName);

/// <summary>
/// Bibliothèque <b>utilisateur</b> de blocs (spec P14 § 5) : un fichier <c>.vblock</c> par bloc dans un dossier (défaut
/// <c>%APPDATA%\LammeCAD\blocks</c>) ; les blocs ne sont pas stockés dans le projet. Les fichiers sont non fiables : taille bornée avant
/// lecture, <see cref="BlockCodec.TryDecode"/>, refus intégral. Toute écriture = temporaire dans le même dossier puis remplacement ;
/// échec = destination inchangée, temporaire supprimé, message (jamais d'exception vers l'appelant pour une erreur de fichier).
/// Nom unique (ordinal, insensible à la casse) ; fichier illisible ou en double : omis de <see cref="List"/> et journalisé.
/// Le comportement est celui de <see cref="LibraryFileStore{T,THeader}"/> (partagé avec les macros, spec 20).
/// </summary>
public sealed class BlockLibraryStore
{
    public const string Extension = ".vblock";
    public const int MaxListed = LibraryFileStore<Block, BlockHeader>.MaxListed, MaxScanned = LibraryFileStore<Block, BlockHeader>.MaxScanned, MaxStem = LibraryFileNames.MaxStem;
    /// <summary>Octets lus (hors index) par balayage de la bibliothèque.</summary>
    public const long MaxScanBytes = LibraryFileStore<Block, BlockHeader>.MaxScanBytes;

    private static readonly LibraryFileFormat<Block, BlockHeader> Format = new(
        Extension, BlockCodec.MaxBytes, "bloc", "p14.l4c",
        BlockCodec.Encode, bytes => BlockCodec.TryDecode(bytes),
        b => b.Header, h => h.Name, BlockCodec.ValidateHeader,
        (b, h) => b with { Header = h }, (h, name) => h with { Name = name });

    private readonly LibraryFileStore<Block, BlockHeader> _store;

    /// <summary>Diagnostic/tests : nombre de fichiers lus et décodés depuis la création du magasin.</summary>
    internal int FilesDecoded => _store.FilesDecoded;

    /// <param name="directory">Dossier de la bibliothèque (nul : <see cref="DefaultDirectory"/>).</param>
    /// <param name="log">Journal des fichiers omis (nul : ignoré).</param>
    /// <param name="beforeReplace">Point d'observation (tests) appelé avec le temporaire complet juste avant le remplacement ; peut lever une exception d'E/S.</param>
    public BlockLibraryStore(string? directory = null, Action<string>? log = null, Action<string>? beforeReplace = null) =>
        _store = new LibraryFileStore<Block, BlockHeader>(directory ?? DefaultDirectory, Format, log, beforeReplace);

    public string Directory => _store.Directory;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LammeCAD", "blocks");

    /// <summary>Blocs valides, triés par nom ; au plus <see cref="MaxListed"/>. Illisible ou en double : omis et journalisé.</summary>
    public IReadOnlyList<BlockEntry> List() => _store.List().Select(e => new BlockEntry(e.Header, e.FileName)).ToList();

    /// <summary>Bloc de ce nom (insensible à la casse) ou motif du refus.</summary>
    public Result<Block, string> Load(string name) => _store.Load(name);

    /// <summary>Enregistre le bloc ; nom déjà pris sans <paramref name="overwrite"/> = refus. Retourne le motif du refus, nul si écrit.</summary>
    public string? Save(Block block, bool overwrite) => _store.Save(block, overwrite);

    /// <summary>Renomme (réécrit l'en-tête du même fichier, atomiquement). Nouveau nom invalide ou déjà pris par un autre bloc = refus.</summary>
    public string? Rename(string oldName, string newName) => _store.Rename(oldName, newName);

    public string? Delete(string name) => _store.Delete(name);

    /// <summary>Importe un fichier externe : taille bornée, <see cref="BlockCodec.TryDecode"/>, puis <see cref="Save"/> (jamais une copie brute).</summary>
    public Result<Block, string> Import(string path) => _store.Import(path);

    /// <summary>Exporte le bloc vers <paramref name="path"/> (encodage canonique, écriture atomique).</summary>
    public string? Export(string name, string path) => _store.Export(name, path);

    /// <summary>Identifiant ASCII dérivé du nom (minuscules, chiffres, tirets), évitant les noms réservés de Windows.</summary>
    internal static string Stem(string name) => LibraryFileNames.Stem(name, "bloc");
}
