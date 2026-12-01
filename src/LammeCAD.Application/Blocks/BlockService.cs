using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Blocks;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Blocks;

/// <summary>
/// Blocs réutilisables (spec P14 § 5, ADR-0016) : création depuis la sélection d'un folio et insertion. Tout passe par
/// <see cref="ClipboardService"/> (même fragment, même repérage au collage, mêmes limites) ; aucune validation de fragment n'est dupliquée ici.
/// La création ne modifie jamais le document ; une insertion refusée ne laisse aucun <c>ChangeSet</c>.
/// </summary>
public sealed class BlockService
{
    private readonly ProjectDocument _doc;
    private readonly ClipboardService _clipboard;

    public BlockService(ProjectDocument doc, ClipboardService clipboard)
    {
        _doc = doc; _clipboard = clipboard;
    }

    /// <summary>Nom de la transaction d'insertion (aussi transmis à l'outil de collage).</summary>
    public static string InsertionName(Block block) => Text.Format("p14.l4c.tx.insert", block.Header.Name);

    /// <summary>
    /// Bloc de la sélection du folio, ou motif du refus (en-tête invalide, rien de copiable, contenu généré, limites du fragment ou du fichier).
    /// Le fragment d'un bloc ne porte ni jeton ni projet source : il n'est lié à aucun projet.
    /// </summary>
    public Result<Block, string> Create(EntityId folio, IEnumerable<EntityId> selection, BlockHeader header)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (BlockCodec.ValidateHeader(header) is { } bad) return Result<Block, string>.Fail(Text.Format("p14.l4c.header.invalid", bad));
        var r = _clipboard.CreateFragment(folio, selection);
        if (!r.IsOk) return Result<Block, string>.Fail(r.Error!);
        var block = new Block(header, r.Value! with { Token = Guid.Empty, SourceProject = "" });
        var bytes = BlockCodec.Encode(block);
        if (bytes.Length > BlockCodec.MaxBytes) return Result<Block, string>.Fail(Text.Get("p14.l4c.toolarge"));
        var check = BlockCodec.TryDecode(bytes);   // le bloc doit être relisible (limites du fragment : chaînes, coordonnées, profondeur)
        if (!check.IsOk) return Result<Block, string>.Fail(Text.Format("p14.l4c.header.invalid", check.Error));
        return Result<Block, string>.Ok(block);
    }

    /// <summary>Liens logiques (bornes, câbles, automates) du projet courant visant la source du bloc : non reproduits par le bloc (même routine que la copie).</summary>
    public int LostLinks(Block block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Fragment.CountLostLinks(_doc.Entities);
    }

    /// <summary>
    /// Insère le bloc sur le folio (miroir puis rotation autour de l'ancre, puis décalage) en une transaction « Insérer le bloc « nom » » :
    /// nouveaux équipements, repère conservé s'il est libre sinon recalculé dans la même transaction (ADR-0016 § 6), fils sans numéro.
    /// </summary>
    public PasteResult Insert(Block block, EntityId folio, Vector2 offset, int quarterTurns, bool mirror)
    {
        ArgumentNullException.ThrowIfNull(block);
        return _clipboard.Paste(block.Fragment, folio, offset, quarterTurns, mirror, InsertionName(block));
    }
}
