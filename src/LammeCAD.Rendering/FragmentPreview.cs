using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Rendering;

/// <summary>
/// Aperçu d'un fragment (bloc, macro) : tracé Skia du folio (même moteur que l'écran) dans un projet temporaire, jamais le projet courant.
/// Sert de vignette générée (spec 20 § 2 : aucune image n'est stockée dans les fichiers).
/// </summary>
public static class FragmentPreview
{
    private const double SheetSize = 100_000;

    /// <summary>PNG de l'aperçu (fond = papier du thème) ; le contenu est cadré dans <paramref name="widthPx"/> × <paramref name="heightPx"/>.</summary>
    public static byte[] RenderPng(ClipboardFragment fragment, ISymbolCatalog catalog, int widthPx, int heightPx, Theme? theme = null, string name = "aperçu")
    {
        ArgumentNullException.ThrowIfNull(fragment);
        ArgumentNullException.ThrowIfNull(catalog);
        var doc = ProjectDocument.CreateNew(name);
        var folio = doc.Folios.First() with { Width = SheetSize, Height = SheetSize };
        var inst = fragment.Instantiate(doc.Entities, folio.Id, new Vector2(SheetSize / 2 - fragment.Anchor.X, SheetSize / 2 - fragment.Anchor.Y), 0, false, EntityId.New);
        using (var tx = doc.Begin("preview"))
        {
            tx.Update(folio);
            foreach (var c in inst.Components) tx.Add(c);
            foreach (var e in inst.Items) tx.Add(e);
            tx.Commit();
        }
        var box = Rect2.Empty;
        foreach (var e in inst.Items) box = box.Union(EntityGeometry.Bounds(e, catalog));
        var cam = new Camera();
        cam.Fit(box.IsEmpty ? new Rect2(SheetSize / 2 - 50, SheetSize / 2 - 50, 100, 100) : box, widthPx, heightPx);
        var options = new RenderOptions { Theme = theme ?? Theme.Light, ShowGrid = false, ShowRulers = false };
        return new SceneRenderer(doc, new SceneIndex(doc, catalog)).RenderPng(folio.Id, widthPx, heightPx, cam, options);
    }

    /// <summary>Vignette d'une macro : variables remplacées par leurs valeurs par défaut (repères « ? » affichés tels quels).</summary>
    public static byte[] RenderMacroPng(Macro macro, ISymbolCatalog catalog, int widthPx, int heightPx, Theme? theme = null)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var applied = MacroRules.ApplyVariables(macro, null);
        var m = applied.IsOk ? applied.Value! : macro;
        return RenderPng(m.Fragment, catalog, widthPx, heightPx, theme, macro.Header.Name);
    }
}
