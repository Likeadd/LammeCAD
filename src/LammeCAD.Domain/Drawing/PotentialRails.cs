using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Drawing;

/// <summary>Folio modèle : puissance (barres L1, L2, L3, N, PE en haut) ou commande (24 V en haut, 0 V en bas, au-dessus du cartouche).</summary>
public enum RailPreset { Power, Control }

/// <summary>
/// Barres de potentiel d'un folio modèle : fils horizontaux numérotés (numéro verrouillé = nom du potentiel), de la classe de fil
/// correspondante, avec leur nom écrit à gauche. Fonction pure : la création se fait dans une transaction de l'application.
/// </summary>
public static class PotentialRails
{
    /// <summary>Écart entre deux barres de puissance, en mm.</summary>
    public const double Pitch = 5;

    /// <summary>Retrait des barres par rapport au cadre intérieur, en mm.</summary>
    public const double Inset = 10;

    /// <summary>Noms et classes de fil (voir <see cref="LammeCAD.Domain.Wiring.WireClasses.Defaults"/>) des barres d'un modèle.</summary>
    public static IReadOnlyList<(string Name, string Class)> Names(RailPreset preset) => preset switch
    {
        RailPreset.Power => new[] { ("L1", "power"), ("L2", "power"), ("L3", "power"), ("N", "neutral"), ("PE", "pe") },
        _ => new[] { ("24V", "control-dc"), ("0V", "zero-volt") },
    };

    /// <summary>
    /// Fils et étiquettes des barres pour <paramref name="folio"/> ; <paramref name="titleBlock"/> = rectangle du cartouche (la barre 0 V passe
    /// au-dessus). Ordonnées sur la grille du folio. <paramref name="newId"/> fournit les identifiants.
    /// </summary>
    public static IReadOnlyList<FolioEntity> Build(RailPreset preset, Folio folio, Rect2 titleBlock, Func<EntityId> newId)
    {
        var inner = FolioFrame.Of(folio).Inner;
        double grid = folio.GridSpacing > 0 ? folio.GridSpacing : 5;
        double Snap(double v) => Math.Round(v / grid) * grid;
        double x0 = Snap(inner.X + Inset), x1 = Snap(inner.Right - Inset);
        var names = Names(preset);
        var ys = new List<double>();
        if (preset == RailPreset.Power)
            for (int i = 0; i < names.Count; i++) ys.Add(Snap(inner.Y + Inset) + (i * Math.Max(Pitch, grid)));
        else
        {
            double bottom = titleBlock.IsEmpty ? inner.Bottom : Math.Min(inner.Bottom, titleBlock.Y);
            ys.Add(Snap(inner.Y + Inset));
            ys.Add(Math.Floor((bottom - Inset) / grid) * grid);
        }
        var list = new List<FolioEntity>();
        int z = 0;
        for (int i = 0; i < names.Count; i++)
        {
            var (name, cls) = names[i];
            list.Add(new Wire
            {
                Id = newId(), FolioId = folio.Id, ZOrder = ++z, Points = ValueList.Of(new Point2(x0, ys[i]), new Point2(x1, ys[i])),
                Number = name, NumberLocked = true, Class = cls,
            });
            list.Add(new TextItem { Id = newId(), FolioId = folio.Id, ZOrder = ++z, Position = new Point2(x0 - 1.5, ys[i]), Text = name, Height = 2.5, Anchor = TextAnchor.MiddleRight });
        }
        return list;
    }
}
