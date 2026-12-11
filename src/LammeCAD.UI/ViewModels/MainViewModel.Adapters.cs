using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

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
            // le fichier est relu par l'import AVANT d'être écrit : une perte à la relecture est annoncée et confirmée, une note hors périmètre est rapportée
            var (bytes, r) = XmlExchangeWriter.Encode(LammeCAD.Application.Variants.VariantProjection.Current(Doc).Entities.ToList(), Catalog);
            foreach (var n in r.Notes) Log(n);
            var summary = string.Join(Environment.NewLine, r.Notes.Take(12)) + (r.Notes.Count > 12 ? Environment.NewLine + "…" : "");
            if (r.HasLosses && !Ui.AskYesNo(Text.Format("exchange.xml.confirm", summary), warning: true))
            {
                Log(Text.Get("exchange.xml.cancelled"));
                return;
            }
            // remplacement admis seulement après la question du sélecteur de fichier
            new AtomicFileWriter().Write(path, s => s.Write(bytes), given == null);
            Log(Text.Format("exchange.xml.done", r.Elements, path));
            if (!r.HasLosses && r.Notes.Count > 0) Ui.Info(Text.Format("exchange.xml.notes", r.Elements, path, summary));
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
