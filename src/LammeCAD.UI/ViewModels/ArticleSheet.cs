using System.Globalization;
using System.Text;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;

namespace LammeCAD.UI.ViewModels;

/// <summary>Texte de la fiche d'un article : identité, caractéristiques, accessoires (comptés d'office) et articles associés (proposés à l'affectation).</summary>
public static class ArticleSheet
{
    public static string Describe(Article? a, IArticleCatalog? catalog)
    {
        if (a == null) return "";
        var sb = new StringBuilder();
        var head = string.Join(" ", new[] { a.Manufacturer.Trim(), a.Reference.Trim() }.Where(s => s.Length > 0));
        sb.AppendLine(Text.Format("p22.sheet.head", head, a.Designation.Trim()).TrimEnd(' ', '—'));
        if (a.Family.Trim().Length > 0) sb.AppendLine(Text.Format("p22.sheet.family", a.Family.Trim()));
        if (a.Supplier.Trim().Length > 0 || a.SupplierReference.Trim().Length > 0) sb.AppendLine(Text.Format("p22.sheet.supplier", a.Supplier.Trim(), a.SupplierReference.Trim()));
        if (a.DatasheetUrl.Length > 0) sb.AppendLine(Text.Format("p22.sheet.datasheet", a.DatasheetUrl));
        sb.AppendLine().AppendLine(Text.Get("p22.sheet.characteristics"));
        if (a.Characteristics.Count == 0) sb.AppendLine("  " + Text.Get("p22.sheet.none"));
        foreach (var kv in a.Characteristics.OrderBy(k => k.Key, StringComparer.CurrentCultureIgnoreCase)) sb.AppendLine($"  {kv.Key} : {kv.Value}");
        Section(sb, "p22.sheet.accessories", a.Accessories, catalog);
        Section(sb, "p22.sheet.associated", a.Associated, catalog);
        return sb.ToString().TrimEnd();
    }

    private static void Section(StringBuilder sb, string titleKey, ValueList<ArticleAccessory> items, IArticleCatalog? catalog)
    {
        sb.AppendLine().AppendLine(Text.Get(titleKey));
        if (items.Count == 0) { sb.AppendLine("  " + Text.Get("p22.sheet.none")); return; }
        foreach (var x in items)
        {
            var q = ArticleRefText.Quantity(x.Quantity);
            if (catalog?.Find(x.Reference) is { } found)
                sb.AppendLine("  " + Text.Format("p22.sheet.item", q, string.Join(" — ", new[] { found.Reference.Trim(), found.Designation.Trim() }.Where(s => s.Length > 0))));
            else sb.AppendLine("  " + Text.Format("p22.sheet.unknown", q, x.Reference.Trim()));
        }
    }
}
