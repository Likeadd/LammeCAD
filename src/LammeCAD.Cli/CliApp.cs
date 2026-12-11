using System.Reflection;

namespace LammeCAD.Cli;

/// <summary>Contexte d'exécution : dossier de l'exécutable (symboles par défaut) et mode débogage (traces de pile sur erreur interne).</summary>
public sealed record CliEnvironment(string BaseDirectory, bool Debug = false)
{
    public static CliEnvironment FromProcess() =>
        new(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("LAMMECAD_DEBUG") == "1");
}

/// <summary>Codes de sortie de <c>lammecad</c> (spec phase 9 § 7.3).</summary>
public static class ExitCodes
{
    public const int Success = 0, Findings = 1, Usage = 2, Input = 3, Output = 4, Plugin = 5, Environment = 6, Internal = 70;
}

/// <summary>
/// Ligne de commande <c>lammecad check|export|diff</c> : <b>lecture seule</b> (le .vcad, son dossier et les réglages utilisateur ne sont jamais écrits).
/// stdout ne contient que le résultat ; tout diagnostic va sur stderr.
/// </summary>
public static class CliApp
{
    private static readonly HashSet<string> None = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, CommandSpec> Specs = new(StringComparer.Ordinal)
    {
        ["check"] = new("check", new HashSet<string> { "--format", "--fail-on", "--rules", "--symbols", "--catalog", "--plugins", "--variant" }, new HashSet<string> { "--help" }),
        ["export"] = new("export", new HashSet<string> { "--report", "--out", "--format", "--symbols", "--catalog", "--plugins", "--variant" }, new HashSet<string> { "--check", "--force", "--help" }),
        ["diff"] = new("diff", new HashSet<string> { "--from-revision", "--to-revision", "--format" }, new HashSet<string> { "--with-values", "--help" }),
    };

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, CliEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        ArgumentNullException.ThrowIfNull(env);
        string? command = null;
        try
        {
            if (args.Length == 0) throw new UsageException("commande manquante");
            command = args[0];
            if (command is "--help" or "-h" or "help") { stdout.Write(Help.General); return ExitCodes.Success; }
            if (command == "--version") { stdout.Write(Version() + "\n"); return ExitCodes.Success; }
            if (!Specs.TryGetValue(command, out var spec)) throw new UsageException($"commande inconnue : {CliText.Clean(command)}");
            var parsed = CliArguments.Parse(args.Skip(1).ToList(), spec);
            if (parsed.Has("--help")) { stdout.Write(Help.For(command)); return ExitCodes.Success; }
            var io = new CliIo(stdout, stderr, env);
            return command switch
            {
                "check" => CheckCommand.Run(parsed, io),
                "export" => ExportCommand.Run(parsed, io),
                _ => DiffCommand.Run(parsed, io),
            };
        }
        catch (UsageException ex)
        {
            stderr.Write($"lammecad : {CliText.Clean(ex.Message)}\n{(command != null && Specs.ContainsKey(command) ? Help.Short(command) : Help.ShortGeneral)}");
            return ExitCodes.Usage;
        }
        catch (CliExit ex)
        {
            stderr.Write($"lammecad : {CliText.Clean(ex.Message)}\n");
            return ex.Code;
        }
        catch (Exception ex)
        {
            stderr.Write($"lammecad : erreur interne : {CliText.Clean(ex.Message)}\n");
            if (env.Debug) stderr.Write(CliText.Clean(ex.ToString()).Replace("\r", "") + "\n");
            return ExitCodes.Internal;
        }
    }

    public static string Version() =>
        "lammecad " + (typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.1.0");
}

/// <summary>Flux de sortie de la commande en cours.</summary>
internal sealed record CliIo(TextWriter Out, TextWriter Err, CliEnvironment Env);

internal static class Help
{
    public const string General =
        "lammecad — vérification, export et comparaison de projets LammeCAD (lecture seule)\n\n" +
        "Usage :\n" +
        "  lammecad check  <fichier.vcad> [--format text|json] [--fail-on error|warning|info|never] [--rules <id,...>]\n" +
        "                 [--symbols <dossier>] [--catalog <fichier.vlib>] [--plugins <dossier>] [--variant <nom|tout>]\n" +
        "  lammecad export <fichier.vcad> --report <id|fichier.json> --out <chemin> [--format csv|xlsx|pdf|json] [--force]\n" +
        "                 [--symbols <dossier>] [--catalog <fichier.vlib>] [--plugins <dossier>] [--variant <nom|tout>]\n" +
        "  lammecad export <fichier.vcad> --check --out <chemin> [--format csv|xlsx|pdf|json] [--force] [...]\n" +
        "  lammecad diff   <a.vcad> [<b.vcad>] [--from-revision <nom|id>] [--to-revision <nom|id>] [--format text|json] [--with-values]\n" +
        "  lammecad --version | --help | <commande> --help\n\n" +
        "Codes de sortie : 0 succès · 1 constats ou différences · 2 usage · 3 fichier illisible · 4 écriture refusée · 5 extension invalide · 6 environnement incomplet · 70 erreur interne\n" +
        "Les contrôles de puissance et d'implantation sont indicatifs : ils ne valent pas vérification normative.\n";

    public const string ShortGeneral = "Usage : lammecad check|export|diff <fichier.vcad> [options] — lammecad --help pour l'aide complète.\n";

    public static string Short(string command) => $"Usage : lammecad {command} … — lammecad {command} --help pour l'aide de la commande.\n";

    public static string For(string command) => command switch
    {
        "check" =>
            "lammecad check <fichier.vcad> [options]\n" +
            "  --format text|json     format de sortie (défaut : text)\n" +
            "  --fail-on <gravité>    error (défaut) | warning | info | never : seuil donnant le code 1\n" +
            "  --rules <id,...>       limite la vérification à ces règles\n" +
            "  --symbols <dossier>    bibliothèque de symboles (défaut : assets/symbols à côté de l'exécutable)\n" +
            "  --catalog <fichier>    catalogue d'articles .vlib (sinon les règles article.* ne sont pas évaluées)\n" +
            "  --plugins <dossier>    extensions déclaratives à appliquer (approuvées par cet appel)\n" +
            "  --variant <nom|tout>   variante du projet à lire (défaut : celle qui est active dans le fichier)\n",
        "export" =>
            "lammecad export <fichier.vcad> (--report <id|fichier.json> | --check) --out <chemin> [options]\n" +
            "  --format csv|xlsx|pdf|json   (défaut : déduit de l'extension de --out)\n" +
            "  --force                      remplace un fichier existant\n" +
            "  --symbols, --catalog, --plugins, --variant  comme pour check\n" +
            "  Refus (code 4) : extension .vcad/.vlib, fichier d'entrée, périphérique, fichier existant sans --force.\n",
        _ =>
            "lammecad diff <a.vcad> [<b.vcad>] [options]\n" +
            "  sans b : état courant de a contre sa dernière révision (ou --from-revision / --to-revision)\n" +
            "  avec b : état courant de a contre état courant de b\n" +
            "  --format text|json   (défaut : text)\n" +
            "  --with-values        ajoute les valeurs des entités au JSON\n",
    };
}
