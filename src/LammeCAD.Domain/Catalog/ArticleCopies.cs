namespace LammeCAD.Domain.Articles;

/// <summary>Duplication d'un article du catalogue : copie sous une nouvelle référence libre.</summary>
public static class ArticleCopies
{
    public const string Suffix = "-COPIE";

    /// <summary>
    /// Copie de <paramref name="source"/> dont la référence est <c>RÉF-COPIE</c>, puis <c>RÉF-COPIE2</c>… première clé libre du catalogue (tronquée pour rester
    /// valide). Les champs sont repris tels quels, sauf la date (gérée par le catalogue) et le remplacement (jamais vers soi-même).
    /// </summary>
    public static Article Next(IArticleCatalog catalog, Article source)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(source);
        var baseRef = source.Reference.Trim();
        for (int n = 1; n < 10_000; n++)
        {
            var tail = Suffix + (n == 1 ? "" : n.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var head = baseRef.Length + tail.Length > ArticleValidator.MaxReference ? baseRef[..(ArticleValidator.MaxReference - tail.Length)] : baseRef;
            if (head.Length > 0 && char.IsHighSurrogate(head[^1])) head = head[..^1];   // jamais une paire de substitution coupée
            var reference = head.TrimEnd() + tail;
            if (catalog.Find(reference) != null) continue;
            return source with { Reference = reference, Updated = null, Replacement = "", Obsolete = false };
        }
        throw new InvalidOperationException($"aucune référence libre pour la copie de {source.Reference}");
    }
}
