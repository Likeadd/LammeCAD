namespace LammeCAD.Domain.Reports;

/// <summary>Champs identifiés de chaque source. En plus : <c>attr.&lt;nom&gt;</c> (attribut de l'entité principale, texte).</summary>
public static class ReportFields
{
    public const string AttributePrefix = "attr.";

    private static ReportField T(string id, string header) => new(id, header, FieldKind.Text);
    private static ReportField N(string id, string header, FieldKind k) => new(id, header, k);

    private static readonly ReportField[] ArticleFields =
        { T("article", "Article"), T("manufacturer", "Fabricant"), T("supplier", "Fournisseur"), T("family", "Famille") };

    private static readonly Dictionary<ReportSource, ReportField[]> Fields = new()
    {
        [ReportSource.Bom] = new[]
        {
            T("reference", "Référence"), T("designation", "Désignation"), T("manufacturer", "Fabricant"), T("family", "Famille"),
            T("supplier", "Fournisseur"), T("supplierReference", "Réf. fournisseur"), N("quantity", "Quantité", FieldKind.Quantity), T("unit", "Unité"),
            T("tags", "Repères"), N("unitPrice", "Prix unitaire", FieldKind.Currency), N("totalPrice", "Prix total", FieldKind.Currency),
            N("weight", "Poids unitaire (kg)", FieldKind.Decimal), N("totalWeight", "Poids total (kg)", FieldKind.Decimal),
            T("status", "État"), T("replacement", "Remplacement"), T("datasheet", "Fiche technique"),
            T("folio", "Folios"), T("location", "Localisations"), T("section", "Sections"), T("tag", "Repère"),
        },
        [ReportSource.Components] = new[]
        {
            T("tag", "Repère"), T("section", "Section"), T("location", "Localisation"), N("folio", "Folio", FieldKind.Integer), T("position", "Emplacement"),
            T("symbol", "Symbole"), T("name", "Nom"), T("description", "Description"), N("members", "Représentations", FieldKind.Integer),
        }.Concat(ArticleFields).ToArray(),
        [ReportSource.Symbols] = new[]
        {
            N("folio", "Folio", FieldKind.Integer), T("position", "Emplacement"), T("tag", "Repère"), T("symbol", "Symbole"), T("name", "Nom"),
            T("role", "Rôle"), T("isDevice", "Équipement"), T("section", "Section"), T("location", "Localisation"),
        }.Concat(ArticleFields).ToArray(),
        [ReportSource.Wires] = new[]
        {
            T("folio", "Folio"), T("position", "Emplacement"), T("number", "N° de fil"), T("type", "Type"),
            N("section", "Section (mm²)", FieldKind.Decimal), N("length", "Longueur (mm)", FieldKind.Decimal), T("potential", "Potentiel"),
            T("cable", "Âme"), T("color", "Couleur"), T("voltage", "Tension"),
        },
        [ReportSource.Cables] = new[]
        {
            T("tag", "Repère"), T("designation", "Désignation"), T("type", "Type"), N("cores", "Âmes", FieldKind.Integer),
            N("section", "Section (mm²)", FieldKind.Decimal), N("length", "Longueur (m)", FieldKind.Decimal), T("from", "Origine"), T("to", "Destination"),
            T("fromLocation", "Localisation origine"), T("toLocation", "Localisation destination"), T("construction", "Construction"),
        }.Concat(ArticleFields).ToArray(),
        [ReportSource.Terminals] = new[]
        {
            T("strip", "Bornier"), T("number", "N°"), T("designation", "Désignation"), N("levels", "Niveaux", FieldKind.Integer), T("kind", "Type"),
            T("reserved", "Réserve"), T("location", "Localisation"), N("folio", "Folio", FieldKind.Integer), T("position", "Emplacement"),
        }.Concat(ArticleFields).ToArray(),
        [ReportSource.Io] = new[]
        {
            T("plc", "Automate"), T("module", "Carte"), T("address", "Adresse"), T("type", "Type"), N("channel", "Canal", FieldKind.Integer),
            T("signal", "Signal"), T("comment", "Commentaire"), T("device", "Appareil"), T("position", "Emplacement"), T("deviceLocation", "Emplacement appareil"),
        },
        [ReportSource.CrossReferences] = new[]
        {
            T("kind", "Type"), T("tag", "Repère / label"), T("from", "Origine"), T("to", "Renvoi"), T("detail", "Détail"), T("folio", "Folio"),
        },
        [ReportSource.Folios] = new[]
        {
            N("number", "N° d'ordre", FieldKind.Integer), T("label", "N°"), T("name", "Nom"), T("title", "Titre"), T("kind", "Type"), T("revision", "Indice"),
            N("symbols", "Symboles", FieldKind.Integer), N("wires", "Fils", FieldKind.Integer),
        },
        [ReportSource.Signals] = new[]
        {
            T("name", "Signal"), T("number", "N° de fil"), T("voltage", "Tension"), N("wires", "Fils", FieldKind.Integer), N("pins", "Broches", FieldKind.Integer), T("folios", "Folios"),
        },
        [ReportSource.Connections] = new[]
        {
            T("number", "N° de fil"), T("from", "Tenant"), T("to", "Aboutissant"), T("potential", "Potentiel"), T("cable", "Câble"), T("core", "Âme"),
            T("color", "Couleur"), N("section", "Section (mm²)", FieldKind.Decimal), T("first", "Première extrémité"),
        },
        [ReportSource.Issues] = new[]
        {
            T("module", "Module"), T("kind", "Anomalie"), T("subject", "Objet"), T("detail", "Détail"), T("folio", "Folio"),
            T("severity", "Gravité"), T("rule", "Règle"), T("fingerprint", "Empreinte"),
        },
    };

    /// <summary>Champs de la source (ordre d'affichage par défaut).</summary>
    public static IReadOnlyList<ReportField> For(ReportSource source) =>
        Fields.TryGetValue(source, out var f) ? f : throw new ArgumentOutOfRangeException(nameof(source));

    public static ReportField? Find(ReportSource source, string field) =>
        Fields.TryGetValue(source, out var f) ? f.FirstOrDefault(x => string.Equals(x.Id, field, StringComparison.Ordinal)) : null;

    /// <summary>Champ connu, ou <c>attr.&lt;nom&gt;</c> avec un nom non blanc de 1 à 64 caractères sans contrôle (même règle que l'édition en masse).</summary>
    public static bool IsValid(ReportSource source, string field) =>
        Find(source, field) != null || IsAttributeField(field);

    /// <summary><c>attr.&lt;nom&gt;</c>, nom non blanc de 1 à 64 caractères sans caractère de contrôle.</summary>
    public static bool IsAttributeField(string field) =>
        field.StartsWith(AttributePrefix, StringComparison.Ordinal) && field.Length - AttributePrefix.Length is >= 1 and <= 64
        && !field.Any(char.IsControl) && field[AttributePrefix.Length..].Trim().Length > 0;

    public static FieldKind Kind(ReportSource source, string field) => Find(source, field)?.Kind ?? FieldKind.Text;

    public static string Header(ReportSource source, string field) =>
        Find(source, field)?.Header ?? (field.StartsWith(AttributePrefix, StringComparison.Ordinal) ? field[AttributePrefix.Length..] : field);
}
