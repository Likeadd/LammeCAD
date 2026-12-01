using System.Globalization;
using System.Text;

namespace LammeCAD.TestSupport;

/// <summary>Fabrique de fichiers DXF ASCII d'essai (écrits par les tests : aucun DXF de tiers n'est versionné).</summary>
internal static class DxfKit
{
    public static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    public static string Pair(int code, string value) => $"{code}\r\n{value}\r\n";
    public static string Pair(int code, double value) => Pair(code, N(value));
    public static string Pair(int code, int value) => Pair(code, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Point : codes <paramref name="code"/>, +10, +20 (Z = 0).</summary>
    public static string Pt(int code, double x, double y) => Pair(code, x) + Pair(code + 10, y) + Pair(code + 20, 0);

    /// <summary>Entité : type puis groupes.</summary>
    public static string Ent(string type, params string[] groups) => Pair(0, type) + string.Concat(groups);

    public static string Line(string layer, double x1, double y1, double x2, double y2, params string[] more) =>
        Ent("LINE", Pair(8, layer), Pt(10, x1, y1), Pt(11, x2, y2), string.Concat(more));

    public static string Circle(string layer, double x, double y, double r) => Ent("CIRCLE", Pair(8, layer), Pt(10, x, y), Pair(40, r));

    public static string Arc(string layer, double x, double y, double r, double a1, double a2) =>
        Ent("ARC", Pair(8, layer), Pt(10, x, y), Pair(40, r), Pair(50, a1), Pair(51, a2));

    public static string TextEnt(string layer, double x, double y, double h, string text, params string[] more) =>
        Ent("TEXT", Pair(8, layer), Pt(10, x, y), Pair(40, h), Pair(1, text), string.Concat(more));

    public static string Header(string version = "AC1015", int? insUnits = null, string? codePage = "ANSI_1252")
    {
        var sb = new StringBuilder();
        sb.Append(Pair(0, "SECTION")).Append(Pair(2, "HEADER"));
        sb.Append(Pair(9, "$ACADVER")).Append(Pair(1, version));
        if (codePage != null) sb.Append(Pair(9, "$DWGCODEPAGE")).Append(Pair(3, codePage));
        if (insUnits != null) sb.Append(Pair(9, "$INSUNITS")).Append(Pair(70, insUnits.Value));
        return sb.Append(Pair(0, "ENDSEC")).ToString();
    }

    /// <summary>Table des calques : (nom, couleur ACI signée, drapeaux).</summary>
    public static string LayerTable(params (string Name, int Color, int Flags)[] layers)
    {
        var sb = new StringBuilder();
        sb.Append(Pair(0, "SECTION")).Append(Pair(2, "TABLES")).Append(Pair(0, "TABLE")).Append(Pair(2, "LAYER")).Append(Pair(70, layers.Length));
        foreach (var (n, c, f) in layers) sb.Append(Pair(0, "LAYER")).Append(Pair(2, n)).Append(Pair(70, f)).Append(Pair(62, c)).Append(Pair(6, "CONTINUOUS"));
        return sb.Append(Pair(0, "ENDTAB")).Append(Pair(0, "ENDSEC")).ToString();
    }

    public static string Block(string name, double bx, double by, params string[] entities) =>
        Ent("BLOCK", Pair(8, "0"), Pair(2, name), Pair(70, 0), Pt(10, bx, by), Pair(3, name)) + string.Concat(entities) + Ent("ENDBLK", Pair(8, "0"));

    public static string BlockSection(params string[] blocks) =>
        Pair(0, "SECTION") + Pair(2, "BLOCKS") + string.Concat(blocks) + Pair(0, "ENDSEC");

    public static string Insert(string layer, string block, double x, double y, double sx = 1, double sy = 1, double rot = 0, params string[] more) =>
        Ent("INSERT", Pair(8, layer), Pair(2, block), Pt(10, x, y), Pair(41, sx), Pair(42, sy), Pair(50, rot), string.Concat(more));

    /// <summary>Fichier complet : en-tête + (tables) + (blocs) + entités + EOF.</summary>
    public static string File(string header, string tables, string blocks, params string[] entities) =>
        header + tables + blocks + Pair(0, "SECTION") + Pair(2, "ENTITIES") + string.Concat(entities) + Pair(0, "ENDSEC") + Pair(0, "EOF");

    public static string Simple(params string[] entities) => File(Header(), "", "", entities);

    public static byte[] Bytes(string s) => Encoding.Latin1.GetBytes(s);

    public static byte[] Utf8(string s) => new UTF8Encoding(false).GetBytes(s);
}
