using System.Text;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Cli;

/// <summary><c>lammecad check</c> : vérifie un projet (lecture seule) ; sortie texte ou JSON <c>lammecad-check/1</c>.</summary>
internal static class CheckCommand
{
    public static int Run(CliArguments a, CliIo io)
    {
        var path = CliCommon.SingleInput(a);
        var format = a.Choice("--format", "text", "text", "json");
        var failOn = a.Choice("--fail-on", "error", "error", "warning", "info", "never");

        CliCommon.ValidateBuiltInRules(a.Value("--rules"));
        var file = CliCommon.Open(path, withRevisions: false, io);
        var sha = RevisionPayload.Hash(file.Document.Entities);
        CliCommon.SelectVariant(file, a.Value("--variant"));
        var symbols = CliCommon.LoadSymbols(a.Value("--symbols"), io.Env);
        var articles = CliCommon.LoadCatalog(a.Value("--catalog"));
        var extra = CliCommon.LoadPlugins(a.Value("--plugins"), io);
        var filter = CliCommon.RuleFilter(a.Value("--rules"), extra);

        var ctx = CliCommon.Context(file, symbols, articles, extra);
        var report = ProjectVerifier.Run(ctx, filter);

        if (format == "json")
        {
            io.Out.Write(VerificationJson.Write(report, new VerificationJsonOptions(path, sha, file.SchemaVersion, ctx)) + "\n");
        }
        else io.Out.Write(Text(report, ctx));

        if (failOn == "never") return ExitCodes.Success;
        var threshold = failOn switch { "info" => Severity.Info, "warning" => Severity.Warning, _ => Severity.Error };
        return report.Worst is { } worst && worst >= threshold ? ExitCodes.Findings : ExitCodes.Success;
    }

    /// <summary>Texte pour le terminal : toute valeur issue du fichier est nettoyée des caractères de contrôle.</summary>
    internal static string Text(VerificationReport report, VerificationContext ctx)
    {
        var sb = new StringBuilder();
        foreach (var f in report.Findings)
        {
            var subject = f.Subject is { } s ? ctx.Describe(s) : "";
            var folio = f.FolioId is { } fid && ctx.FolioNumber(fid) is { } n ? $" (folio {n})" : "";
            sb.Append(VerificationReport.Label(f.Severity)).Append('\t').Append(f.RuleId).Append('\t').Append(CliText.Clean(subject)).Append(folio)
              .Append('\t').Append(CliText.Clean(f.Message));
            if (f.Detail.Length > 0) sb.Append(" — ").Append(CliText.Clean(f.Detail));
            sb.Append('\n');
        }
        sb.Append($"Résumé : {report.Count(Severity.Error)} erreur(s), {report.Count(Severity.Warning)} avertissement(s), {report.Count(Severity.Info)} information(s)\n");
        foreach (var d in report.Disclaimers) sb.Append("Avertissement : ").Append(CliText.Clean(d)).Append('\n');
        foreach (var g in report.Skipped.GroupBy(x => x.Reason).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.Append($"Règles non évaluées ({CliText.Clean(g.Key)}) : {string.Join(", ", g.Select(x => x.RuleId))}\n");
        return sb.ToString();
    }
}
