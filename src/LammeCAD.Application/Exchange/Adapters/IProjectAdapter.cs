using LammeCAD.Application.Documents;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Exchange.Adapters;

public enum ProbeStatus { Supported, RecognizedOnly, Refused, Unknown }

/// <summary>Reconnaissance d'un fichier par son NOM seul. <see cref="Alternatives"/> : identifiants de procédures possibles (<c>dxf</c>, <c>spreadsheet</c>).</summary>
public sealed record ProbeResult(ProbeStatus Status, string Format, string? Version, string MessageKey, ValueList<string> Alternatives)
{
    public static readonly ProbeResult Unknown = new(ProbeStatus.Unknown, "", null, "exchange.probe.unknown", default);
}

/// <summary>Destination : nouveau projet, ou projet courant (dessin et tableur seulement).</summary>
public enum ImportTarget { NewProject, CurrentDocument }

/// <summary>Choix de l'utilisateur. <see cref="Document"/> : document cible (projet courant ; remplacé par un document neuf si la cible est un nouveau projet).</summary>
public sealed record AdapterOptions(ImportTarget Target, ProjectDocument Document, ISymbolCatalog Symbols, Guid Seed)
{
    public DxfImportOptions? Dxf { get; init; }
    public ImportOptions? Table { get; init; }
    public TabularReadOptions? TableRead { get; init; }
    public ImportMapping? Mapping { get; init; }
}

/// <summary>
/// Aperçu prêt à valider. Soit le contenu complet d'un nouveau projet (<see cref="Content"/>), soit une application en UNE transaction
/// (<see cref="Apply"/>) sur <see cref="Document"/> à la révision <see cref="Revision"/>.
/// </summary>
public sealed record AdapterPreview
{
    private AdapterPreview(ConversionReport report, ImportTarget target) { Report = report; Target = target; }

    public ConversionReport Report { get; }
    public ImportTarget Target { get; }
    public ValueList<Entity> Content { get; private init; }
    public ProjectDocument? Document { get; private init; }
    public int Revision { get; private init; }
    public Action? Apply { get; private init; }

    public static AdapterPreview ForNewProject(ConversionReport report, ValueList<Entity> content) => new(report, ImportTarget.NewProject) { Content = content };

    public static AdapterPreview ForDocument(ConversionReport report, ImportTarget target, ProjectDocument document, Action apply) =>
        new(report, target) { Document = document, Revision = document.Revision, Apply = apply };
}

/// <summary>Copie privée d'une source : les adaptateurs ne lisent que <see cref="Path"/>. La libération supprime la copie.</summary>
public sealed class SourceSnapshot : IDisposable
{
    private Action? _delete;

    public SourceSnapshot(string originalPath, string path, string fileName, long length, string sha256, Action delete)
    {
        OriginalPath = originalPath; Path = path; FileName = fileName; Length = length; Sha256 = sha256; _delete = delete;
    }

    /// <summary>Chemin d'origine : réservé au contrôle d'empreinte (<see cref="ISourceSnapshotFactory.IsUnchanged"/>).</summary>
    public string OriginalPath { get; }
    public string Path { get; }
    public string FileName { get; }
    public long Length { get; }
    public string Sha256 { get; }

    public void Dispose() => Interlocked.Exchange(ref _delete, null)?.Invoke();
}

/// <summary>Instantanés de source (Infrastructure) : un seul flux de lecture, taille bornée, liens et flux alternatifs refusés.</summary>
public interface ISourceSnapshotFactory
{
    Result<SourceSnapshot, string> Take(string path, long maxBytes, CancellationToken cancel);
    bool IsUnchanged(SourceSnapshot s);
}

/// <summary>Adaptateur d'un format de projet : reconnaissance par le nom, puis aperçu sur une copie privée ; n'écrit jamais.</summary>
public interface IProjectAdapter
{
    string Id { get; }
    ValueList<string> Extensions { get; }
    /// <summary>Nom seulement : aucune lecture.</summary>
    ProbeResult Probe(string fileName);
    /// <summary>Refus = rapport avec au moins une erreur, jamais d'exception hors annulation.</summary>
    Result<AdapterPreview, ConversionReport> Preview(SourceSnapshot source, AdapterOptions options, CancellationToken cancel);
    /// <summary>Taille maximale de la source.</summary>
    long MaxBytes => 64L * 1024 * 1024;
}
