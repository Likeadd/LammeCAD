using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Potentials;

namespace LammeCAD.Domain.Drawing;

/// <summary>
/// Primitive de dessin papier (mm, origine en haut à gauche du folio, Y vers le bas). <see cref="Width"/> = épaisseur de trait demandée (mm) ;
/// <see cref="Color"/> = ARGB. Un élément « plein » (<c>Filled</c>) n'est que le remplissage : le contour est un autre élément.
/// </summary>
public abstract record DrawItem(string Layer, uint Color, double Width, DashStyle Dash);

public sealed record DrawLine(string Layer, uint Color, double Width, DashStyle Dash, Point2 A, Point2 B) : DrawItem(Layer, Color, Width, Dash);

public sealed record DrawPolyline(string Layer, uint Color, double Width, DashStyle Dash, ValueList<Point2> Points, bool Closed, bool Filled) : DrawItem(Layer, Color, Width, Dash);

public sealed record DrawCircle(string Layer, uint Color, double Width, DashStyle Dash, Point2 Center, double Radius, bool Filled) : DrawItem(Layer, Color, Width, Dash);

/// <summary>Arc : repère papier (Y vers le bas), angles en degrés, sens de Skia (positif = horaire à l'écran).</summary>
public sealed record DrawArc(string Layer, uint Color, double Width, DashStyle Dash, Point2 Center, double Radius, double StartDeg, double SweepDeg) : DrawItem(Layer, Color, Width, Dash);

/// <summary>
/// Texte d'une ligne, sans contrôle. <see cref="Position"/> = point d'ancrage ; <see cref="Anchor"/> : alignement horizontal gauche/centre/droite
/// sur la largeur mesurée par le moteur de rendu ; verticalement, <c>Bottom*</c> = ligne de base. <see cref="AngleDeg"/> : sens horaire à l'écran.
/// </summary>
public sealed record DrawText(string Layer, uint Color, double Width, DashStyle Dash, Point2 Position, string Text, double Height, double AngleDeg, TextAnchor Anchor, bool Bold)
    : DrawItem(Layer, Color, Width, Dash);

/// <summary>Image (logo de cartouche) dessinée dans <see cref="Box"/> (mm papier) en conservant ses proportions, centrée ; <see cref="DrawItem.Color"/> et <see cref="DrawItem.Width"/> sans effet.</summary>
public sealed record DrawImage(string Layer, uint Color, double Width, DashStyle Dash, Rect2 Box, ImageAsset Image) : DrawItem(Layer, Color, Width, Dash);

public sealed record FolioDrawing(EntityId FolioId, double Width, double Height, ValueList<DrawItem> Items);

/// <summary>Résultats calculés fournis par l'Application (à jour pour la révision courante) ; nuls : ni jonctions, ni renvois, ni vues.</summary>
public sealed record DrawingInputs(PotentialResult? Potentials, CrossReferences? CrossRefs, LayoutContext? Layout, int FolioCount, TitleBlockTemplate TitleBlock, DuctFillReport? DuctFill = null);

/// <summary>Options d'écriture DXF.</summary>
public sealed record DxfOptions(bool Monochrome = false);

/// <summary>Pertes signalées (remplissages non convexes, épaisseurs).</summary>
public sealed record DxfReport(ValueList<string> Notes);
