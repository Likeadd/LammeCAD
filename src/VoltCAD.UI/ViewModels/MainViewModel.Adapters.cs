using VoltCAD.Application.Documents;
using VoltCAD.Application.Localization;
using VoltCAD.Infrastructure.Exchange;
using VoltCAD.Infrastructure.Export;

namespace VoltCAD.UI.ViewModels;

/// <summary>Assistant d'import et export XML d'échange (spec 18 § 8, L7-g). Aucun export vers un format propriétaire.</summary>
public sealed partial class MainViewModel
{
    partial void RegisterAdapterCommands()
    {
        Reg("file.import.assistant", "Assistant d'import…", "Fichier", "F-14", null, _ => Ui.ShowImportAssistant(this), sep: true);
        Reg("file.export.xml", "Exporter en XML d'échange…", "Fichier", "F-14", null, p => ExportXml(p as string));
    }

    private void ExportXml(string? given)
    {
        var path = given ?? Ui.PickSaveFile(Text.Get("exchange.xml.filter"), Text.Get("cmd.file.export.xml"), ".xml", Doc.Info?.Name ?? "projet");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (!path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) throw new IOException(Text.Get("exchange.xml.extension"));
            if (Doc.InTransaction) throw new InvalidOperationException(Text.Get("exchange.xml.busy"));
            // remplacement admis seulement après la question du sélecteur de fichier
            var r = XmlExchangeWriter.Write(Doc.Entities.ToList(), Catalog, new AtomicFileWriter(), path, overwrite: given == null);
            foreach (var n in r.Notes) Log(n);
            Log(Text.Format("exchange.xml.done", r.Elements, path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            Log(ex.Message);
            Ui.Warn(ex.Message);
        }
    }

    /// <summary>Affiche un projet créé par l'assistant : « modifié », sans chemin. L'appelant a déjà obtenu <see cref="ConfirmDiscard"/>.</summary>
    internal void ShowImportedProject(ProjectDocument document, string sourceName)
    {
        _autosave.Discard(_path);
        SetDocument(document, null, null, true);
        Log(Text.Format("exchange.created", sourceName));
    }
}
