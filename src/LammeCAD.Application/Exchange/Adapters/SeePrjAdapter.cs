using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Exchange.Neutral;

namespace LammeCAD.Application.Exchange.Adapters;

/// <summary>
/// Reconnaissance de <c>.seeprj</c> par l'extension seule (ADR-0021 § 10) : format propriétaire JAMAIS ouvert, ni analysé, ni haché, ni renommé, ni exporté.
/// L'utilisateur exporte en DXF ou en tableur depuis le logiciel d'origine. <c>.sep</c> n'est pas ce format.
/// </summary>
public sealed class SeePrjAdapter : IProjectAdapter
{
    public string Id => "seeprj";
    public ValueList<string> Extensions => ValueList.Of(".seeprj");
    public long MaxBytes => 0;

    public ProbeResult Probe(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".seeprj" => new ProbeResult(ProbeStatus.RecognizedOnly, ".seeprj", null, "exchange.probe.seeprj", ValueList.Of("dxf", "spreadsheet")),
        ".sep" => ProbeResult.Unknown with { MessageKey = "exchange.probe.sep" },
        _ => ProbeResult.Unknown,
    };

    /// <summary>Refuse toujours ; <paramref name="source"/> n'est pas lue.</summary>
    public Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel) =>
        Result<AdapterPreview, ConversionReport>.Fail(ConversionReport.Refused(Id, ".seeprj", "", source.FileName, Text.Get("exchange.probe.seeprj")));
}
