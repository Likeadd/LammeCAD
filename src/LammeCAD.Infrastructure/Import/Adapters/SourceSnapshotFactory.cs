using System.Security.Cryptography;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain;

namespace LammeCAD.Infrastructure.Import.Adapters;

/// <summary>
/// Copie privée d'une source (spec 18 § 8) : un seul flux <c>Open/Read/FileShare.Read</c>, SHA-256 pendant la copie, taille contrôlée avant et pendant ;
/// point d'analyse (lien), flux alternatif et chemin de périphérique refusés avant toute ouverture. La source n'est jamais écrite.
/// La copie reste ouverte en lecture partagée seule (ni écriture, ni suppression, ni renommage par un tiers) pendant toute la vie de l'instantané,
/// et son contenu est re-haché une fois ce verrou pris : l'aperçu porte exactement sur le contenu haché.
/// </summary>
public sealed class SourceSnapshotFactory : ISourceSnapshotFactory
{
    private readonly string _root;

    /// <param name="root">Dossier des copies (nul : dossier temporaire de l'utilisateur).</param>
    public SourceSnapshotFactory(string? root = null) => _root = root ?? Path.GetTempPath();

    public Result<SourceSnapshot, string> Take(string path, long maxBytes, CancellationToken cancel)
    {
        string? dir = null;
        FileStream? guard = null;
        try
        {
            if (Check(path, out var full) is { } refused) return Fail(refused);
            cancel.ThrowIfCancellationRequested();
            dir = Path.Combine(_root, "lammecad-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var name = Path.GetFileName(full);
            var ext = Path.GetExtension(name);
            var stem = Path.GetFileNameWithoutExtension(name);
            var copy = Path.Combine(dir, (stem.Length > 80 ? stem[..80] : stem) + ext);   // chemin court : SQLite et tableur refusent les chemins longs
            long total;
            string sha;
            using (var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var dst = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                long length = src.Length;
                if (length > maxBytes) return Fail(TooBig(maxBytes));
                (total, sha) = Hash(src, dst, maxBytes, cancel);
                if (total > maxBytes) return Fail(TooBig(maxBytes));
                if (total != length) return Fail("fichier modifié pendant la lecture : refusé");
            }
            guard = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read);
            var (again, check) = Hash(guard, null, total, cancel);
            if (again != total || check != sha) return Fail("copie privée modifiée avant l'aperçu : refusé");
            var (owned, held) = (dir, guard);
            (dir, guard) = (null, null);
            return Result<SourceSnapshot, string>.Ok(new SourceSnapshot(full, copy, name, total, sha, () => { held.Dispose(); Delete(owned); }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Fail("lecture impossible : " + ex.Message);
        }
        finally
        {
            guard?.Dispose();
            if (dir != null) Delete(dir);
        }

        static Result<SourceSnapshot, string> Fail(string m) => Result<SourceSnapshot, string>.Fail(m);
    }

    public bool IsUnchanged(SourceSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        try
        {
            if (Check(s.OriginalPath, out var full) != null) return false;
            using var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (src.Length != s.Length) return false;
            var (total, sha) = Hash(src, null, s.Length, CancellationToken.None);
            return total == s.Length && sha == s.Sha256;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Motif de refus d'un chemin (métadonnées seulement, aucun flux ouvert).</summary>
    private static string? Check(string path, out string full)
    {
        if (path.StartsWith(@"\??\", StringComparison.Ordinal)) { full = path; return "chemin de périphérique refusé"; }
        full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        if (full.StartsWith(@"\\.\", StringComparison.Ordinal) || full.StartsWith(@"\\?\", StringComparison.Ordinal)) return "chemin de périphérique refusé";
        if (full.AsSpan(root.Length).Contains(':')) return "flux de données alternatif refusé";
        var attributes = File.GetAttributes(full);
        if ((attributes & FileAttributes.Directory) != 0) return "un dossier n'est pas un fichier à importer";
        if ((attributes & FileAttributes.ReparsePoint) != 0) return "lien ou point d'analyse refusé";
        // base SQLite en cours d'écriture : sa copie seule serait incohérente
        if (Path.GetExtension(full) is var ext && (ext.Equals(".vcad", StringComparison.OrdinalIgnoreCase) || ext.Equals(SeeExpertProjectAdapter.Extension, StringComparison.OrdinalIgnoreCase)))
            foreach (var side in new[] { full + "-journal", full + "-wal" })
                if (new FileInfo(side) is { Exists: true, Length: > 0 }) return "projet en cours d'écriture : fermez-le avant de l'importer";
        return null;
    }

    internal static (long Total, string Sha) Hash(FileStream src, FileStream? dst, long max, CancellationToken cancel)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        long total = 0;
        int n;
        while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            total += n;
            if (total > max) break;
            sha.AppendData(buffer, 0, n);
            dst?.Write(buffer, 0, n);
        }
        return (total, Convert.ToHexString(sha.GetHashAndReset()));
    }

    private static string TooBig(long max) => $"fichier de plus de {max / (1024 * 1024)} Mio : refusé";

    private static void Delete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // dossier temporaire : nettoyé plus tard par le système
    }
}
