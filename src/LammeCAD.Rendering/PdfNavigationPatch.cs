using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LammeCAD.Rendering;

/// <summary>Signet : titre, index (0-based) de la page cible et signets enfants (plan hiérarchique : section › folio).</summary>
internal sealed record PdfBookmark(string Title, int Page, IReadOnlyList<PdfBookmark>? Children = null);

/// <summary>Lien interne : rectangle en points (origine en bas à gauche de la page, comme l'espace utilisateur PDF) et page cible.</summary>
internal sealed record PdfLinkAnnotation(int Page, double X0, double Y0, double X1, double Y1, int TargetPage);

/// <summary>
/// Ajoute au PDF de Skia (table xref classique, objets non compressés) un plan du document et des annotations de lien par
/// <b>mise à jour incrémentale</b> : le contenu d'origine n'est pas modifié ; on ajoute les objets nouveaux, les copies du catalogue et des pages
/// liées, une section xref et un trailer <c>/Prev</c>. Les liens sont écrits ici (et non par Skia) pour porter l'indicateur d'impression <c>/F 4</c>
/// exigé par PDF/A. Structure inattendue : <see cref="InvalidOperationException"/> (jamais de PDF faussement « enrichi ») ; l'export se replie alors
/// sur le PDF sans navigation, avec un avertissement (<c>PdfFolioExport.WithNavigation</c>).
/// </summary>
internal static partial class PdfNavigationPatch
{
    [GeneratedRegex(@"startxref\s+(\d+)\s+%%EOF\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex StartXref();
    [GeneratedRegex(@"/Kids\s*\[([^\]]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex Kids();
    [GeneratedRegex(@"(\d+)\s+\d+\s+R", RegexOptions.CultureInvariant)]
    private static partial Regex Ref();
    [GeneratedRegex(@"/Type\s*/Pages(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex TypePages();

    public static byte[] Apply(byte[] pdf, IReadOnlyList<PdfBookmark> bookmarks, IReadOnlyList<PdfLinkAnnotation> links)
    {
        if (bookmarks.Count == 0 && links.Count == 0) return pdf;
        var text = Encoding.Latin1.GetString(pdf);
        var sx = StartXref().Match(text);
        if (!sx.Success) throw Bad("startxref");
        int prev = int.Parse(sx.Groups[1].Value, CultureInfo.InvariantCulture);

        // table xref : une seule section « xref\n0 N\n » d'entrées de 20 octets
        var head = Regex.Match(text[prev..], @"^xref\s+0 (\d+)\s*\n", RegexOptions.CultureInvariant);
        if (!head.Success) throw Bad("xref");
        int count = int.Parse(head.Groups[1].Value, CultureInfo.InvariantCulture);
        int first = prev + head.Length;
        var offsets = new int[count];
        for (int i = 0; i < count; i++)
        {
            var line = text.Substring(first + (i * 20), 20);
            if (line[17] == 'n') offsets[i] = int.Parse(line[..10], CultureInfo.InvariantCulture);
        }
        var trailer = text[(first + (count * 20))..];
        var tr = Regex.Match(trailer, @"trailer\s*<<(.*?)>>\s*startxref", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (!tr.Success) throw Bad("trailer");
        var tdict = tr.Groups[1].Value;
        var root = Regex.Match(tdict, @"/Root\s+(\d+)\s+0\s+R");
        if (!root.Success) throw Bad("/Root");
        var size = Regex.Match(tdict, @"/Size\s+(\d+)");
        int newObj = size.Success ? int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : count;
        var info = Regex.Match(tdict, @"/Info\s+\d+\s+0\s+R").Value;
        var id = Regex.Match(tdict, @"/ID\s*\[[^\]]*\]").Value;

        string Obj(int n)
        {
            if (n <= 0 || n >= count || offsets[n] == 0) throw Bad("objet " + n);
            int start = offsets[n];
            int end = text.IndexOf("endobj", start, StringComparison.Ordinal);
            if (end < 0) throw Bad("endobj " + n);
            return text[start..end];
        }

        int catalogNo = int.Parse(root.Groups[1].Value, CultureInfo.InvariantCulture);
        var catalog = Obj(catalogNo);
        var pagesRef = Regex.Match(catalog, @"/Pages\s+(\d+)\s+0\s+R");
        if (!pagesRef.Success) throw Bad("/Pages");
        var pageNos = new List<int>();
        void Walk(int n, int depth)
        {
            if (depth > 16) throw Bad("arbre de pages trop profond");
            var node = Obj(n);
            if (!TypePages().IsMatch(node)) { pageNos.Add(n); return; }
            var kids = Kids().Match(node);
            if (!kids.Success) throw Bad("/Kids");
            foreach (Match k in Ref().Matches(kids.Groups[1].Value)) Walk(int.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture), depth + 1);
        }
        Walk(int.Parse(pagesRef.Groups[1].Value, CultureInfo.InvariantCulture), 0);
        foreach (var l in links)
            if (l.Page < 0 || l.Page >= pageNos.Count || l.TargetPage < 0 || l.TargetPage >= pageNos.Count) throw new InvalidOperationException("lien PDF hors des pages");
        void CheckBookmark(PdfBookmark b, int depth)
        {
            if (b.Page < 0 || b.Page >= pageNos.Count) throw new InvalidOperationException("signet PDF hors des pages");
            if (depth > 8) throw new InvalidOperationException("plan PDF trop profond");
            foreach (var c in b.Children ?? []) CheckBookmark(c, depth + 1);
        }
        foreach (var b in bookmarks) CheckBookmark(b, 0);

        var body = new Dictionary<int, string>();   // objets nouveaux ou remplacés (numéro → « n 0 obj … endobj »)
        string Dest(int page) => $"[{pageNos[page].ToString(CultureInfo.InvariantCulture)} 0 R /Fit]";
        string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        foreach (var g in links.GroupBy(l => l.Page))
        {
            var refs = new List<int>();
            foreach (var l in g)
            {
                int no = newObj++;
                refs.Add(no);
                body[no] = $"{no} 0 obj\n<</Type /Annot /Subtype /Link /Rect [{N(l.X0)} {N(l.Y0)} {N(l.X1)} {N(l.Y1)}] /Border [0 0 0] /F 4 /Dest {Dest(l.TargetPage)}>>\nendobj\n";
            }
            int pn = pageNos[g.Key];
            var page = Obj(pn);
            if (page.Contains("/Annots", StringComparison.Ordinal)) throw Bad("/Annots déjà présent");
            int close = page.LastIndexOf(">>", StringComparison.Ordinal);
            if (close < 0) throw Bad("page " + pn);
            body[pn] = page[..close] + " /Annots [" + string.Join(" ", refs.Select(r => r.ToString(CultureInfo.InvariantCulture) + " 0 R")) + "]" + page[close..] + "endobj\n";
        }

        string catalogOut = catalog;
        if (bookmarks.Count > 0)
        {
            if (catalog.Contains("/Outlines", StringComparison.Ordinal)) throw Bad("/Outlines déjà présent");
            int rootNo = newObj++;
            // niveau de frères : numéros d'objets attribués d'abord (ordre du plan), puis écrits avec Prev/Next/First/Last/Count
            List<(PdfBookmark B, int No)> Number(IReadOnlyList<PdfBookmark> siblings) => siblings.Select(b => (b, newObj++)).ToList();
            int Write(List<(PdfBookmark B, int No)> level, int parentNo)
            {
                int descendants = 0;
                for (int i = 0; i < level.Count; i++)
                {
                    var (b, no) = level[i];
                    var kids = Number(b.Children ?? []);
                    int sub = Write(kids, no);
                    descendants += 1 + sub;
                    var sb = new StringBuilder();
                    sb.Append($"{no} 0 obj\n<</Title {HexTitle(b.Title)} /Parent {parentNo} 0 R");
                    if (i > 0) sb.Append($" /Prev {level[i - 1].No} 0 R");
                    if (i < level.Count - 1) sb.Append($" /Next {level[i + 1].No} 0 R");
                    if (kids.Count > 0) sb.Append($" /First {kids[0].No} 0 R /Last {kids[^1].No} 0 R /Count {sub}");
                    sb.Append($" /Dest {Dest(b.Page)}>>\nendobj\n");
                    body[no] = sb.ToString();
                }
                return descendants;
            }
            var top = Number(bookmarks);
            int all = Write(top, rootNo);
            body[rootNo] = $"{rootNo} 0 obj\n<</Type /Outlines /First {top[0].No} 0 R /Last {top[^1].No} 0 R /Count {all}>>\nendobj\n";
            int cc = catalog.LastIndexOf(">>", StringComparison.Ordinal);
            if (cc < 0) throw Bad("catalogue");
            catalogOut = catalog[..cc] + $" /Outlines {rootNo} 0 R /PageMode /UseOutlines" + catalog[cc..];
            body[catalogNo] = catalogOut + "endobj\n";
        }

        // ajout : objets, xref (sous-sections de numéros consécutifs), trailer avec /Prev
        var outBytes = new List<byte>(pdf.Length + 4096);
        outBytes.AddRange(pdf);
        if (pdf[^1] != (byte)'\n') outBytes.Add((byte)'\n');   // Skia ne termine pas « %%EOF » par un saut de ligne
        var offs = new SortedDictionary<int, int>();
        foreach (var (no, s) in body.OrderBy(k => k.Key))
        {
            offs[no] = outBytes.Count;
            outBytes.AddRange(Encoding.Latin1.GetBytes(s));
        }
        int xrefAt = outBytes.Count;
        var x = new StringBuilder("xref\n");
        var keys = offs.Keys.ToList();
        for (int i = 0; i < keys.Count;)
        {
            int j = i;
            while (j + 1 < keys.Count && keys[j + 1] == keys[j] + 1) j++;
            x.Append(keys[i].ToString(CultureInfo.InvariantCulture)).Append(' ').Append(j - i + 1).Append('\n');
            for (int k = i; k <= j; k++) x.Append(offs[keys[k]].ToString("0000000000", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            i = j + 1;
        }
        int totalSize = Math.Max(size.Success ? int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture) : count, newObj);
        x.Append($"trailer\n<</Size {totalSize} /Root {catalogNo} 0 R {info} /Prev {prev} {id}>>\nstartxref\n{xrefAt}\n%%EOF\n");
        outBytes.AddRange(Encoding.Latin1.GetBytes(x.ToString()));
        return outBytes.ToArray();
    }

    /// <summary>Chaîne PDF en UTF-16BE avec BOM, en hexadécimal (aucun échappement à gérer).</summary>
    internal static string HexTitle(string title)
    {
        var sb = new StringBuilder("<FEFF");
        foreach (var b in Encoding.BigEndianUnicode.GetBytes(title)) sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        return sb.Append('>').ToString();
    }

    private static InvalidOperationException Bad(string what) => new("structure PDF inattendue (" + what + ") : signets et liens non ajoutés");
}
