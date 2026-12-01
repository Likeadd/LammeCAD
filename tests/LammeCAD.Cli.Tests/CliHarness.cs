using System.Security.Cryptography;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Cli;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Cli.Tests;

/// <summary>Les commandes dépendent du dossier courant (chemins relatifs stables dans les sorties) : tests CLI séquentiels.</summary>
[CollectionDefinition("cli", DisableParallelization = true)]
public sealed class CliCollection { }

public sealed record CliResult(int Code, string Out, string Err);

/// <summary>Espace de travail temporaire : g1.vcad, g3.vcad (révision R1), bibliothèque de symboles de test.</summary>
public sealed class Workspace : IDisposable
{
    public Workspace()
    {
        Dir = Path.Combine(Path.GetTempPath(), "lammecad-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        Directory.CreateDirectory(Path.Combine(Dir, "symbols"));
        File.WriteAllText(Path.Combine(Dir, "symbols", "g1.json"), SymbolJson.WriteLibrary(VerificationFixtures.Symbols().All));
        Save("g1.vcad", VerificationFixtures.G1());
        var doc = new ProjectDocument();
        doc.Load(RevisionFixtures.R1());
        var log = new RevisionLog();
        log.Add(new RevisionEntry(new RevisionInfo(RevisionFixtures.R1Id, "R1", "", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "", doc.Count,
            RevisionPayload(RevisionFixtures.R1()), false, null), new MemoryRevisionContent(RevisionFixtures.R1())));
        using (var tx = doc.Begin("G3")) { tx.ReplaceContent(RevisionFixtures.Current()); tx.Commit(); }
        ProjectStore.Save(doc, log, Path.Combine(Dir, "g3.vcad"));
    }

    private static string RevisionPayload(IEnumerable<Entity> es) => LammeCAD.Domain.Revisions.RevisionPayload.Hash(es);

    public string Dir { get; }
    public string P(string name) => Path.Combine(Dir, name);

    public void Save(string name, IEnumerable<Entity> es)
    {
        var doc = new ProjectDocument();
        doc.Load(es);
        ProjectStore.Save(doc, P(name));
    }

    public string Symbols => "symbols";

    /// <summary>Exécute la CLI avec le dossier de l'espace comme dossier courant.</summary>
    public CliResult Run(params string[] args)
    {
        var before = Snapshot();
        var saved = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Dir;
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        int code;
        try { code = CliApp.Run(args, o, e, new CliEnvironment(AppContext.BaseDirectory)); }
        finally { Environment.CurrentDirectory = saved; }
        var after = Snapshot();
        // invariant 8 : les projets sont intacts (empreinte, taille, date) et aucun fichier nouveau n'apparaît à côté d'eux (hors --out)
        foreach (var (name, state) in before.Files.Where(f => f.Key.EndsWith(".vcad", StringComparison.Ordinal)))
            after.Files[name].Should().Be(state, $"{name} ne doit pas changer");
        var outArg = args.SkipWhile(a => a != "--out").Skip(1).FirstOrDefault();
        after.Names.Except(before.Names).Where(n => outArg == null || !string.Equals(n, Path.GetFileName(outArg), StringComparison.OrdinalIgnoreCase))
            .Should().BeEmpty("aucun fichier créé à côté du projet");
        return new CliResult(code, o.ToString(), e.ToString());
    }

    private sealed record Snap(Dictionary<string, (string Sha, long Size, DateTime Time)> Files, HashSet<string> Names);

    private Snap Snapshot() => new(
        Directory.GetFiles(Dir, "*.vcad").ToDictionary(f => Path.GetFileName(f), f => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), new FileInfo(f).Length, new FileInfo(f).LastWriteTimeUtc)),
        Directory.GetFileSystemEntries(Dir).Select(f => Path.GetFileName(f)).ToHashSet());

    public void Dispose() { try { Directory.Delete(Dir, true); } catch (IOException) { } }
}
