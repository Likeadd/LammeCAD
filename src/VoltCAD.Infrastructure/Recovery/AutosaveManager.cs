using System.Security.Cryptography;
using System.Text;
using VoltCAD.Application.Documents;
using VoltCAD.Infrastructure.Persistence;

namespace VoltCAD.Infrastructure.Recovery;

/// <summary>Copie de récupération détectée au démarrage. <see cref="SourcePath"/> est vide pour un document jamais enregistré.</summary>
public sealed record RecoveryEntry(string AutosavePath, string SourcePath, DateTime SavedUtc);

/// <summary>Copies périodiques dans <c>%LOCALAPPDATA%\VoltCAD\autosave</c> ; ne modifie jamais l'état « enregistré » du document.</summary>
public sealed class AutosaveManager
{
    private const string SourceKey = "source_path";
    private readonly string _dir;

    public AutosaveManager(string? directory = null)
    {
        _dir = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoltCAD", "autosave");
    }

    private string FileFor(string? projectPath)
    {
        var key = projectPath == null ? "untitled" : Path.GetFullPath(projectPath).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(_dir, hash + ".autosave.vcad");
    }

    /// <summary>Écrit la copie de récupération (atomique). <paramref name="projectPath"/> nul = document jamais enregistré.</summary>
    public string Write(ProjectDocument doc, string? projectPath)
    {
        var file = FileFor(projectPath);
        ProjectStore.WriteAtomic(doc.Entities.ToList(), file,
            new Dictionary<string, string> { [SourceKey] = projectPath == null ? "" : Path.GetFullPath(projectPath) }, null);
        return file;
    }

    /// <summary>Supprime la copie (après enregistrement ou fermeture propre).</summary>
    public void Discard(string? projectPath)
    {
        var f = FileFor(projectPath);
        if (File.Exists(f)) File.Delete(f);
    }

    /// <summary>Copies à proposer : documents sans fichier, ou copie plus récente que le fichier d'origine. Les copies illisibles sont ignorées.</summary>
    public IReadOnlyList<RecoveryEntry> FindRecoverable()
    {
        var list = new List<RecoveryEntry>();
        if (!Directory.Exists(_dir)) return list;
        foreach (var f in Directory.EnumerateFiles(_dir, "*.autosave.vcad"))
        {
            try
            {
                var meta = ProjectStore.ReadMeta(f);
                var source = meta.GetValueOrDefault(SourceKey, "");
                var saved = DateTime.Parse(meta["saved_utc"], null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime();
                if (source == "" || !File.Exists(source) || File.GetLastWriteTimeUtc(source) < saved)
                    list.Add(new RecoveryEntry(f, source, saved));
            }
            catch (Exception ex) when (ex is ProjectCorruptedException or KeyNotFoundException or FormatException) { }
        }
        return list.OrderByDescending(e => e.SavedUtc).ToList();
    }
}
