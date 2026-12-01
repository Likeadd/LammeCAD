using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Printing;

/// <summary>Demande de « Nouvelle révision » : <see cref="Index"/> vide = indice suivant ; <see cref="Date"/> = <c>aaaa-mm-jj</c> (fournie par l'appelant, jamais l'horloge) ; <see cref="PerFolio"/> = reporter l'indice sur les folios modifiés.</summary>
public sealed record NewRevisionRequest(string Index, string Date, string Author, string Description, bool PerFolio = true);

/// <summary>
/// Logo et tableau de révisions du cartouche (une transaction = une étape d'annulation chacun). Les octets d'image sont une entrée non fiable :
/// format, taille et dimensions sont vérifiés par <see cref="ImageFormats"/> avant toute écriture ; refus = <see cref="ArgumentException"/>, rien n'est écrit.
/// </summary>
public sealed class TitleBlockEditor
{
    private readonly ProjectDocument _doc;

    public TitleBlockEditor(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    /// <summary>Logo courant du projet, ou nul.</summary>
    public ImageAsset? Logo => TitleBlocks.Logo(_doc.All<ImageAsset>(), _doc.Info);

    /// <summary>Remplace le logo du projet (ancienne image retirée en même temps : aucune image orpheline).</summary>
    public ImageAsset SetLogo(byte[] data, string name)
    {
        var created = ImageFormats.Create(data, name);
        if (!created.IsOk) throw new ArgumentException(created.Error);
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var image = created.Value!;
        var old = Logo;
        using var tx = _doc.Begin("Logo du cartouche");
        if (old != null) tx.Remove(old.Id);
        tx.Add(image);
        tx.Update(info with { Settings = info.Settings.With(TitleBlocks.SettingLogo, image.Id.ToString()) });
        tx.Commit();
        return image;
    }

    /// <summary>Retire le logo (réglage et image) ; retourne faux s'il n'y en avait pas (aucune transaction).</summary>
    public bool RemoveLogo()
    {
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var old = Logo;
        bool hasSetting = info.Settings.ContainsKey(TitleBlocks.SettingLogo);
        if (old == null && !hasSetting) return false;
        using var tx = _doc.Begin("Retirer le logo du cartouche");
        if (old != null) tx.Remove(old.Id);
        if (hasSetting) tx.Update(info with { Settings = info.Settings.Without(TitleBlocks.SettingLogo) });
        tx.Commit();
        return true;
    }

    /// <summary>
    /// Ajoute une ligne au tableau de révisions et, si demandé, porte le nouvel indice sur les folios dont le contenu a changé depuis la révision
    /// précédente (empreinte différente ou absente ; aucun folio n'a d'empreinte avant la première révision : tous sont alors concernés).
    /// Indice déjà utilisé, champ invalide ou 200 lignes atteintes : <see cref="ArgumentException"/> ; une seule transaction (annulable d'un coup).
    /// </summary>
    public DrawingRevision NewRevision(NewRevisionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var index = string.IsNullOrWhiteSpace(request.Index) ? DrawingRevisions.NextIndex(DrawingRevisions.Current(info)) : request.Index.Trim();
        var folios = _doc.Folios.ToList();
        var previous = info.Revisions.Count > 0 ? info.Revisions[^1].Fingerprints : ValueMap.Empty;
        var computed = DrawingRevisions.Fingerprints(folios, _doc.Entities);
        var prints = ValueMap.Empty;
        foreach (var f in folios) prints = prints.With(f.Id.ToString(), computed[f.Id]);
        var row = new DrawingRevision(index, request.Date ?? "", (request.Author ?? "").Trim(), (request.Description ?? "").Trim(), prints);
        if (DrawingRevisions.Check(row) is { } bad) throw new ArgumentException(bad);
        if (info.Revisions.Any(r => r.Index.Equals(index, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException($"l'indice « {index} » existe déjà");
        if (info.Revisions.Count >= DrawingRevisions.MaxRevisions) throw new ArgumentException($"plus de {DrawingRevisions.MaxRevisions} révisions");
        // seules les empreintes de la dernière ligne servent : celles des lignes précédentes sont vidées (volume borné, revue P23 m3)
        var rows = info.Revisions.Select(r => r.Fingerprints.Count == 0 ? r : r with { Fingerprints = ValueMap.Empty }).ToValueList().Add(row);
        using var tx = _doc.Begin("Nouvelle révision " + index);
        tx.Update(info with { Revisions = rows });
        if (request.PerFolio)
            foreach (var f in folios)
                if (!previous.TryGetValue(f.Id.ToString(), out var before) || before != prints[f.Id.ToString()])
                    if (f.Revision != index) tx.Update(f with { Revision = index });
        tx.Commit();
        return row;
    }

    /// <summary>Folios modifiés depuis la dernière révision (aucune révision : tous).</summary>
    public IReadOnlyList<Folio> ModifiedSinceLastRevision()
    {
        var info = _doc.Info;
        var previous = info is { Revisions.Count: > 0 } ? info.Revisions[^1].Fingerprints : ValueMap.Empty;
        var folios = _doc.Folios.ToList();
        var now = DrawingRevisions.Fingerprints(folios, _doc.Entities);
        return folios.Where(f => !previous.TryGetValue(f.Id.ToString(), out var p) || p != now[f.Id]).ToList();
    }
}
