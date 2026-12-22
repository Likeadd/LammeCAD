using System.Text;

namespace LammeCAD.Application.Help;

/// <summary>Fragment d'une ligne d'aide ; <see cref="Link"/> : cible d'un lien, nulle sinon.</summary>
public sealed record HelpSpan(string Text, bool Bold = false, bool Code = false, string? Link = null);

public enum HelpBlockKind { Heading, Paragraph, Bullet, Numbered, Code, Table }

/// <summary>
/// Bloc d'une page d'aide. <see cref="Level"/> : niveau de titre (1 à 3) ou retrait de liste (0, 1…) ; <see cref="Number"/> : numéro d'une étape ;
/// <see cref="Rows"/> : lignes d'un tableau, la première étant l'en-tête.
/// </summary>
public sealed record HelpBlock(HelpBlockKind Kind, IReadOnlyList<HelpSpan> Spans, int Level = 0, int Number = 0, IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpSpan>>>? Rows = null);

/// <summary>
/// Lecture du Markdown des pages d'aide installées : titres, paragraphes, listes, tableaux, blocs de code, gras, code et liens. Ce qui n'est pas reconnu
/// reste affiché comme du texte ; aucun HTML n'est interprété.
/// </summary>
public static class HelpMarkdown
{
    public static IReadOnlyList<HelpBlock> Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var blocks = new List<HelpBlock>();
        var pending = new StringBuilder();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');

        void Flush()
        {
            if (pending.Length == 0) return;
            blocks.Add(new HelpBlock(HelpBlockKind.Paragraph, Inline(pending.ToString())));
            pending.Clear();
        }

        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var text = line.Trim();
            int indent = line.Length - line.TrimStart().Length;
            if (text.Length == 0) { Flush(); continue; }

            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                var code = new List<string>();
                while (++i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) code.Add(lines[i]);
                blocks.Add(new HelpBlock(HelpBlockKind.Code, new[] { new HelpSpan(string.Join("\n", code), Code: true) }));
                continue;
            }

            int hashes = text.TakeWhile(c => c == '#').Count();
            if (hashes is > 0 and <= 6 && text.Length > hashes && text[hashes] == ' ')
            {
                Flush();
                blocks.Add(new HelpBlock(HelpBlockKind.Heading, Inline(text[(hashes + 1)..].Trim()), Math.Min(hashes, 3)));
                continue;
            }

            if (text[0] == '|')
            {
                Flush();
                var rows = new List<IReadOnlyList<IReadOnlyList<HelpSpan>>>();
                for (; i < lines.Length && lines[i].TrimStart().StartsWith('|'); i++)
                {
                    var cells = Cells(lines[i].Trim());
                    if (cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':'))) continue;   // ligne de séparation de l'en-tête
                    rows.Add(cells.Select(Inline).ToList());
                }
                i--;
                blocks.Add(new HelpBlock(HelpBlockKind.Table, Array.Empty<HelpSpan>(), Rows: rows));
                continue;
            }

            if (text.Length > 2 && text[0] is '-' or '*' && text[1] == ' ')
            {
                Flush();
                blocks.Add(new HelpBlock(HelpBlockKind.Bullet, Inline(text[2..].Trim()), indent / 2));
                continue;
            }

            int digits = text.TakeWhile(char.IsAsciiDigit).Count();
            if (digits is > 0 and <= 3 && text.Length > digits + 1 && text[digits] == '.' && text[digits + 1] == ' ')
            {
                Flush();
                blocks.Add(new HelpBlock(HelpBlockKind.Numbered, Inline(text[(digits + 2)..].Trim()), indent / 2, int.Parse(text[..digits], System.Globalization.CultureInfo.InvariantCulture)));
                continue;
            }

            if (pending.Length > 0) pending.Append(' ');
            pending.Append(text);
        }
        Flush();
        return blocks;
    }

    /// <summary>Cellules d'une ligne de tableau ; une barre dans du code (<c>`a|b`</c>) ou échappée ne sépare pas.</summary>
    private static List<string> Cells(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool code = false;
        for (int i = 1; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '\\' && i + 1 < line.Length && line[i + 1] == '|') { cell.Append('|'); i++; continue; }
            if (c == '`') code = !code;
            if (c == '|' && !code) { cells.Add(cell.ToString().Trim()); cell.Clear(); }
            else cell.Append(c);
        }
        if (cell.ToString().Trim().Length > 0) cells.Add(cell.ToString().Trim());
        return cells;
    }

    /// <summary>Gras, code et liens d'une ligne ; une marque sans fermeture reste du texte.</summary>
    public static IReadOnlyList<HelpSpan> Inline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var spans = new List<HelpSpan>();
        Read(text, bold: false, spans);
        return spans;
    }

    private static void Read(string text, bool bold, List<HelpSpan> spans)
    {
        int start = 0, i = 0;
        void Plain(int end) { if (end > start) spans.Add(new HelpSpan(text[start..end], bold)); }
        while (i < text.Length)
        {
            if (text[i] == '`' && text.IndexOf('`', i + 1) is > 0 and var tick)
            {
                Plain(i);
                spans.Add(new HelpSpan(text[(i + 1)..tick], bold, Code: true));
                start = i = tick + 1;
            }
            else if (!bold && string.CompareOrdinal(text, i, "**", 0, 2) == 0 && text.IndexOf("**", i + 2, StringComparison.Ordinal) is > 0 and var stars)
            {
                Plain(i);
                Read(text[(i + 2)..stars], true, spans);
                start = i = stars + 2;
            }
            else if (text[i] == '[' && text.IndexOf("](", i, StringComparison.Ordinal) is > 0 and var mid && text.IndexOf(')', mid) is > 0 and var end)
            {
                Plain(i);
                spans.Add(new HelpSpan(text[(i + 1)..mid].Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal), bold, Link: text[(mid + 2)..end]));
                start = i = end + 1;
            }
            else i++;
        }
        Plain(text.Length);
    }
}
