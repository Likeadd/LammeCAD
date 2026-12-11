using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Printing;

/// <summary>Nature d'un élément du cartouche en cours d'édition.</summary>
public enum DesignKind { Cell, Line, Fill }

/// <summary>Élément du gabarit : cellule, segment ou aplat, par son rang dans <see cref="TitleBlockTemplate.Cells"/> / <see cref="TitleBlockTemplate.Lines"/> / <see cref="TitleBlockTemplate.Fills"/>.</summary>
public readonly record struct DesignRef(DesignKind Kind, int Index);

/// <summary>Poignée saisie : corps (déplacement), extrémités d'un segment, coins d'une cellule image.</summary>
public enum DesignHandle { Body, Start, End, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Résultat d'un test de sélection à la souris.</summary>
public readonly record struct DesignHit(DesignRef Ref, DesignHandle Handle);

/// <summary>Nature d'une cellule ajoutée : libellé fixe, champ (valeur du projet) ou image.</summary>
public enum NewCellKind { Label, Field, Image }

/// <summary>
/// Modèle d'édition graphique d'un cartouche (sans écran) : le gabarit est un <see cref="TitleBlockTemplate"/> immuable, chaque action produit un nouveau
/// gabarit empilé pour l'annulation/rétablissement de l'éditeur (indépendant de l'historique du projet : rien n'est écrit au projet avant
/// <see cref="TitleBlockDesignService.Save"/>). Coordonnées en mm relatives au coin haut-gauche du cartouche, accrochées à <see cref="Grid"/>
/// (1 mm) et bornées au cadre du gabarit. Un glissement (<see cref="BeginDrag"/> … <see cref="EndDrag"/>) est UNE étape d'annulation.
/// </summary>
public sealed class TitleBlockDesigner
{
    public const int MaxUndo = 500;
    /// <summary>Taille d'une nouvelle cellule image (mm) et plancher de redimensionnement.</summary>
    public const double DefaultImageWidth = 28, DefaultImageHeight = 22;

    private readonly List<TitleBlockTemplate> _undo = new(), _redo = new();
    private readonly IReadOnlySet<string> _reservedIds;
    private TitleBlockTemplate _saved;
    private (DesignRef Ref, DesignHandle Handle, Point2 Origin, TitleBlockTemplate Before)? _drag;

    /// <param name="template">Gabarit de départ.</param>
    /// <param name="name">Nom d'affichage (≤ 128 caractères).</param>
    /// <param name="definitionId">Définition du projet modifiée (nul = nouveau cartouche).</param>
    /// <param name="reservedIds">Identifiants déjà pris (intégrés et autres définitions), insensibles à la casse.</param>
    public TitleBlockDesigner(TitleBlockTemplate template, string name, EntityId? definitionId, IEnumerable<string>? reservedIds = null)
    {
        Template = template ?? throw new ArgumentNullException(nameof(template));
        Name = name ?? "";
        DefinitionId = definitionId;
        _reservedIds = new HashSet<string>(reservedIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _saved = template;
    }

    public TitleBlockTemplate Template { get; private set; }
    public string Name { get; set; }
    /// <summary>
    /// Réglage du projet qui reçoit l'identifiant du gabarit à l'enregistrement (<see cref="TitleBlocks.SettingCover"/> pour la page de garde,
    /// <see cref="TitleBlocks.SettingTemplate"/> pour le cartouche) ; nul = aucune affectation.
    /// </summary>
    public string? AssignSetting { get; set; }
    public EntityId? DefinitionId { get; private set; }
    public DesignRef? Selected { get; private set; }
    /// <summary>Pas d'accrochage (mm) : 1 par défaut.</summary>
    public double Grid { get; set; } = 1;
    /// <summary>Valeurs du projet pour l'aperçu (champ → valeur) ; vide = texte du champ seul.</summary>
    public ValueMap PreviewFields { get; set; } = ValueMap.Empty;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool IsDragging => _drag != null;
    public bool IsDirty => !Template.Equals(_saved);
    /// <summary>Levé après toute modification du gabarit, de la sélection ou de l'historique.</summary>
    public event Action? Changed;

    /// <summary>Éditeur fermé (fenêtre close) : ignoré pour la gestion des images du projet.</summary>
    public bool IsClosed { get; private set; }
    public void Close() => IsClosed = true;

    /// <summary>Une cellule désigne ce champ image (<c>image.nom</c>, insensible à la casse) dans le gabarit courant (enregistré ou non).</summary>
    public bool UsesField(string field) => Template.Cells.Any(c => c.Field.Equals(field, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Suit le renommage d'une image du projet : les cellules <c>image.ancien</c> deviennent <c>image.nouveau</c> (étape d'annulation de l'éditeur ;
    /// ignoré pendant un glissement : l'enregistrement refuserait alors le champ inconnu).
    /// </summary>
    public bool RenameField(string oldField, string newField)
    {
        if (_drag != null || !UsesField(oldField)) return false;
        return Apply(t => t with { Cells = t.Cells.Select(c => c.Field.Equals(oldField, StringComparison.OrdinalIgnoreCase) ? c with { Field = newField } : c).ToValueList() });
    }

    /// <summary>Marque l'état courant comme enregistré et lie l'éditeur à la définition créée (l'identifiant ne change plus ; après <see cref="TitleBlockDesignService.Save"/>).</summary>
    public void MarkSaved(EntityId? definitionId = null) { _saved = Template; if (definitionId != null) DefinitionId = definitionId; Changed?.Invoke(); }

    // ---------- accrochage et bornes ----------

    public double Snap(double v) => Grid > 0 ? Math.Round(v / Grid, MidpointRounding.AwayFromZero) * Grid : v;
    private double ClampX(double x) => Math.Clamp(x, 0, Template.Width);
    private double ClampY(double y) => Math.Clamp(y, 0, Template.Height);
    private Point2 SnapClamp(Point2 p) => new(ClampX(Snap(p.X)), ClampY(Snap(p.Y)));

    // ---------- historique ----------

    private bool Apply(Func<TitleBlockTemplate, TitleBlockTemplate> edit)
    {
        var next = edit(Template);
        if (next.Equals(Template)) return false;
        Push(Template);
        Template = next;
        Changed?.Invoke();
        return true;
    }

    private void Push(TitleBlockTemplate before)
    {
        _undo.Add(before);
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
        _redo.Clear();
    }

    public bool Undo()
    {
        if (_undo.Count == 0 || _drag != null) return false;
        _redo.Add(Template);
        Template = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        FixSelection();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0 || _drag != null) return false;
        _undo.Add(Template);
        Template = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        FixSelection();
        Changed?.Invoke();
        return true;
    }

    private void FixSelection()
    {
        if (Selected is { } s && !Exists(s)) Selected = null;
    }

    private bool Exists(DesignRef r) => r.Index >= 0 && r.Index < r.Kind switch
    {
        DesignKind.Cell => Template.Cells.Count, DesignKind.Line => Template.Lines.Count, _ => Template.Fills.Count,
    };

    public void Select(DesignRef? r)
    {
        Selected = r is { } x && Exists(x) ? x : null;
        Changed?.Invoke();
    }

    // ---------- ajout / suppression ----------

    /// <summary>Ajoute une cellule au point accroché ; refus (200 cellules) = <see cref="InvalidOperationException"/>. Retourne la cellule, sélectionnée.</summary>
    public DesignRef AddCell(NewCellKind kind, Point2 at, string field = "", string label = "")
    {
        if (_drag != null) throw new InvalidOperationException("glissement en cours");
        if (Template.Cells.Count >= TitleBlocks.MaxCells) throw new InvalidOperationException($"plus de {TitleBlocks.MaxCells} cellules");
        var p = SnapClamp(at);
        TitleBlockCell cell;
        switch (kind)
        {
            case NewCellKind.Image:
            {
                double w = Math.Min(DefaultImageWidth, Template.Width - p.X), h = Math.Min(DefaultImageHeight, Template.Height - p.Y);
                if (w <= 0 || h <= 0) { p = new Point2(Math.Max(0, Template.Width - DefaultImageWidth), Math.Max(0, Template.Height - DefaultImageHeight)); w = Math.Min(DefaultImageWidth, Template.Width - p.X); h = Math.Min(DefaultImageHeight, Template.Height - p.Y); }
                cell = new TitleBlockCell(new Rect2(p.X, p.Y, w, h), "", TitleBlocks.IsImageField(field) ? field : TitleBlocks.ImageLogoField, 1, false, TextAnchor.BottomLeft, 0);
                break;
            }
            case NewCellKind.Field:
                cell = new TitleBlockCell(new Rect2(p.X, p.Y, 0, 0), label, field.Length > 0 ? field : "project.name", 3.4, false, TextAnchor.BottomLeft, 0);
                break;
            default:
                cell = new TitleBlockCell(new Rect2(p.X, p.Y, 0, 0), label.Length > 0 ? label : "Libellé", "", 2.2, false, TextAnchor.BottomLeft, 0);
                break;
        }
        Apply(t => t with { Cells = t.Cells.Add(cell) });
        var r = new DesignRef(DesignKind.Cell, Template.Cells.Count - 1);
        Selected = r;
        Changed?.Invoke();
        return r;
    }

    /// <summary>Ajoute un segment (extrémités accrochées) ; 200 segments atteints = <see cref="InvalidOperationException"/> ; segment nul ignoré (retourne nul).</summary>
    public DesignRef? AddLine(Point2 from, Point2 to)
    {
        if (_drag != null) return null;
        var a = SnapClamp(from); var b = SnapClamp(to);
        if (a == b) return null;
        if (Template.Lines.Count >= TitleBlocks.MaxLines) throw new InvalidOperationException($"plus de {TitleBlocks.MaxLines} segments");
        Apply(t => t with { Lines = t.Lines.Add(new Rect2(a.X, a.Y, b.X - a.X, b.Y - a.Y)) });
        var r = new DesignRef(DesignKind.Line, Template.Lines.Count - 1);
        Selected = r;
        Changed?.Invoke();
        return r;
    }

    /// <summary>Ajoute un cadre (4 segments, une seule étape d'annulation) ; dimension nulle ignorée ; retourne le nombre de segments ajoutés.</summary>
    public int AddFrame(Point2 corner1, Point2 corner2)
    {
        if (_drag != null) return 0;
        var a = SnapClamp(corner1); var b = SnapClamp(corner2);
        double x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y), w = Math.Abs(b.X - a.X), h = Math.Abs(b.Y - a.Y);
        if (w == 0 || h == 0) return 0;
        if (Template.Lines.Count + 4 > TitleBlocks.MaxLines) throw new InvalidOperationException($"plus de {TitleBlocks.MaxLines} segments");
        Apply(t => t with
        {
            Lines = t.Lines.Add(new Rect2(x0, y0, w, 0)).Add(new Rect2(x0 + w, y0, 0, h)).Add(new Rect2(x0, y0 + h, w, 0)).Add(new Rect2(x0, y0, 0, h)),
        });
        Selected = new DesignRef(DesignKind.Line, Template.Lines.Count - 1);
        Changed?.Invoke();
        return 4;
    }

    /// <summary>Ajoute un aplat de couleur (rectangle accroché, rôle <c>accent</c> par défaut) ; dimension nulle ignorée (nul) ; 200 aplats = <see cref="InvalidOperationException"/>.</summary>
    public DesignRef? AddFill(Point2 corner1, Point2 corner2, string color = TitleBlockColors.Accent)
    {
        if (_drag != null) return null;
        var a = SnapClamp(corner1); var b = SnapClamp(corner2);
        double x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y), w = Math.Abs(b.X - a.X), h = Math.Abs(b.Y - a.Y);
        if (w == 0 || h == 0) return null;
        if (Template.Fills.Count >= TitleBlocks.MaxLines) throw new InvalidOperationException($"plus de {TitleBlocks.MaxLines} aplats");
        Apply(t => t with { Fills = t.Fills.Add(new TitleBlockFill(new Rect2(x0, y0, w, h), color)) });
        var r = new DesignRef(DesignKind.Fill, Template.Fills.Count - 1);
        Selected = r;
        Changed?.Invoke();
        return r;
    }

    /// <summary>Supprime l'élément (défaut : la sélection) ; faux si rien à supprimer.</summary>
    public bool Delete(DesignRef? target = null)
    {
        if ((target ?? Selected) is not { } r || !Exists(r) || _drag != null) return false;
        Apply(t => r.Kind switch
        {
            DesignKind.Cell => t with { Cells = t.Cells.RemoveAt(r.Index) },
            DesignKind.Line => t with { Lines = t.Lines.RemoveAt(r.Index) },
            _ => t with { Fills = t.Fills.RemoveAt(r.Index) },
        });
        Selected = null;
        Changed?.Invoke();
        return true;
    }

    // ---------- géométrie, sélection à la souris ----------

    /// <summary>Texte affiché par une cellule dans l'aperçu (libellé + valeur du champ tronquée) ; vide pour une cellule image.</summary>
    public string CellText(TitleBlockCell c) =>
        TitleBlocks.IsImageField(c.Field) ? "" : c.Field.Length == 0 ? c.Label : c.Label + TitleBlocks.Fit(PreviewFields.TryGetValue(c.Field, out var v) ? v : c.Field, c.MaxChars);

    /// <summary>Boîte englobante estimée (mm) d'une cellule : le cadre pour une image, sinon le texte (largeur moyenne 0,55 × hauteur par caractère) placé selon l'ancrage.</summary>
    public Rect2 CellBounds(TitleBlockCell c)
    {
        if (TitleBlocks.IsImageField(c.Field)) return c.Box;
        double w = Math.Max(1, CellText(c).Length) * c.TextHeight * 0.55, h = c.TextHeight;
        double x = c.Anchor is TextAnchor.TopLeft or TextAnchor.MiddleLeft or TextAnchor.BottomLeft ? c.Box.X
            : c.Anchor is TextAnchor.TopRight or TextAnchor.MiddleRight or TextAnchor.BottomRight ? c.Box.X - w : c.Box.X - (w / 2);
        double y = c.Anchor is TextAnchor.TopLeft or TextAnchor.TopCenter or TextAnchor.TopRight ? c.Box.Y
            : c.Anchor is TextAnchor.MiddleLeft or TextAnchor.Center or TextAnchor.MiddleRight ? c.Box.Y - (h / 2) : c.Box.Y - h;
        return new Rect2(x, y, w, h);
    }

    private static double DistToSegment(Point2 p, Rect2 s)
    {
        double ax = s.X, ay = s.Y, dx = s.Width, dy = s.Height, len2 = (dx * dx) + (dy * dy);
        double t = len2 == 0 ? 0 : Math.Clamp((((p.X - ax) * dx) + ((p.Y - ay) * dy)) / len2, 0, 1);
        double ex = ax + (t * dx) - p.X, ey = ay + (t * dy) - p.Y;
        return Math.Sqrt((ex * ex) + (ey * ey));
    }

    /// <summary>Poignées de l'élément sélectionné (centres, mm) : extrémités d'un segment, coins d'une image.</summary>
    public IReadOnlyList<(DesignHandle Handle, Point2 At)> Handles()
    {
        if (Selected is not { } r || !Exists(r)) return Array.Empty<(DesignHandle, Point2)>();
        if (r.Kind == DesignKind.Line)
        {
            var l = Template.Lines[r.Index];
            return new[] { (DesignHandle.Start, new Point2(l.X, l.Y)), (DesignHandle.End, new Point2(l.X + l.Width, l.Y + l.Height)) };
        }
        Rect2 b;
        if (r.Kind == DesignKind.Fill) b = Template.Fills[r.Index].Box;
        else
        {
            var c = Template.Cells[r.Index];
            if (!TitleBlocks.IsImageField(c.Field)) return Array.Empty<(DesignHandle, Point2)>();
            b = c.Box;
        }
        return new[]
        {
            (DesignHandle.TopLeft, new Point2(b.X, b.Y)), (DesignHandle.TopRight, new Point2(b.X + b.Width, b.Y)),
            (DesignHandle.BottomLeft, new Point2(b.X, b.Y + b.Height)), (DesignHandle.BottomRight, new Point2(b.X + b.Width, b.Y + b.Height)),
        };
    }

    /// <summary>Élément sous le point (tolérance <paramref name="tolerance"/> mm) : poignée de la sélection d'abord, puis l'élément le plus haut (cellules avant segments).</summary>
    public DesignHit? HitTest(Point2 p, double tolerance)
    {
        if (Selected is { } sel)
            foreach (var (h, at) in Handles())
                if (Math.Abs(at.X - p.X) <= tolerance && Math.Abs(at.Y - p.Y) <= tolerance) return new DesignHit(sel, h);
        for (int i = Template.Cells.Count - 1; i >= 0; i--)
        {
            var b = CellBounds(Template.Cells[i]);
            if (p.X >= b.X - tolerance && p.X <= b.X + b.Width + tolerance && p.Y >= b.Y - tolerance && p.Y <= b.Y + b.Height + tolerance)
                return new DesignHit(new DesignRef(DesignKind.Cell, i), DesignHandle.Body);
        }
        for (int i = Template.Lines.Count - 1; i >= 0; i--)
            if (DistToSegment(p, Template.Lines[i]) <= tolerance) return new DesignHit(new DesignRef(DesignKind.Line, i), DesignHandle.Body);
        // aplats : sous les traits et les textes, donc en dernier
        for (int i = Template.Fills.Count - 1; i >= 0; i--)
        {
            var b = Template.Fills[i].Box;
            if (p.X >= b.X - tolerance && p.X <= b.X + b.Width + tolerance && p.Y >= b.Y - tolerance && p.Y <= b.Y + b.Height + tolerance)
                return new DesignHit(new DesignRef(DesignKind.Fill, i), DesignHandle.Body);
        }
        return null;
    }

    // ---------- glissement (déplacer / redimensionner) ----------

    /// <summary>Débute un glissement ; l'élément devient la sélection.</summary>
    public void BeginDrag(DesignHit hit, Point2 at)
    {
        if (!Exists(hit.Ref) || _drag != null) return;
        Selected = hit.Ref;
        _drag = (hit.Ref, hit.Handle, at, Template);
        Changed?.Invoke();
    }

    /// <summary>Position courante du pointeur (mm) : le gabarit est recalculé depuis l'état de départ (aucune dérive), accroché et borné.</summary>
    public void DragTo(Point2 at)
    {
        if (_drag is not { } d) return;
        var before = d.Before;
        double rawDx = at.X - d.Origin.X, rawDy = at.Y - d.Origin.Y;
        TitleBlockTemplate next = before;
        if (d.Ref.Kind == DesignKind.Line)
        {
            var l = before.Lines[d.Ref.Index];
            Point2 a = new(l.X, l.Y), b = new(l.X + l.Width, l.Y + l.Height);
            if (d.Handle == DesignHandle.Start) a = SnapClamp(at);
            else if (d.Handle == DesignHandle.End) b = SnapClamp(at);
            else
            {
                var (dx, dy) = ClampDelta(Math.Min(a.X, b.X), Math.Max(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y), SnapDelta(a.X, rawDx), SnapDelta(a.Y, rawDy));
                a = new Point2(a.X + dx, a.Y + dy); b = new Point2(b.X + dx, b.Y + dy);
            }
            next = before with { Lines = before.Lines.SetItem(d.Ref.Index, new Rect2(a.X, a.Y, b.X - a.X, b.Y - a.Y)) };
        }
        else
        {
            var bx = d.Ref.Kind == DesignKind.Fill ? before.Fills[d.Ref.Index].Box : before.Cells[d.Ref.Index].Box;
            Rect2 box;
            if (d.Handle == DesignHandle.Body)
            {
                var (dx, dy) = ClampDelta(bx.X, bx.X + bx.Width, bx.Y, bx.Y + bx.Height, SnapDelta(bx.X, rawDx), SnapDelta(bx.Y, rawDy));
                box = new Rect2(bx.X + dx, bx.Y + dy, bx.Width, bx.Height);
            }
            else
            {
                var s = SnapClamp(at);
                double min = Grid > 0 ? Grid : 1;
                double x0 = bx.X, y0 = bx.Y, x1 = bx.X + bx.Width, y1 = bx.Y + bx.Height;
                if (d.Handle is DesignHandle.TopLeft or DesignHandle.BottomLeft) x0 = Math.Min(s.X, x1 - min); else x1 = Math.Max(s.X, x0 + min);
                if (d.Handle is DesignHandle.TopLeft or DesignHandle.TopRight) y0 = Math.Min(s.Y, y1 - min); else y1 = Math.Max(s.Y, y0 + min);
                x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(Template.Width, x1); y1 = Math.Min(Template.Height, y1);
                box = new Rect2(x0, y0, x1 - x0, y1 - y0);
            }
            next = d.Ref.Kind == DesignKind.Fill
                ? before with { Fills = before.Fills.SetItem(d.Ref.Index, before.Fills[d.Ref.Index] with { Box = box }) }
                : before with { Cells = before.Cells.SetItem(d.Ref.Index, before.Cells[d.Ref.Index] with { Box = box }) };
        }
        if (!next.Equals(Template)) { Template = next; Changed?.Invoke(); }
    }

    private double SnapDelta(double origin, double raw) => Snap(origin + raw) - origin;

    private (double Dx, double Dy) ClampDelta(double minX, double maxX, double minY, double maxY, double dx, double dy) =>
        (Math.Clamp(dx, -minX, Template.Width - maxX), Math.Clamp(dy, -minY, Template.Height - maxY));

    /// <summary>Termine le glissement : une étape d'annulation si le gabarit a changé. Retourne vrai si modifié.</summary>
    public bool EndDrag()
    {
        if (_drag is not { } d) return false;
        _drag = null;
        if (Template.Equals(d.Before)) { Changed?.Invoke(); return false; }
        Push(d.Before);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Abandonne le glissement : gabarit d'avant restauré, aucune étape d'annulation.</summary>
    public void CancelDrag()
    {
        if (_drag is not { } d) return;
        _drag = null;
        Template = d.Before;
        Changed?.Invoke();
    }

    /// <summary>Déplace l'élément sélectionné de (dx, dy) mm (flèches du clavier) en une étape ; borné au cadre.</summary>
    public bool Nudge(double dx, double dy)
    {
        if (Selected is not { } r || !Exists(r) || _drag != null) return false;
        return Apply(t =>
        {
            if (r.Kind == DesignKind.Line)
            {
                var l = t.Lines[r.Index];
                var (cx, cy) = ClampDelta(Math.Min(l.X, l.X + l.Width), Math.Max(l.X, l.X + l.Width), Math.Min(l.Y, l.Y + l.Height), Math.Max(l.Y, l.Y + l.Height), dx, dy);
                return t with { Lines = t.Lines.SetItem(r.Index, l with { X = l.X + cx, Y = l.Y + cy }) };
            }
            if (r.Kind == DesignKind.Fill)
            {
                var fb = t.Fills[r.Index].Box;
                var (fx, fy) = ClampDelta(fb.X, fb.X + fb.Width, fb.Y, fb.Y + fb.Height, dx, dy);
                return t with { Fills = t.Fills.SetItem(r.Index, t.Fills[r.Index] with { Box = fb with { X = fb.X + fx, Y = fb.Y + fy } }) };
            }
            var c = t.Cells[r.Index];
            var b = c.Box;
            var (ex, ey) = ClampDelta(b.X, b.X + b.Width, b.Y, b.Y + b.Height, dx, dy);
            return t with { Cells = t.Cells.SetItem(r.Index, c with { Box = b with { X = b.X + ex, Y = b.Y + ey } }) };
        });
    }

    // ---------- propriétés d'une cellule ----------

    /// <summary>Remplace la cellule par <paramref name="edit"/> (une étape d'annulation) ; les valeurs invalides sont signalées par <see cref="Errors"/>, pas refusées.</summary>
    public bool EditCell(int index, Func<TitleBlockCell, TitleBlockCell> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (index < 0 || index >= Template.Cells.Count || _drag != null) return false;
        return Apply(t => t with { Cells = t.Cells.SetItem(index, edit(t.Cells[index])) });
    }

    public bool SetLabel(int index, string label) => EditCell(index, c => c with { Label = label ?? "" });
    public bool SetTextHeight(int index, double height) => EditCell(index, c => c with { TextHeight = height });
    public bool SetBold(int index, bool bold) => EditCell(index, c => c with { Bold = bold });
    public bool SetAnchor(int index, TextAnchor anchor) => EditCell(index, c => c with { Anchor = anchor });
    public bool SetMaxChars(int index, int max) => EditCell(index, c => c with { MaxChars = max });
    /// <summary>Rôle de couleur de la cellule (<see cref="TitleBlockColors.CellRoles"/>, résolu par la palette du projet).</summary>
    public bool SetColor(int index, string role) => EditCell(index, c => c with { Color = role ?? "" });
    /// <summary>Champ conditionnel : la cellule n'est dessinée que s'il a une valeur (vide = toujours).</summary>
    public bool SetShowIf(int index, string field) => EditCell(index, c => c with { ShowIf = field ?? "" });
    /// <summary>Nombre de lignes au plus (texte coupé aux espaces à <see cref="TitleBlockCell.MaxChars"/> caractères par ligne).</summary>
    public bool SetMaxLines(int index, int lines) => EditCell(index, c => c with { MaxLines = lines });

    // ---------- aplats ----------

    public bool SetFillColor(int index, string role) =>
        index >= 0 && index < Template.Fills.Count && _drag == null && Apply(t => t with { Fills = t.Fills.SetItem(index, t.Fills[index] with { Color = role ?? "" }) });

    /// <summary>Rectangle d'un aplat (mm), accroché et borné ; dimension minimale = pas de la grille.</summary>
    public bool SetFillBox(int index, double x, double y, double width, double height)
    {
        if (index < 0 || index >= Template.Fills.Count || _drag != null) return false;
        double min = Grid > 0 ? Grid : 1;
        double x0 = ClampX(Snap(x)), y0 = ClampY(Snap(y));
        double w = Math.Clamp(Snap(width), min, Math.Max(min, Template.Width - x0)), h = Math.Clamp(Snap(height), min, Math.Max(min, Template.Height - y0));
        return Apply(t => t with { Fills = t.Fills.SetItem(index, t.Fills[index] with { Box = new Rect2(x0, y0, w, h) }) });
    }

    /// <summary>Cadre extérieur du gabarit dessiné ou non (cartouche « ouvert »).</summary>
    public bool SetOutline(bool outline) => _drag == null && Apply(t => t with { Outline = outline });

    /// <summary>Zone interdite au dessin, relative au gabarit ; largeur ou hauteur nulle = tout le gabarit.</summary>
    public bool SetKeepOut(Rect2 zone) => _drag == null && Apply(t => t with { KeepOut = zone });

    /// <summary>Choisit le champ ; passer à un champ image donne un cadre par défaut (28 × 22 mm) si la cellule n'en avait pas, repasser à un champ texte le retire.</summary>
    public bool SetField(int index, string field)
    {
        field ??= "";
        return EditCell(index, c =>
        {
            var n = c with { Field = field };
            bool toImage = TitleBlocks.IsImageField(field), wasImage = TitleBlocks.IsImageField(c.Field);
            if (toImage && !wasImage)
            {
                double w = Math.Max(1, Math.Min(DefaultImageWidth, Template.Width - ClampX(c.Box.X))), h = Math.Max(1, Math.Min(DefaultImageHeight, Template.Height - ClampY(c.Box.Y)));
                n = n with { Box = new Rect2(ClampX(c.Box.X), ClampY(c.Box.Y), w, h), Label = "" };
            }
            else if (!toImage && wasImage) n = n with { Box = new Rect2(c.Box.X, c.Box.Y, 0, 0) };
            return n;
        });
    }

    /// <summary>Cadre d'une cellule image (mm), accroché et borné ; dimension minimale = pas de la grille.</summary>
    public bool SetImageBox(int index, double x, double y, double width, double height) => EditCell(index, c =>
    {
        double min = Grid > 0 ? Grid : 1;
        double x0 = ClampX(Snap(x)), y0 = ClampY(Snap(y));
        double w = Math.Clamp(Snap(width), min, Math.Max(min, Template.Width - x0)), h = Math.Clamp(Snap(height), min, Math.Max(min, Template.Height - y0));
        return c with { Box = new Rect2(x0, y0, w, h) };
    });

    /// <summary>Position d'ancrage d'une cellule texte (mm), accrochée et bornée.</summary>
    public bool SetCellPosition(int index, double x, double y) => EditCell(index, c => c with { Box = c.Box with { X = ClampX(Snap(x)), Y = ClampY(Snap(y)) } });

    // ---------- gabarit : taille, décalages, identifiant ----------

    public bool SetSize(double width, double height) => _drag == null && Apply(t => t with { Width = width, Height = height });
    public bool SetOffsets(double right, double bottom) => _drag == null && Apply(t => t with { RightOffset = right, BottomOffset = bottom });

    /// <summary>Identifiant du gabarit : modifiable seulement pour un nouveau cartouche (les folios référencent l'identifiant d'une définition existante).</summary>
    public bool SetId(string id)
    {
        if (DefinitionId != null) throw new InvalidOperationException("l'identifiant d'un cartouche déjà enregistré ne change pas");
        return _drag == null && Apply(t => t with { Id = (id ?? "").Trim() });
    }

    // ---------- validation ----------

    /// <summary>Anomalies bloquant l'enregistrement : <see cref="TitleBlocks.Validate"/> + identifiant libre + nom valide. Vide = enregistrable.</summary>
    public ValueList<string> Errors()
    {
        var e = new List<string>(TitleBlocks.Validate(Template));
        if (DefinitionId == null && _reservedIds.Contains(Template.Id)) e.Add($"identifiant « {Template.Id} » déjà utilisé");
        if (Name.Length > 128 || Name.Any(char.IsControl)) e.Add("nom de cartouche : 128 caractères au plus, sans caractère de contrôle");
        return e.ToValueList();
    }
}
