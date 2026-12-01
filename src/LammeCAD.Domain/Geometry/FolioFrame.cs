using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Geometry;

/// <summary>
/// Cadre d'un folio : <b>source unique</b> des marges, de la zone de repérage et de son découpage en colonnes (1…N) et
/// rangées (A…). Le rendu (cadre imprimé) et le repérage (<c>FolioGrid</c>, renvois « /3.5 », repères K305) l'utilisent tous deux.
/// Zone de repérage = cadre intérieur : origine (15, 15), taille (Width − 30) × (Height − 30) ; colonne i (1-based) =
/// [15 + (i−1)·cw, 15 + i·cw[, cw = (Width − 30) / Columns ; idem rangées. Columns, Rows &lt; 1 → 1.
/// Point hors cadre intérieur (marges, hors feuille) : colonne/rangée la plus proche (bornage à [1, N]).
/// Coordonnée non finie ou zone dégénérée (taille ≤ 0 ou non finie) : case 1.
/// </summary>
public readonly record struct FolioFrame
{
    /// <summary>Marge du cadre extérieur (mm).</summary>
    public const double OuterMargin = 10;
    /// <summary>Marge du cadre intérieur = origine de la zone de repérage (mm). La bande entre les deux cadres porte les libellés.</summary>
    public const double InnerMargin = 15;

    public FolioFrame(double width, double height, int columns, int rows)
    {
        Width = width;
        Height = height;
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
    }

    public static FolioFrame Of(Folio folio)
    {
        ArgumentNullException.ThrowIfNull(folio);
        return new FolioFrame(folio.Width, folio.Height, folio.Columns, folio.Rows);
    }

    public double Width { get; }
    public double Height { get; }
    /// <summary>≥ 1.</summary>
    public int Columns { get; }
    /// <summary>≥ 1.</summary>
    public int Rows { get; }

    public Rect2 Outer => new(OuterMargin, OuterMargin, Width - (2 * OuterMargin), Height - (2 * OuterMargin));
    /// <summary>Zone de repérage.</summary>
    public Rect2 Inner => new(InnerMargin, InnerMargin, Width - (2 * InnerMargin), Height - (2 * InnerMargin));
    public double ColumnWidth => (Width - (2 * InnerMargin)) / Columns;
    public double RowHeight => (Height - (2 * InnerMargin)) / Rows;

    /// <summary>Abscisse du bord gauche de la colonne <paramref name="column"/> (1-based ; N + 1 = bord droit).</summary>
    public double ColumnX(int column) => InnerMargin + ((column - 1) * ColumnWidth);
    /// <summary>Ordonnée du bord haut de la rangée <paramref name="row"/> (1-based ; N + 1 = bord bas).</summary>
    public double RowY(int row) => InnerMargin + ((row - 1) * RowHeight);

    /// <summary>Colonne (1…N) contenant <paramref name="x"/>.</summary>
    public int ColumnAt(double x) => Index(x, ColumnWidth, Columns);
    /// <summary>Rangée (1…N) contenant <paramref name="y"/>.</summary>
    public int RowAt(double y) => Index(y, RowHeight, Rows);
    public (int Column, int Row) Locate(Point2 p) => (ColumnAt(p.X), RowAt(p.Y));

    /// <summary>Rectangle de la case (colonne, rangée), 1-based.</summary>
    public Rect2 Cell(int column, int row) => new(ColumnX(column), RowY(row), ColumnWidth, RowHeight);

    /// <summary>Libellé de colonne : « 1 », « 2 »…</summary>
    public static string ColumnLabel(int column) => column.ToString(CultureInfo.InvariantCulture);

    /// <summary>Libellé de rangée : A…Z, puis AA, AB… (comme un tableur) ; rangée &lt; 1 : le nombre.</summary>
    public static string RowLabel(int row)
    {
        if (row < 1) return row.ToString(CultureInfo.InvariantCulture);
        var s = "";
        for (int n = row; n > 0; n = (n - 1) / 26) s = (char)('A' + ((n - 1) % 26)) + s;
        return s;
    }

    /// <summary>
    /// Case de <paramref name="v"/> : ⌊(v − 15) / pas⌋ + 1 bornée, corrigée d'un cran pour coïncider exactement avec les
    /// traits calculés par <see cref="ColumnX"/> / <see cref="RowY"/> (un point sur un trait appartient à la case de droite/du bas).
    /// </summary>
    private static int Index(double v, double step, int n)
    {
        if (!double.IsFinite(v) || !double.IsFinite(step) || step <= 0) return 1;
        double c = Math.Floor((v - InnerMargin) / step);
        if (c < 0) return 1;
        if (c >= n) return n;
        int i = (int)c;
        if (InnerMargin + (i * step) > v) i--;
        else if (i + 1 < n && InnerMargin + ((i + 1) * step) <= v) i++;
        return Math.Clamp(i, 0, n - 1) + 1;
    }
}
