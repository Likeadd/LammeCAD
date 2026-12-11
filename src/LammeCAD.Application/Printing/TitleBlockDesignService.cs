using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Printing;

/// <summary>
/// Éditeurs de cartouche ouverts par document (références faibles, éditeurs fermés ignorés) : la gestion des images du projet y suit les renommages
/// et refuse de supprimer une image que le gabarit en cours d'édition désigne encore.
/// </summary>
internal static class OpenEditors
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ProjectDocument, List<WeakReference<TitleBlockDesigner>>> Table = new();

    public static void Register(ProjectDocument doc, TitleBlockDesigner d)
    {
        var list = Table.GetOrCreateValue(doc);
        lock (list)
        {
            list.RemoveAll(w => !w.TryGetTarget(out var x) || x.IsClosed);
            list.Add(new WeakReference<TitleBlockDesigner>(d));
        }
    }

    public static IReadOnlyList<TitleBlockDesigner> Of(ProjectDocument doc)
    {
        if (!Table.TryGetValue(doc, out var list)) return [];
        lock (list) return list.Select(w => w.TryGetTarget(out var x) ? x : null).Where(x => x is { IsClosed: false }).Select(x => x!).ToList();
    }
}

/// <summary>Cartouche proposé à l'édition : intégré (copie sous un nouvel identifiant) ou définition du projet (modifiée en place).</summary>
public sealed record TitleBlockSource(string Id, string Name, bool BuiltIn);

/// <summary>Champ proposé à une cellule, avec sa valeur réelle dans le projet (aperçu).</summary>
public sealed record TitleBlockFieldInfo(string Field, string Group, string Value);

/// <summary>
/// Cycle de vie d'un cartouche édité graphiquement : ouverture d'un <see cref="TitleBlockDesigner"/>, catalogue de champs avec valeurs réelles,
/// aperçu, enregistrement dans le projet (définition embarquée, UNE transaction) et export <c>.vtb</c>. La validation <see cref="TitleBlocks.Validate"/>
/// s'applique avant toute écriture : refus = <see cref="ArgumentException"/>, rien n'est écrit.
/// </summary>
public sealed class TitleBlockDesignService
{
    private readonly ProjectDocument _doc;

    public TitleBlockDesignService(ProjectDocument doc) => _doc = doc ?? throw new ArgumentNullException(nameof(doc));

    private IReadOnlyList<TitleBlockDefinition> Definitions => _doc.All<TitleBlockDefinition>().OrderBy(d => d.Template.Id, StringComparer.Ordinal).ToList();

    /// <summary>Cartouches et pages de garde intégrés, puis définitions du projet.</summary>
    public IReadOnlyList<TitleBlockSource> Sources() =>
        TitleBlocks.AllBuiltIns.Select(t => new TitleBlockSource(t.Id, t.Id, true))
            .Concat(Definitions.Select(d => new TitleBlockSource(d.Template.Id, d.Name.Length > 0 ? d.Name : d.Template.Id, false))).ToList();

    private IEnumerable<string> TakenIds(EntityId? except) =>
        TitleBlocks.AllBuiltIns.Select(t => t.Id)
            .Concat(_doc.All<TitleBlockDefinition>().Where(d => d.Id != except).Select(d => d.Template.Id));

    /// <summary>Premier identifiant libre de la forme <c>base</c>, <c>base-2</c>, <c>base-3</c>… (≤ 32 caractères).</summary>
    public string FreeId(string baseId)
    {
        var taken = new HashSet<string>(TakenIds(null), StringComparer.OrdinalIgnoreCase);
        var b = new string((baseId ?? "").ToLowerInvariant().Select(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '-').ToArray()).Trim('-');
        if (b.Length == 0) b = "cartouche";
        if (b.Length > 28) b = b[..28].TrimEnd('-');
        if (!taken.Contains(b) && !TitleBlocks.IsBuiltInId(b)) return b;
        for (int n = 2; ; n++)
        {
            var c = $"{b}-{n}";
            if (!taken.Contains(c)) return c;
        }
    }

    /// <summary>
    /// Éditeur sur <paramref name="sourceId"/> : définition du projet = modification en place (identifiant figé) ; cartouche intégré = copie sous un
    /// identifiant libre ; nul ou vide = cartouche vierge 180 × 28 mm. Identifiant inconnu = <see cref="ArgumentException"/>.
    /// </summary>
    public TitleBlockDesigner Open(string? sourceId)
    {
        var def = string.IsNullOrWhiteSpace(sourceId) ? null : Definitions.FirstOrDefault(d => d.Template.Id.Equals(sourceId.Trim(), StringComparison.OrdinalIgnoreCase));
        TitleBlockDesigner d;
        if (def != null) d = new TitleBlockDesigner(def.Template, def.Name.Length > 0 ? def.Name : def.Template.Id, def.Id, TakenIds(def.Id));
        else if (string.IsNullOrWhiteSpace(sourceId))
            d = new TitleBlockDesigner(new TitleBlockTemplate(FreeId("cartouche"), 180, 28, 15, 15, ValueList<Rect2>.Empty, ValueList<TitleBlockCell>.Empty), "", null, TakenIds(null));
        else
        {
            var builtIn = TitleBlocks.Find(sourceId, Array.Empty<TitleBlockDefinition>()) ?? throw new ArgumentException($"cartouche inconnu : {sourceId}", nameof(sourceId));
            var id = FreeId(builtIn.Id + "-perso");
            d = new TitleBlockDesigner(builtIn with { Id = id }, id, null, TakenIds(null));
        }
        d.PreviewFields = PreviewFields(null);
        OpenEditors.Register(_doc, d);
        return d;
    }

    /// <summary>Valeurs réelles du projet pour l'aperçu : folio donné (défaut : le premier).</summary>
    public ValueMap PreviewFields(Folio? folio)
    {
        var f = folio ?? _doc.Folios.FirstOrDefault();
        return f == null ? ValueMap.Empty : TitleBlocks.Fields(_doc.Info, f, _doc.Folios.Count());
    }

    /// <summary>Champs disponibles (fixes, variables du projet, images) avec leur valeur actuelle ; les images sont listées par <c>image.logo</c> et <c>image.&lt;nom&gt;</c>.</summary>
    public IReadOnlyList<TitleBlockFieldInfo> AvailableFields(Folio? folio = null)
    {
        var values = PreviewFields(folio);
        string V(string k) => values.TryGetValue(k, out var v) ? v : "";
        var list = new List<TitleBlockFieldInfo>();
        foreach (var k in TitleBlocks.KnownFields)
        {
            if (k == TitleBlocks.ImageLogoField) continue;
            var group = k.Split('.')[0];
            list.Add(new TitleBlockFieldInfo(k, group, V(k)));
        }
        foreach (var kv in values.Where(kv => kv.Key.StartsWith(TitleBlocks.VariablePrefix, StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            list.Add(new TitleBlockFieldInfo(kv.Key, "var", kv.Value));
        var logo = TitleBlocks.Logo(_doc.All<ImageAsset>(), _doc.Info);
        list.Add(new TitleBlockFieldInfo(TitleBlocks.ImageLogoField, "image", logo == null ? "" : Describe(logo)));
        foreach (var img in _doc.All<ImageAsset>().Where(i => TitleBlocks.IsImageName(i.Name)).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
            list.Add(new TitleBlockFieldInfo(TitleBlocks.ImagePrefix + img.Name, "image", Describe(img)));
        return list;
    }

    private static string Describe(ImageAsset i) => $"{i.Name} ({i.PixelWidth} × {i.PixelHeight} px)";

    /// <summary>
    /// Éléments de l'aperçu : le cartouche posé à l'origine (aucun décalage), valeurs du projet, logo et images embarquées. Le dessin est celui de
    /// <see cref="TitleBlocks.Draw"/> (même que l'écran, le PDF et le DXF).
    /// </summary>
    public ValueList<DrawItem> Preview(TitleBlockTemplate template, ValueMap? fields = null)
    {
        var t = template with { RightOffset = 0, BottomOffset = 0 };
        var images = _doc.All<ImageAsset>().ToList();
        return TitleBlocks.Draw(t, fields ?? PreviewFields(null), t.Width, t.Height, TitleBlocks.Logo(images, _doc.Info), images, DrawingThemes.Of(_doc.Info));
    }

    /// <summary>
    /// Enregistre le gabarit comme définition du projet (une étape d'annulation du projet) : nouvelle définition ou mise à jour de celle ouverte.
    /// Anomalies = <see cref="ArgumentException"/> (liste dans le message), rien n'est écrit ; une cellule <c>image.nom</c> sans image de ce nom est une anomalie.
    /// Définition supprimée du projet depuis l'ouverture : <see cref="InvalidOperationException"/>, sauf <paramref name="asNew"/> (enregistrer comme nouveau
    /// cartouche, l'identifiant du gabarit devant alors être libre). Retourne la définition.
    /// </summary>
    public TitleBlockDefinition Save(TitleBlockDesigner designer, bool asNew = false)
    {
        ArgumentNullException.ThrowIfNull(designer);
        if (designer.IsDragging) throw new InvalidOperationException("glissement en cours");
        var errors = designer.Errors();
        var defId = asNew ? null : designer.DefinitionId;
        var current = defId is { } id ? _doc.Get<TitleBlockDefinition>(id) : null;
        if (defId != null && current == null) throw new InvalidOperationException("le cartouche a été supprimé du projet");
        if (defId == null && _doc.All<TitleBlockDefinition>().Any(d => d.Template.Id.Equals(designer.Template.Id, StringComparison.OrdinalIgnoreCase)))
            errors = errors.Add($"identifiant « {designer.Template.Id} » déjà utilisé");
        var images = _doc.All<ImageAsset>().Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in designer.Template.Cells.Select(c => c.Field).Where(f => f != TitleBlocks.ImageLogoField && TitleBlocks.IsImageField(f)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!images.Contains(f[TitleBlocks.ImagePrefix.Length..])) errors = errors.Add($"image « {f[TitleBlocks.ImagePrefix.Length..]} » absente du projet (cellule {f})");
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ; ", errors.Take(8)));
        var name = designer.Name.Trim().Length > 0 ? designer.Name.Trim() : designer.Template.Id;
        TitleBlockDefinition saved;
        using (var tx = _doc.Begin("Cartouche « " + designer.Template.Id + " »"))
        {
            if (current != null) { saved = current with { Name = name, Template = designer.Template }; tx.Update(saved); }
            else { saved = new TitleBlockDefinition { Id = EntityId.New(), Name = name, Template = designer.Template }; tx.Add(saved); }
            // éditeur ouvert pour un usage du projet (page de garde, cartouche) : le gabarit enregistré devient celui du projet, dans la même étape
            if (designer.AssignSetting is { Length: > 0 } key && _doc.Info is { } info && (!info.Settings.TryGetValue(key, out var cur) || cur != designer.Template.Id))
                tx.Update(info with { Settings = info.Settings.With(key, designer.Template.Id) });
            tx.Commit();
        }
        designer.MarkSaved(saved.Id);
        return saved;
    }

    /// <summary>Octets <c>.vtb</c> (<c>lammecad.titleblock</c> v1) du gabarit édité, après la même validation que l'enregistrement ; anomalies = <see cref="ArgumentException"/>.</summary>
    public byte[] Export(TitleBlockDesigner designer)
    {
        ArgumentNullException.ThrowIfNull(designer);
        var errors = TitleBlocks.Validate(designer.Template);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ; ", errors.Take(8)));
        return TitleBlocks.Encode(designer.Template);
    }
}
