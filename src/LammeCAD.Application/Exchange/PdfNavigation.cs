using System.Text.RegularExpressions;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Exchange;

/// <summary>
/// Options de l'export PDF. <see cref="Bookmarks"/> : plan du document (un signet par folio) ; <see cref="Links"/> : renvois croisés cliquables vers
/// le folio cible ; <see cref="PdfA"/> : PDF/A-2b demandé à Skia (XMP, identifiant, profil de sortie sRGB) ; conformité non validée par un outil
/// externe (veraPDF) dans ce dépôt. <see cref="Attachments"/> : documents joints au projet incorporés au PDF (fichiers joints du PDF, panneau
/// « Pièces jointes » du lecteur) ; jamais en PDF/A (le PDF/A-2 n'admet que des fichiers PDF/A incorporés).
/// </summary>
public sealed record PdfExportOptions(bool Bookmarks = true, bool Links = true, bool PdfA = false, bool Attachments = false)
{
    /// <summary>Aucune option : PDF « simple » (comportement d'origine).</summary>
    public bool IsPlain => this is { Bookmarks: false, Links: false, PdfA: false, Attachments: false };
}

/// <summary>Fichier incorporé au PDF : nom de fichier seul, description, octets (contenu non interprété).</summary>
public sealed record PdfEmbeddedFile(string Name, string Description, byte[] Data);

/// <summary>
/// Folio exporté : repère de signet « n – titre » et nombre de colonnes (une colonne hors grille n'est jamais liée). <see cref="Section"/> non vide :
/// le signet est rangé sous le signet de sa section ; les sections sont créées dans l'ordre de la liste des folios (ordre du dossier).
/// </summary>
public sealed record PdfFolioRef(EntityId Id, int Number, string Label, int Columns, string Section = "", string Display = "");

/// <summary>Navigation PDF : options, folios du projet (cibles possibles) et format d'affichage des renvois (réglage du projet).</summary>
public sealed record PdfNavigation(PdfExportOptions Options, IReadOnlyList<PdfFolioRef> Folios, CrossRefFormat Format)
{
    /// <summary>
    /// Avertissement non bloquant de l'écrivain (ex. structure du PDF non reconnue : PDF écrit sans signets ni liens). L'export ne doit jamais
    /// échouer pour la seule navigation ; l'appelant reprend le message dans son rapport.
    /// </summary>
    public Action<string>? Warn { get; init; }

    /// <summary>Fichiers à incorporer (pièces jointes du projet), dans l'ordre d'affichage.</summary>
    public IReadOnlyList<PdfEmbeddedFile> Files { get; init; } = [];
}

/// <summary>Renvoi trouvé dans un texte : position (indices dans la chaîne), folio et colonne cités.</summary>
public readonly record struct XrefToken(int Start, int Length, int FolioNumber, int Column);

/// <summary>Reconnaissance des emplacements de renvoi (<see cref="CrossRefText"/>) dans un texte de dessin.</summary>
public static partial class PdfXrefTokens
{
    [GeneratedRegex(@"\S+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
    [GeneratedRegex(@"^/(\d{1,6})\.(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex SlashDot();
    [GeneratedRegex(@"^(\d{1,6})-(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex Dash();
    [GeneratedRegex(@"^(\d{1,6})\.(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex Dot();

    [GeneratedRegex(@"^/(\S+)\.(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex LabeledSlashDot();
    [GeneratedRegex(@"^(\S+)-(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex LabeledDash();
    [GeneratedRegex(@"^(\S+)\.(\d{1,6})$", RegexOptions.CultureInvariant)]
    private static partial Regex LabeledDot();

    /// <summary>
    /// Comme <see cref="Find"/>, mais le folio cité est son numéro <b>affiché</b> (« A-03 », « 2a ») : dernière coupure (colonne en chiffres) ;
    /// le texte du folio est rendu tel quel, à rapprocher de <see cref="PdfFolioRef.Display"/>.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length, string Folio, int Column)> FindLabeled(string text, CrossRefFormat format)
    {
        ArgumentNullException.ThrowIfNull(text);
        var re = format switch { CrossRefFormat.Dash => LabeledDash(), CrossRefFormat.Dot => LabeledDot(), _ => LabeledSlashDot() };
        var list = new List<(int, int, string, int)>();
        foreach (Match w in Word().Matches(text))
        {
            var m = re.Match(w.Value);
            if (m.Success) list.Add((w.Index, w.Length, m.Groups[1].Value, int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Mots du texte (séparés par des blancs) qui ont exactement la forme d'un emplacement dans <paramref name="format"/> ; les autres sont ignorés.</summary>
    public static IReadOnlyList<XrefToken> Find(string text, CrossRefFormat format)
    {
        ArgumentNullException.ThrowIfNull(text);
        var re = format switch { CrossRefFormat.Dash => Dash(), CrossRefFormat.Dot => Dot(), _ => SlashDot() };
        var list = new List<XrefToken>();
        foreach (Match w in Word().Matches(text))
        {
            var m = re.Match(w.Value);
            if (m.Success)
                list.Add(new XrefToken(w.Index, w.Length, int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
        }
        return list;
    }
}
