using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LammeCAD.Domain;
using LammeCAD.Domain.Generation;
using LammeCAD.Domain.Macros;

namespace LammeCAD.Infrastructure.Import;

/// <summary>
/// Lecture et écriture XML d'une <see cref="ProjectRecipe"/> (fichier modifiable, produit au besoin par d'autres outils). Entrée non fiable :
/// DTD et entités refusées, taille, nombre d'éléments et longueurs bornés, refus au premier défaut avec son numéro de ligne.
/// </summary>
public static class ProjectRecipeXml
{
    public const string Root = "lammecad-project";
    public const int Version = 1, MaxChars = 4 * 1024 * 1024, MaxFolios = 500, MaxMacros = 2000, MaxFills = MacroRules.MaxOptions, MaxText = 256, MaxOption = 32;

    /// <summary>Propriétés de dossier reconnues (nom du projet, client, affaire).</summary>
    public static readonly IReadOnlyList<string> PropertyNames = new[] { "name", "client", "job" };

    public static Result<ProjectRecipe, string> Parse(string? xml)
    {
        if (string.IsNullOrEmpty(xml)) return Result<ProjectRecipe, string>.Fail("fichier vide");
        if (xml.Length > MaxChars) return Result<ProjectRecipe, string>.Fail($"fichier trop volumineux ({xml.Length} caractères > {MaxChars})");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxChars, MaxCharactersFromEntities = 0,
            IgnoreComments = true, IgnoreProcessingInstructions = true, IgnoreWhitespace = true,
        };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var doc = XDocument.Load(reader, LoadOptions.SetLineInfo);
            return Read(doc.Root);
        }
        catch (XmlException ex) { return Result<ProjectRecipe, string>.Fail($"XML illisible (ligne {ex.LineNumber}) : {ex.Message}"); }
        catch (FormatException ex) { return Result<ProjectRecipe, string>.Fail(ex.Message); }
    }

    private static Result<ProjectRecipe, string> Read(XElement? root)
    {
        if (root == null || root.Name.LocalName != Root || root.Name.NamespaceName.Length > 0) return Result<ProjectRecipe, string>.Fail($"racine <{Root}> absente");
        if (Attr(root, "version") is { Length: > 0 } v && v != Version.ToString(CultureInfo.InvariantCulture))
            return Result<ProjectRecipe, string>.Fail($"version de description non prise en charge : {v}");
        var props = ValueMap.Empty;
        var folios = new List<RecipeFolio>();
        int macros = 0;
        foreach (var node in Elements(root))
        {
            switch (node.Name.LocalName)
            {
                case "property":
                    var name = Required(node, "name").ToLowerInvariant();
                    if (!PropertyNames.Contains(name)) throw Fail(node, $"propriété inconnue « {name} » (attendu : {string.Join(", ", PropertyNames)})");
                    if (props.ContainsKey(name)) throw Fail(node, $"propriété en double : {name}");
                    props = props.With(name, Text(node, "value", required: false));
                    break;
                case "group":
                    var group = Required(node, "name");
                    var gOption = OptionOf(node);
                    foreach (var f in Elements(node))
                    {
                        if (f.Name.LocalName != "folio") throw Fail(f, $"élément <{f.Name.LocalName}> inattendu dans <group>");
                        folios.Add(ReadFolio(f, group, gOption, ref macros));
                    }
                    break;
                case "folio":
                    folios.Add(ReadFolio(node, "", "", ref macros));
                    break;
                default:
                    throw Fail(node, $"élément <{node.Name.LocalName}> inattendu");
            }
            if (folios.Count > MaxFolios) throw Fail(node, $"plus de {MaxFolios} folios");
        }
        if (folios.Count == 0) return Result<ProjectRecipe, string>.Fail("aucun folio décrit");
        return Result<ProjectRecipe, string>.Ok(new ProjectRecipe(props, folios.ToValueList()));
    }

    private static RecipeFolio ReadFolio(XElement f, string group, string groupOption, ref int count)
    {
        var option = OptionOf(f);
        if (groupOption.Length > 0 && option.Length > 0 && !string.Equals(option, groupOption, StringComparison.OrdinalIgnoreCase))
            throw Fail(f, $"option « {option} » d'un folio dans un groupe d'option « {groupOption} »");
        var list = new List<RecipeMacro>();
        foreach (var m in Elements(f))
        {
            if (m.Name.LocalName != "macro") throw Fail(m, $"élément <{m.Name.LocalName}> inattendu dans <folio>");
            if (++count > MaxMacros) throw Fail(m, $"plus de {MaxMacros} macros");
            var values = ValueMap.Empty;
            var fills = new List<RecipeFill>();
            foreach (var c in Elements(m))
            {
                if (c.Name.LocalName == "var") values = Var(c, values);
                else if (c.Name.LocalName == "option-point")
                {
                    if (fills.Count >= MaxFills) throw Fail(c, $"plus de {MaxFills} points d'option remplis");
                    var fv = ValueMap.Empty;
                    foreach (var x in Elements(c))
                    {
                        if (x.Name.LocalName != "var") throw Fail(x, $"élément <{x.Name.LocalName}> inattendu dans <option-point>");
                        fv = Var(x, fv);
                    }
                    fills.Add(new RecipeFill(Required(c, "name"), Required(c, "macro"), fv, OptionOf(c), LineOf(c)));
                }
                else throw Fail(c, $"élément <{c.Name.LocalName}> inattendu dans <macro>");
            }
            list.Add(new RecipeMacro(Required(m, "name"), values, OptionOf(m), fills.ToValueList(), LineOf(m)));
        }
        return new RecipeFolio(Required(f, "name"), Text(f, "title", required: false), group, option.Length > 0 ? option : groupOption, list.ToValueList(), LineOf(f));
    }

    private static ValueMap Var(XElement x, ValueMap values)
    {
        var name = Required(x, "name");
        if (values.ContainsKey(name)) throw Fail(x, $"variable en double : {name}");
        var value = Text(x, "value", required: false);
        if (MacroRules.ValidateValue(value) is { } bad) throw Fail(x, $"{name} : {bad}");
        return values.With(name, value);
    }

    private static IEnumerable<XElement> Elements(XElement e)
    {
        foreach (var n in e.Nodes())
        {
            if (n is XElement x)
            {
                if (x.Name.NamespaceName.Length > 0) throw Fail(x, $"espace de noms inattendu : {x.Name.NamespaceName}");
                yield return x;
            }
            else if (n is XText t && t.Value.Trim().Length > 0) throw Fail(e, $"texte inattendu dans <{e.Name.LocalName}>");
        }
    }

    private static string? Attr(XElement e, string name) => e.Attribute(name)?.Value;

    private static string Text(XElement e, string name, bool required)
    {
        var v = Attr(e, name);
        if (v == null) return required ? throw Fail(e, $"attribut « {name} » absent de <{e.Name.LocalName}>") : "";
        v = v.Trim();
        if (v.Length > MaxText || v.Any(char.IsControl)) throw Fail(e, $"attribut « {name} » de <{e.Name.LocalName}> : {MaxText} caractères au plus, sans caractère de contrôle");
        return v;
    }

    private static string Required(XElement e, string name)
    {
        var v = Text(e, name, required: true);
        return v.Length > 0 ? v : throw Fail(e, $"attribut « {name} » vide dans <{e.Name.LocalName}>");
    }

    private static string OptionOf(XElement e)
    {
        var o = Text(e, "option", required: false);
        if (o.Length > MaxOption || o.IndexOfAny(new[] { ',', ';' }) >= 0) throw Fail(e, $"option invalide « {o} » ({MaxOption} caractères au plus, sans « , » ni « ; »)");
        return o;
    }

    private static int LineOf(XElement e) => e is IXmlLineInfo li && li.HasLineInfo() ? li.LineNumber : 0;

    private static FormatException Fail(XElement e, string message) => new(LineOf(e) > 0 ? $"ligne {LineOf(e)} : {message}" : message);

    /// <summary>XML (UTF-8, indenté) relu à l'identique par <see cref="Parse"/> (aux numéros de ligne près).</summary>
    public static string Write(ProjectRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(new Utf8StringWriter(sb), new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false }))
        {
            w.WriteStartElement(Root);
            w.WriteAttributeString("version", Version.ToString(CultureInfo.InvariantCulture));
            foreach (var key in PropertyNames)
                if (recipe.Properties.TryGetValue(key, out var pv))
                {
                    w.WriteStartElement("property");
                    w.WriteAttributeString("name", key);
                    w.WriteAttributeString("value", pv);
                    w.WriteEndElement();
                }
            string? openGroup = null;
            foreach (var f in recipe.Folios)
            {
                if (openGroup != null && f.Group != openGroup) { w.WriteEndElement(); openGroup = null; }
                if (f.Group.Length > 0 && openGroup == null) { w.WriteStartElement("group"); w.WriteAttributeString("name", f.Group); openGroup = f.Group; }
                w.WriteStartElement("folio");
                w.WriteAttributeString("name", f.Name);
                if (f.Title.Length > 0) w.WriteAttributeString("title", f.Title);
                if (f.Option.Length > 0) w.WriteAttributeString("option", f.Option);
                foreach (var m in f.Macros)
                {
                    w.WriteStartElement("macro");
                    w.WriteAttributeString("name", m.Name);
                    if (m.Option.Length > 0) w.WriteAttributeString("option", m.Option);
                    WriteVars(w, m.Values);
                    foreach (var x in m.Fills)
                    {
                        w.WriteStartElement("option-point");
                        w.WriteAttributeString("name", x.Point);
                        w.WriteAttributeString("macro", x.Macro);
                        if (x.Option.Length > 0) w.WriteAttributeString("option", x.Option);
                        WriteVars(w, x.Values);
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            if (openGroup != null) w.WriteEndElement();
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    private static void WriteVars(XmlWriter w, ValueMap values)
    {
        foreach (var (k, v) in values.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            w.WriteStartElement("var");
            w.WriteAttributeString("name", k);
            w.WriteAttributeString("value", v);
            w.WriteEndElement();
        }
    }

    /// <summary>Le texte est enregistré en UTF-8 : la déclaration XML doit le dire (un <see cref="StringWriter"/> annoncerait « utf-16 »).</summary>
    private sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
