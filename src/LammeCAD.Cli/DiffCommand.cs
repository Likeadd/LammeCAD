using System.Text;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;

namespace LammeCAD.Cli;

/// <summary><c>lammecad diff</c> : compare deux états (courant/dernière révision, deux révisions, ou deux fichiers) ; sortie texte ou JSON <c>lammecad-diff/1</c>.</summary>
internal static class DiffCommand
{
    private sealed record Side(IReadOnlyList<Entity> Entities, DiffSide Info);

    public static int Run(CliArguments a, CliIo io)
    {
        if (a.Positional.Count is < 1 or > 2) throw new UsageException("un ou deux fichiers .vcad attendus");
        var format = a.Choice("--format", "text", "text", "json");
        var fromRev = a.Value("--from-revision");
        var toRev = a.Value("--to-revision");
        bool two = a.Positional.Count == 2;
        if (two && (fromRev != null || toRev != null)) throw new UsageException("--from-revision et --to-revision s'appliquent au premier fichier seul");

        var pathA = a.Positional[0];
        var fileA = CliCommon.Open(pathA, withRevisions: !two, io);
        Side from, to;
        if (two)
        {
            var fileB = CliCommon.Open(a.Positional[1], withRevisions: false, io);
            from = Current(fileA, pathA, "file");
            to = Current(fileB, a.Positional[1], "file");
        }
        else
        {
            var log = fileA.Revisions;
            RevisionEntry start = fromRev != null ? Find(log, fromRev) : log.Entries.LastOrDefault()
                ?? throw new CliExit(ExitCodes.Input, "le projet n'a aucune révision à comparer");
            from = Revision(start);
            to = toRev != null ? Revision(Find(log, toRev)) : Current(fileA, pathA, "current");
        }

        var diff = ProjectDiff.Compare(from.Entities, to.Entities);
        var options = new DiffJsonOptions(a.Has("--with-values"), new EntityDescriber(from.Entities), new EntityDescriber(to.Entities));
        io.Out.Write(format == "json" ? DiffJson.Write(diff, from.Info, to.Info, options) + "\n" : Text(diff, from.Info, to.Info, options));
        return diff.IsEmpty ? ExitCodes.Success : ExitCodes.Findings;
    }

    private static Side Current(LammeCAD.Infrastructure.Persistence.ProjectFile file, string path, string kind)
    {
        var entities = file.Document.Entities.ToList();
        return new Side(entities, new DiffSide(kind, RevisionPayload.Hash(entities), path));
    }

    private static RevisionEntry Find(RevisionLog log, string key)
    {
        RevisionEntry? e = Guid.TryParse(key, out var id) ? log.Find(id) : null;
        e ??= log.Entries.FirstOrDefault(r => string.Equals(r.Info.Name, key, StringComparison.OrdinalIgnoreCase));
        return e ?? throw new CliExit(ExitCodes.Input, $"révision introuvable : {CliText.Clean(key)}");
    }

    private static Side Revision(RevisionEntry e)
    {
        if (e.Info.Corrupted) throw new CliExit(ExitCodes.Input, $"révision « {CliText.Clean(e.Info.Name)} » corrompue : {CliText.Clean(e.Info.CorruptionReason)}");
        try { return new Side(e.Content.Load(), new DiffSide("revision", e.Info.ContentSha256, null, e.Info.Id, e.Info.Name)); }
        catch (InvalidDataException ex) { throw new CliExit(ExitCodes.Input, $"révision « {CliText.Clean(e.Info.Name)} » illisible : {CliText.Clean(ex.Message)}", ex); }
    }

    internal static string Text(ProjectDiffReport diff, DiffSide from, DiffSide to, DiffJsonOptions options)
    {
        var sb = new StringBuilder();
        sb.Append($"De : {Describe(from)}\nVers : {Describe(to)}\n");
        foreach (var e in diff.Entries)
        {
            var state = e.Kind == DiffKind.Removed ? options.BeforeState : options.AfterState;
            var designation = state != null && state.Contains(e.Id) ? state.Describe(e.Id) : e.Id.ToString();
            var folio = state?.FolioNumber(e.Id) is { } n ? $" (folio {n})" : "";
            sb.Append(e.Kind switch { DiffKind.Added => "+", DiffKind.Removed => "-", _ => "~" }).Append('\t').Append(e.EntityType).Append('\t')
              .Append(CliText.Clean(designation)).Append(folio);
            if (e.ChangedProperties.Count > 0) sb.Append('\t').Append(string.Join(", ", e.ChangedProperties));
            sb.Append('\n');
        }
        sb.Append($"Résumé : {diff.Count(DiffKind.Added)} ajoutée(s), {diff.Count(DiffKind.Removed)} supprimée(s), {diff.Count(DiffKind.Modified)} modifiée(s)\n");
        return sb.ToString();
    }

    private static string Describe(DiffSide s) =>
        s.Kind == "revision" ? $"révision « {CliText.Clean(s.RevisionName)} »" : s.Kind == "current" ? $"état courant de {CliText.Clean(s.Path)}" : CliText.Clean(s.Path);
}
