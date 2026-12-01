using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.Infrastructure.Plugins;

/// <summary>
/// Exécution d'un export d'extension : <see cref="ReportEngine.Run"/> sur la définition de l'extension, puis un écrivain existant
/// (CSV, Excel, PDF) vers un chemin choisi par l'utilisateur. Aucune autre transformation ; seule une extension approuvée exporte.
/// </summary>
public static class PluginExports
{
    public static void Run(LoadedPlugin plugin, string exportId, IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog? articles,
        PotentialResult? potentials, string format, string path)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (plugin.State != PluginState.Approved) throw new InvalidOperationException($"l'extension « {plugin.Id} » n'est pas approuvée");
        var export = plugin.Exports.FirstOrDefault(e => e.Id == exportId) ?? throw new ArgumentException($"export inconnu : {exportId}");
        if (!export.Formats.Contains(format)) throw new ArgumentException($"format « {format} » non déclaré par l'export « {exportId} »");
        var table = ReportEngine.Run(entities, symbols, articles, potentials, null, export.Definition);
        switch (format)
        {
            case "csv": ReportExport.WriteCsv(table, path); break;
            case "xlsx": ReportExport.WriteExcel(table, path); break;
            case "pdf": ReportExport.WritePdf(table, path); break;
            case "json": ExportFormats.WriteText(path, ToJson(table) + "\n"); break;
            default: throw new ArgumentException($"format d'export inconnu : {format}");
        }
    }

    /// <summary>Table en JSON (<c>lammecad-table/1</c>) : titre, colonnes, lignes de texte.</summary>
    public static string ToJson(ReportTable table)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", "lammecad-table/1");
            w.WriteString("title", table.Title);
            w.WriteStartArray("columns");
            foreach (var c in table.Columns) w.WriteStringValue(c.Header);
            w.WriteEndArray();
            w.WriteStartArray("rows");
            foreach (var r in table.Rows)
            {
                w.WriteStartArray();
                foreach (var c in r.Cells) w.WriteStringValue(c.Text);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()).Replace("\r\n", "\n");
    }
}
