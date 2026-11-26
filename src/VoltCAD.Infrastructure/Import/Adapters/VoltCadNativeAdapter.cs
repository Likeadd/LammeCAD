using VoltCAD.Application.Exchange.Adapters;
using VoltCAD.Domain;
using VoltCAD.Domain.Exchange.Neutral;
using VoltCAD.Infrastructure.Persistence;

namespace VoltCAD.Infrastructure.Import.Adapters;

/// <summary>
/// Projet VoltCAD (<c>.vcad</c>) lu sur la copie privée par <see cref="ProjectStore.OpenReadOnly"/> : nouveau projet sans chemin. Une version future ou un fichier
/// endommagé est refusé ; les révisions ne sont pas reprises (une ligne « manquant » chacune).
/// </summary>
public sealed class VoltCadNativeAdapter : IProjectAdapter
{
    public string Id => "vcad";
    public ValueList<string> Extensions => ValueList.Of(".vcad");
    public long MaxBytes => SqliteFile.MaxFileBytes;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).Equals(".vcad", StringComparison.OrdinalIgnoreCase)
        ? new ProbeResult(ProbeStatus.Supported, "VoltCAD", null, "exchange.probe.vcad", default) : ProbeResult.Unknown;

    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            cancel.ThrowIfCancellationRequested();
            var file = ProjectStore.OpenReadOnly(source.Path);
            cancel.ThrowIfCancellationRequested();
            var content = file.Document.Entities.OrderBy(e => e.Id.Value).ToValueList();
            var items = content.Select(e => new ConversionItem(ItemOutcome.Imported, e.GetType().Name, e.Id.ToString(), ""))
                .Concat(file.Revisions.Entries.Select(r => new ConversionItem(ItemOutcome.Missing, "revision", r.Info.Id.ToString("N"), $"révision « {r.Info.Name} » non reprise dans le nouveau projet")))
                // avertissements de lecture (table des révisions illisible, révision corrompue) : pertes à reconnaître, jamais silencieuses
                .Concat(file.Warnings.Select((w, i) => new ConversionItem(ItemOutcome.Missing, "warning", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    w.Replace(source.Path, source.FileName, StringComparison.OrdinalIgnoreCase))));
            return Result<AdapterPreview, ConversionReport>.Ok(AdapterPreview.ForNewProject(
                ConversionReport.Of(Id, "VoltCAD", file.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), items), content));
        }
        // toute autre exception de lecture d'un fichier non fiable est déjà typée « corrompu » par ProjectStore
        catch (Exception ex) when (ex is ProjectCorruptedException or UnsupportedVersionException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, "VoltCAD", "", source.FileName, ex.Message.Replace(source.Path, source.FileName, StringComparison.OrdinalIgnoreCase)));
        }
    }
}
