using LammeCAD.Application.Variants;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plugins;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Verification;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Infrastructure.Plugins;

namespace LammeCAD.Cli;

/// <summary>Ressources partagées par les commandes : ouverture en lecture seule, environnement (symboles, catalogue), extensions.</summary>
internal static class CliCommon
{
    /// <summary>Un seul fichier d'entrée positionnel exactement.</summary>
    public static string SingleInput(CliArguments a, string what = "un fichier .vcad")
    {
        if (a.Positional.Count == 0) throw new UsageException($"{what} attendu");
        if (a.Positional.Count > 1) throw new UsageException("un seul fichier attendu");
        return a.Positional[0];
    }

    /// <summary>Ouverture en lecture seule. Fichier illisible, corrompu, de version non prise en charge ou trop grand : code 3.</summary>
    public static ProjectFile Open(string path, bool withRevisions, CliIo io)
    {
        if (!File.Exists(path)) throw new CliExit(ExitCodes.Input, $"fichier introuvable : {CliText.Clean(path)}");
        if (File.Exists(path + ".lock"))
            io.Err.Write("lammecad : avertissement : projet ouvert dans l'interface ; l'analyse porte sur la dernière version enregistrée\n");
        try { return ProjectStore.OpenReadOnly(path, withRevisions); }
        catch (Exception ex) when (ex is ProjectCorruptedException or UnsupportedVersionException or InvalidDataException or FileNotFoundException
            or IOException or UnauthorizedAccessException or SqliteException or JsonException or ArgumentException)
        {
            throw new CliExit(ExitCodes.Input, $"fichier illisible : {CliText.Clean(ex.Message)}", ex);
        }
    }

    /// <summary>Bibliothèque de symboles (dossier de JSON) ; introuvable ou invalide : code 6.</summary>
    public static ISymbolCatalog LoadSymbols(string? dir, CliEnvironment env)
    {
        dir ??= Path.Combine(env.BaseDirectory, "assets", "symbols");
        if (!Directory.Exists(dir)) throw new CliExit(ExitCodes.Environment, $"bibliothèque de symboles introuvable : {CliText.Clean(dir)}");
        try
        {
            var files = Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var n = Path.GetFileName(f);
                    return !n.StartsWith('_') || n.Equals("_reference.json", StringComparison.OrdinalIgnoreCase);
                })
                .Order(StringComparer.Ordinal).ToList();
            if (files.Count == 0) throw new CliExit(ExitCodes.Environment, $"aucun symbole dans {CliText.Clean(dir)}");
            return new InMemorySymbolCatalog(SymbolLibraryStore.ImportJsonFiles(files));
        }
        catch (Exception ex) when (ex is LibraryValidationException or IOException or UnauthorizedAccessException)
        {
            throw new CliExit(ExitCodes.Environment, $"bibliothèque de symboles illisible : {CliText.Clean(ex.Message)}", ex);
        }
    }

    /// <summary>Catalogue d'articles .vlib, nul si non demandé ; introuvable ou illisible : code 6.</summary>
    public static IArticleCatalog? LoadCatalog(string? file)
    {
        if (file == null) return null;
        if (!File.Exists(file)) throw new CliExit(ExitCodes.Environment, $"catalogue d'articles introuvable : {CliText.Clean(file)}");
        try { return SqliteArticleCatalog.Open(file); }
        catch (Exception ex) when (ex is LibraryValidationException or IOException or UnauthorizedAccessException or SqliteException or InvalidDataException or ProjectCorruptedException)
        {
            throw new CliExit(ExitCodes.Environment, $"catalogue d'articles illisible : {CliText.Clean(ex.Message)}", ex);
        }
    }

    /// <summary>
    /// Extensions du dossier <c>--plugins</c> : les passer explicitement vaut approbation pour cet appel (la CLI ne lit aucun réglage
    /// utilisateur). Extension invalide ou illisible : code 5, aucune analyse.
    /// </summary>
    public static IReadOnlyList<IVerificationRule> LoadPlugins(string? dir, CliIo io)
    {
        if (dir == null) return Array.Empty<IVerificationRule>();
        if (!Directory.Exists(dir)) throw new CliExit(ExitCodes.Plugin, $"dossier d'extensions introuvable : {CliText.Clean(dir)}");
        var (first, _) = Discover(dir, new Dictionary<string, string>());
        var approvals = first.Where(p => p.State == PluginState.PendingApproval).ToDictionary(p => p.Id, p => p.ContentSha256);
        var (plugins, diags) = Discover(dir, approvals);
        bool failed = false;
        foreach (var d in diags)
        {
            if (d.Severity == Severity.Error) failed = true;
            if (d.Severity != Severity.Info) io.Err.Write($"lammecad : extension {CliText.Clean(d.Path)} : {CliText.Clean(d.Message)}\n");
        }
        if (failed || plugins.Any(p => p.State == PluginState.Invalid))
            throw new CliExit(ExitCodes.Plugin, "extension invalide : aucune analyse effectuée");
        // fichier modifié entre les deux lectures : jamais d'extension écartée en silence (des règles attendues ne seraient pas évaluées)
        if (plugins.FirstOrDefault(p => p.State == PluginState.Changed) is { } changed)
            throw new CliExit(ExitCodes.Plugin, $"extension {CliText.Clean(changed.Id)} modifiée pendant la lecture : aucune analyse effectuée");
        return plugins.Where(p => p.State == PluginState.Approved).OrderBy(p => p.Id, StringComparer.Ordinal).SelectMany(p => p.Rules.ToRules(p.Id)).ToList();
    }

    /// <summary>Découverte des extensions (substituable par les tests pour simuler une modification concurrente).</summary>
    internal static Func<string, IReadOnlyDictionary<string, string>, (IReadOnlyList<LoadedPlugin> Plugins, IReadOnlyList<PluginDiagnostic> Diagnostics)> Discover = PluginLoader.Discover;

    /// <summary>Potentiels calculés une seule fois (le vérificateur ne les recalcule jamais).</summary>
    public static PotentialResult Potentials(ProjectDocumentView doc, ISymbolCatalog symbols)
    {
        var engine = new PotentialEngine(symbols);
        return engine.Compute(doc.Entities.OfType<FolioEntity>());
    }

    /// <summary>Contexte de vérification complet (potentiels, catalogue, extensions).</summary>
    public static VerificationContext Context(ProjectFile file, ISymbolCatalog symbols, IArticleCatalog? articles, IReadOnlyList<IVerificationRule> extra)
    {
        var entities = VariantProjection.Current(file.Document).Entities.ToList();
        var potentials = new PotentialEngine(symbols).Compute(entities.OfType<FolioEntity>());
        return new VerificationContext(entities, symbols, articles, potentials, null, null, null, extra);
    }

    /// <summary>
    /// <c>--variant</c> : nom d'une variante du projet, ou <c>tout</c> pour le projet entier ; sans l'option, la variante active enregistrée dans le
    /// fichier. Le choix ne porte que sur le document en mémoire : le fichier n'est jamais écrit. Nom inconnu : usage invalide.
    /// </summary>
    public static void SelectVariant(ProjectFile file, string? name)
    {
        if (name == null) return;
        var table = VariantTable.Of(file.Document.Info);
        var chosen = table.Variants.FirstOrDefault(v => string.Equals(v.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (chosen == null && !string.Equals(name.Trim(), "tout", StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"variante inconnue : « {CliText.Clean(name)} » (variantes du projet : {CliText.Clean(table.Variants.Count == 0 ? "aucune" : string.Join(", ", table.Variants.Select(v => v.Name)))} ; ou « tout »)");
        if (table.Active?.Id == chosen?.Id) return;
        var info = file.Document.Info!;
        using var tx = file.Document.Begin("variante");
        tx.Update(info with { Settings = chosen == null ? info.Settings.Without(VariantTable.ActiveKey) : info.Settings.With(VariantTable.ActiveKey, chosen.Id) });
        tx.Commit();
    }

    /// <summary>
    /// Validation précoce de <c>--rules</c>, avant toute ouverture : les identifiants intégrés inconnus sont un usage invalide (2) ;
    /// les identifiants <c>plugin.*</c> ne sont connus qu'après le chargement des extensions (<see cref="RuleFilter"/>).
    /// </summary>
    public static void ValidateBuiltInRules(string? rules)
    {
        if (rules == null) return;
        var wanted = rules.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (wanted.Length == 0) throw new UsageException("--rules attend au moins un identifiant");
        var known = ProjectVerifier.BuiltInRules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var unknown = wanted.FirstOrDefault(w => !w.StartsWith("plugin.", StringComparison.Ordinal) && !known.Contains(w));
        if (unknown != null) throw new UsageException($"règle inconnue : {CliText.Clean(unknown)}");
    }

    /// <summary>Filtre de règles de <c>--rules</c> ; identifiant inconnu : usage invalide.</summary>
    public static Func<string, bool>? RuleFilter(string? rules, IReadOnlyList<IVerificationRule> extra)
    {
        if (rules == null) return null;
        var wanted = rules.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0) throw new UsageException("--rules attend au moins un identifiant");
        var known = ProjectVerifier.BuiltInRules.Select(r => r.Id).Concat(extra.Select(r => r.Descriptor.Id)).ToHashSet(StringComparer.Ordinal);
        var unknown = wanted.FirstOrDefault(w => !known.Contains(w));
        if (unknown != null) throw new UsageException($"règle inconnue : {CliText.Clean(unknown)}");
        return wanted.Contains;
    }
}

/// <summary>Vue minimale d'un document (évite de dépendre du type Application dans les signatures utilitaires).</summary>
internal readonly record struct ProjectDocumentView(IEnumerable<Entity> Entities);
