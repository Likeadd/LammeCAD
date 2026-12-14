using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Printing;

/// <summary>Image embarquée avec son usage : champ de cellule (<c>image.&lt;nom&gt;</c>, nul si le nom n'est pas adressable), logo, cartouches qui la référencent.</summary>
public sealed record ProjectImageInfo(ImageAsset Image, string? Field, bool IsLogo, IReadOnlyList<string> UsedBy)
{
    public bool InUse => IsLogo || UsedBy.Count > 0;
}

/// <summary>
/// Images du projet (logo client, logo société, certification…), jusqu'à <see cref="ProjectDocument.MaxImages"/>. Chaque action est UNE transaction ;
/// les octets sont une entrée non fiable (<see cref="ImageFormats"/>) ; refus = exception, rien n'est écrit. Une image est adressée par une cellule
/// image via <c>image.&lt;nom&gt;</c> (nom <c>[A-Za-z0-9_]{1,32}</c>, unique, « logo » réservé au logo du projet).
/// </summary>
public sealed class ProjectImageManager
{
    private readonly ProjectDocument _doc;

    public ProjectImageManager(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    public IReadOnlyList<ProjectImageInfo> List()
    {
        var logo = TitleBlocks.Logo(_doc.All<ImageAsset>(), _doc.Info);
        var defs = _doc.All<TitleBlockDefinition>().ToList();
        var editors = OpenEditors.Of(_doc);
        // image posée sur un folio : la supprimer laisserait un cadre vide
        var placed = _doc.All<FolioImage>().ToLookup(f => f.ImageId);
        return _doc.All<ImageAsset>().OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Id.ToString(), StringComparer.Ordinal).Select(i =>
        {
            var field = TitleBlocks.IsImageName(i.Name) ? TitleBlocks.ImagePrefix + i.Name : null;
            var used = field == null ? new List<string>()
                : defs.Where(d => d.Template.Cells.Any(c => c.Field.Equals(field, StringComparison.OrdinalIgnoreCase))).Select(d => d.Template.Id).ToList();
            // gabarit en cours d'édition (même non enregistré) qui désigne l'image : la suppression est refusée tant qu'il la désigne
            if (field != null)
                foreach (var ed in editors.Where(e => e.UsesField(field)))
                    if (!used.Contains(ed.Template.Id, StringComparer.OrdinalIgnoreCase)) used.Add(ed.Template.Id);
            foreach (var n in placed[i.Id].Select(f => _doc.Get<Folio>(f.FolioId)?.Number).OfType<int>().Distinct().Order())
                used.Add("folio " + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return new ProjectImageInfo(i, field, logo != null && logo.Id == i.Id, used);
        }).ToList();
    }

    private static string? CheckName(string name) =>
        !TitleBlocks.IsImageName(name) ? "nom d'image : 1 à 32 caractères parmi A-Z, a-z, 0-9 et _"
        : name.Equals("logo", StringComparison.OrdinalIgnoreCase) ? "le nom « logo » est réservé au logo du projet"
        : null;

    private bool NameTaken(string name, EntityId? except) =>
        _doc.All<ImageAsset>().Any(i => i.Id != except && i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Nom libre dérivé d'un nom de fichier (<c>logo_client</c>, puis <c>logo_client_2</c>…, « logo » évité).</summary>
    public string SuggestName(string fileName)
    {
        var b = TitleBlocks.SuggestImageName(fileName);
        if (b.Length > 28) b = b[..28];
        var n = b;
        for (int k = 2; CheckName(n) != null || NameTaken(n, null); k++) n = $"{b}_{k}";
        return n;
    }

    /// <summary>Ajoute une image (nom vide = dérivé du fichier) ; format, taille, dimensions, nom, doublon ou 8 images atteintes = <see cref="ArgumentException"/> / <see cref="InvalidOperationException"/>.</summary>
    public ImageAsset Add(byte[] data, string fileName, string? name = null)
    {
        var n = string.IsNullOrWhiteSpace(name) ? SuggestName(fileName) : name.Trim();
        if (CheckName(n) is { } bad) throw new ArgumentException(bad);
        if (NameTaken(n, null)) throw new ArgumentException($"une image nommée « {n} » existe déjà");
        if (_doc.All<ImageAsset>().Count() >= ProjectDocument.MaxImages) throw new InvalidOperationException($"plus de {ProjectDocument.MaxImages} images embarquées");
        var created = ImageFormats.Create(data, fileName);
        if (!created.IsOk) throw new ArgumentException(created.Error);
        var image = created.Value! with { Name = n };
        using var tx = _doc.Begin("Ajouter l'image « " + n + " »");
        tx.Add(image);
        tx.Commit();
        return image;
    }

    private ImageAsset Get(EntityId id) => _doc.Get<ImageAsset>(id) ?? throw new ArgumentException($"image inconnue : {id}");

    /// <summary>
    /// Renomme l'image ; les cellules des cartouches du projet qui la désignaient suivent (<c>image.ancien</c> → <c>image.nouveau</c>), dans la même transaction.
    /// </summary>
    public ImageAsset Rename(EntityId id, string newName)
    {
        var img = Get(id);
        var n = (newName ?? "").Trim();
        if (CheckName(n) is { } bad) throw new ArgumentException(bad);
        if (NameTaken(n, id)) throw new ArgumentException($"une image nommée « {n} » existe déjà");
        if (img.Name == n) return img;
        var renamed = img with { Name = n };
        var oldField = TitleBlocks.ImagePrefix + img.Name;
        using var tx = _doc.Begin("Renommer l'image « " + img.Name + " »");
        tx.Update(renamed);
        if (TitleBlocks.IsImageName(img.Name))
            foreach (var d in _doc.All<TitleBlockDefinition>().ToList())
                if (d.Template.Cells.Any(c => c.Field.Equals(oldField, StringComparison.OrdinalIgnoreCase)))
                {
                    var cells = d.Template.Cells.Select(c => c.Field.Equals(oldField, StringComparison.OrdinalIgnoreCase) ? c with { Field = TitleBlocks.ImagePrefix + n } : c).ToValueList();
                    tx.Update(d with { Template = d.Template with { Cells = cells } });
                }
        tx.Commit();
        if (TitleBlocks.IsImageName(img.Name))
            foreach (var ed in OpenEditors.Of(_doc)) ed.RenameField(oldField, TitleBlocks.ImagePrefix + n);   // éditeurs ouverts : leurs cellules suivent aussi
        return renamed;
    }

    /// <summary>Remplace les octets (même identifiant, même nom : les cellules et le logo suivent) ; octets refusés = <see cref="ArgumentException"/>.</summary>
    public ImageAsset Replace(EntityId id, byte[] data)
    {
        var img = Get(id);
        var created = ImageFormats.Create(data, img.Name);
        if (!created.IsOk) throw new ArgumentException(created.Error);
        var replaced = created.Value! with { Id = img.Id, Name = img.Name };
        using var tx = _doc.Begin("Remplacer l'image « " + img.Name + " »");
        tx.Update(replaced);
        tx.Commit();
        return replaced;
    }

    /// <summary>Supprime l'image si aucune cellule ni le logo ne l'utilise ; sinon <see cref="InvalidOperationException"/> (cartouches listés).</summary>
    public void Remove(EntityId id)
    {
        var img = Get(id);
        var info = List().First(i => i.Image.Id == id);
        if (info.InUse)
        {
            var why = new List<string>();
            if (info.IsLogo) why.Add("logo du projet");
            if (info.UsedBy.Count > 0) why.Add("cartouches ou folios : " + string.Join(", ", info.UsedBy));
            throw new InvalidOperationException($"l'image « {img.Name} » est utilisée ({string.Join(" ; ", why)})");
        }
        using var tx = _doc.Begin("Supprimer l'image « " + img.Name + " »");
        tx.Remove(id);
        tx.Commit();
    }
}
