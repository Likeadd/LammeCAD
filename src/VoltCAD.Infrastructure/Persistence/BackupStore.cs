using System.Globalization;
using System.Text.RegularExpressions;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Revisions;

namespace VoltCAD.Infrastructure.Persistence;

/// <summary>Sauvegarde de secours : fichier, date de création (UTC, lue dans le nom) et taille.</summary>
public sealed record BackupEntry(string Path, DateTime CreatedUtc, long Bytes);

/// <summary>
/// Sauvegardes de secours d'un projet enregistré, dans <c>&lt;dossier&gt;\&lt;nom&gt;.backups\&lt;nom&gt;.&lt;yyyyMMdd-HHmmss&gt;Z.vcad</c>
/// (suffixe <c>-n</c> en cas de collision). Écriture par <see cref="ProjectStore.SaveCopy"/> (atomique, rien n'est marqué « enregistré »).
/// La rotation ne touche que les fichiers de ce motif dans ce dossier, par chemin explicite, et seulement après une écriture réussie.
/// </summary>
public sealed class BackupStore
{
    public const int MinKeep = 1, MaxKeep = 100;
    private readonly Func<DateTime> _utcNow;

    /// <param name="utcNow">Horloge (UTC) ; injectable pour les tests.</param>
    public BackupStore(Func<DateTime>? utcNow = null) => _utcNow = utcNow ?? (() => DateTime.UtcNow);

    public static int ClampKeep(int keep) => Math.Clamp(keep, MinKeep, MaxKeep);

    public static string FolderFor(string projectPath)
    {
        var dir = System.IO.Path.GetDirectoryName(projectPath) ?? "";
        return System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(projectPath) + ".backups");
    }

    private static Regex PatternFor(string projectPath) =>
        new($@"^{Regex.Escape(System.IO.Path.GetFileNameWithoutExtension(projectPath))}\.(\d{{8}}-\d{{6}})Z(?:-(\d{{1,6}}))?\.vcad$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Écrit l'état courant, puis ne garde que les <paramref name="keep"/> plus récentes. Échec : rien créé, rien supprimé.</summary>
    /// <param name="doc">Document dont l'état courant est écrit.</param>
    /// <param name="revisions">Journal copié tel quel.</param>
    /// <param name="projectPath">Chemin du projet enregistré.</param>
    /// <param name="keep">Nombre de sauvegardes conservées (borné à [1, 100]).</param>
    /// <param name="onTempWritten">Diagnostic/tests : appelé une fois le temporaire validé, avant le remplacement.</param>
    public BackupEntry Create(ProjectDocument doc, RevisionLog revisions, string projectPath, int keep, Action<string>? onTempWritten = null)
    {
        if (string.IsNullOrWhiteSpace(projectPath)) throw new ArgumentException("projet non enregistré", nameof(projectPath));
        keep = ClampKeep(keep);
        var folder = FolderFor(projectPath);
        Directory.CreateDirectory(folder);
        var name = System.IO.Path.GetFileNameWithoutExtension(projectPath);
        var now = _utcNow().ToUniversalTime();
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string target = System.IO.Path.Combine(folder, $"{name}.{stamp}Z.vcad");
        for (int n = 1; File.Exists(target); n++) target = System.IO.Path.Combine(folder, $"{name}.{stamp}Z-{n}.vcad");
        ProjectStore.SaveCopy(doc, revisions, target, onTempWritten);
        Rotate(projectPath, keep);
        return new BackupEntry(target, Parse(System.IO.Path.GetFileName(target), PatternFor(projectPath))?.Utc ?? now, new FileInfo(target).Length);
    }

    private sealed record Stamped(DateTime Utc, int Suffix);

    private static Stamped? Parse(string fileName, Regex pattern)
    {
        var m = pattern.Match(fileName);
        if (!m.Success) return null;
        if (!DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)) return null;
        return new Stamped(utc, m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0);
    }

    private static List<(BackupEntry Entry, Stamped Key)> Scan(string projectPath)
    {
        var list = new List<(BackupEntry, Stamped)>();
        var folder = FolderFor(projectPath);
        if (!Directory.Exists(folder)) return list;
        var pattern = PatternFor(projectPath);
        foreach (var f in Directory.EnumerateFiles(folder, "*.vcad"))
        {
            if (Parse(System.IO.Path.GetFileName(f), pattern) is not { } key) continue;
            try { list.Add((new BackupEntry(f, key.Utc, new FileInfo(f).Length), key)); }
            catch (IOException) { }
        }
        return list.OrderByDescending(x => x.Item2.Utc).ThenByDescending(x => x.Item2.Suffix).ToList();
    }

    private static void Rotate(string projectPath, int keep)
    {
        foreach (var (entry, _) in Scan(projectPath).Skip(keep))
            SqliteFile.TryDelete(entry.Path);
    }

    /// <summary>Sauvegardes de ce projet, la plus récente d'abord ; fichiers hors motif et temporaires ignorés.</summary>
    public IReadOnlyList<BackupEntry> List(string projectPath) => Scan(projectPath).Select(x => x.Entry).ToList();

    /// <summary>Ouvre une sauvegarde (contrôle d'intégrité, migrations, chargement validé) ; fichier endommagé : <see cref="ProjectCorruptedException"/>.</summary>
    public ProjectFile Open(BackupEntry entry) => ProjectStore.OpenProject(entry.Path);
}
