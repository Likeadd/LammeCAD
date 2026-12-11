using LammeCAD.Application.Variants;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Revisions;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Plugins;
using LammeCAD.Infrastructure.Reports;

namespace LammeCAD.Cli;

/// <summary><c>lammecad export</c> : exporte un rapport ou le rapport de vérification vers <c>--out</c> (seul fichier écrit, atomiquement).</summary>
internal static class ExportCommand
{
    private static readonly string[] Reserved =
        { "CON", "PRN", "AUX", "NUL", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
          "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "CONIN$", "CONOUT$" };

    public static int Run(CliArguments a, CliIo io)
    {
        var input = CliCommon.SingleInput(a);
        bool check = a.Has("--check");
        var report = a.Value("--report");
        if (check == (report != null)) throw new UsageException(check ? "--check et --report sont exclusifs" : "--report <id|fichier.json> ou --check attendu");
        var outArg = a.Value("--out") ?? throw new UsageException("--out attendu");
        var format = a.Value("--format");
        if (format != null && !ExportFormats.All.Contains(format)) throw new UsageException($"valeur invalide pour --format : « {CliText.Clean(format)} » (csv, xlsx, pdf, json)");
        format ??= ExportFormats.FromExtension(outArg) ?? throw new UsageException("format d'export non déductible de l'extension de --out : préciser --format");

        var outPath = ValidateOut(outArg, input, a.Has("--force"));

        var file = CliCommon.Open(input, withRevisions: false, io);
        var sha = RevisionPayload.Hash(file.Document.Entities);
        CliCommon.SelectVariant(file, a.Value("--variant"));
        var symbols = CliCommon.LoadSymbols(a.Value("--symbols"), io.Env);
        var articles = CliCommon.LoadCatalog(a.Value("--catalog"));
        var extra = CliCommon.LoadPlugins(a.Value("--plugins"), io);

        // calculs hors du try : un défaut interne rend 70, une définition illisible 3 ; seul l'appel d'écriture rend 4
        if (check)
        {
            var ctx = CliCommon.Context(file, symbols, articles, extra);
            var result = ProjectVerifier.Run(ctx);
            WriteOut(() => VerificationExport.Write(result, ctx, outPath, format, new VerificationJsonOptions(input, sha, file.SchemaVersion)));
        }
        else
        {
            var definition = Definition(report!);
            var entities = VariantProjection.Current(file.Document).Entities.ToList();
            var potentials = new LammeCAD.Domain.Potentials.PotentialEngine(symbols)
                .Compute(entities.OfType<LammeCAD.Domain.Entities.FolioEntity>());
            var table = ReportEngine.Run(entities, symbols, articles, potentials, null, definition);
            WriteOut(() =>
            {
                switch (format)
                {
                    case "csv": ReportExport.WriteCsv(table, outPath); break;
                    case "xlsx": ReportExport.WriteExcel(table, outPath); break;
                    case "pdf": ReportExport.WritePdf(table, outPath); break;
                    default: ExportFormats.WriteText(outPath, PluginExports.ToJson(table) + "\n"); break;
                }
            });
        }
        return ExitCodes.Success;
    }

    private static void WriteOut(Action write)
    {
        try { write(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliExit(ExitCodes.Output, $"écriture impossible : {CliText.Clean(ex.Message)}", ex);
        }
    }

    /// <summary>Modèle prédéfini (id) ou définition <c>lammecad-report/1</c> (fichier) ; illisible : usage invalide (id) ou code 3 (fichier).</summary>
    private static ReportDefinition Definition(string report)
    {
        if (ReportTemplates.Find(report) is { } t) return t;
        if (!File.Exists(report))
            throw new UsageException($"rapport inconnu : « {CliText.Clean(report)} » (modèles : {string.Join(", ", ReportTemplates.All.Select(d => d.Key))} ; ou un fichier .json)");
        try { return ReportDefinitionStore.Read(report); }
        catch (LibraryValidationException ex) { throw new CliExit(ExitCodes.Input, $"définition de rapport illisible : {CliText.Clean(string.Join(" ; ", ex.Errors))}", ex); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new CliExit(ExitCodes.Input, $"définition de rapport illisible : {CliText.Clean(ex.Message)}", ex); }
    }

    /// <summary>
    /// Cible de <c>--out</c> : jamais un projet ni une bibliothèque (.vcad/.vlib), le fichier d'entrée (casse ignorée), un périphérique,
    /// un dossier absent, ni un fichier existant sans <c>--force</c>. Aucun dossier n'est créé. Rend le chemin complet.
    /// </summary>
    internal static string ValidateOut(string outArg, string input, bool force)
    {
        void Refuse(string why) => throw new CliExit(ExitCodes.Output, $"sortie refusée : {why} ({CliText.Clean(outArg)})");
        if (outArg.Any(char.IsControl)) Refuse("caractère de contrôle dans le chemin");
        var norm = outArg.Replace('/', '\\');
        if (norm.StartsWith(@"\\.\", StringComparison.Ordinal) || norm.StartsWith(@"\\?\", StringComparison.Ordinal)) Refuse("chemin de périphérique");
        foreach (var segment in norm.Split('\\'))
        {
            var stem = segment.Split('.')[0].TrimEnd(' ', ':');
            if (stem.Length > 0 && Reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)) Refuse("nom de périphérique réservé");
        }
        string full;
        try { full = Path.GetFullPath(outArg); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { throw new CliExit(ExitCodes.Output, $"chemin invalide : {CliText.Clean(ex.Message)}", ex); }
        // un « : » après la lettre de lecteur désigne un flux de données alternatif NTFS (« projet.vcad:x.csv ») : jamais autorisé
        if (full.IndexOf(':', 2) >= 0 || (full.Length > 1 && full[1] != ':' && full.Contains(':'))) Refuse("flux de données alternatif ou « : » interdit dans le chemin");
        var ext = Path.GetExtension(full);
        if (ext.Equals(".vcad", StringComparison.OrdinalIgnoreCase) || ext.Equals(".vlib", StringComparison.OrdinalIgnoreCase)) Refuse("l'extension .vcad/.vlib est réservée aux projets et bibliothèques");
        try
        {
            if (string.Equals(full, Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase)) Refuse("c'est le fichier d'entrée");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { /* entrée illisible : traitée à l'ouverture */ }
        var dir = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Refuse("dossier inexistant");
        if (Directory.Exists(full)) Refuse("c'est un dossier");
        if (File.Exists(full) && !force) Refuse("le fichier existe (utiliser --force)");
        return full;
    }
}
