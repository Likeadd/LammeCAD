using System.Text;

namespace LammeCAD.Infrastructure.Diagnostics;

/// <summary>
/// Journal d'événements persistant (<c>events.log</c>, UTF-8, une ligne horodatée ISO 8601 par message) : ce que le panneau Journal affiche,
/// conservé d'une session à l'autre pour le support. Au-delà de <see cref="MaxBytes"/>, le fichier devient <c>events.1.log</c> (une seule
/// génération gardée). Jamais bloquant : une erreur d'écriture désactive le journal pour la session, sans exception.
/// Partage en lecture et écriture : le fichier peut être ouvert pendant que l'application écrit, et deux instances y ajoutent leurs lignes.
/// </summary>
public sealed class EventLogFile : IDisposable
{
    public const string FileName = "events.log", OldFileName = "events.1.log";
    public const long MaxBytes = 2 * 1024 * 1024;
    /// <summary>Longueur maximale d'une ligne écrite (le reste est tronqué et marqué « … »).</summary>
    public const int MaxLine = 4000;

    private readonly object _gate = new();
    private StreamWriter? _writer;
    private bool _failed;

    public EventLogFile(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, FileName);
    /// <summary>Faux après une erreur d'écriture (disque plein, droits) : les messages suivants ne sont plus écrits.</summary>
    public bool Enabled => !_failed;

    public void Append(DateTime at, string message)
    {
        if (message == null) return;
        var text = message.ReplaceLineEndings(" ");
        if (text.Length > MaxLine) text = text[..MaxLine] + "…";
        lock (_gate)
        {
            if (_failed) return;
            try
            {
                _writer ??= Open();
                _writer.BaseStream.Seek(0, SeekOrigin.End);   // une autre instance a pu écrire depuis : toujours ajouter en fin de fichier
                _writer.Write(at.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
                _writer.Write("  ");
                _writer.WriteLine(text);
                _writer.Flush();
                if (_writer.BaseStream.Length > MaxBytes) Rotate();
            }
            catch (Exception ex) when (Unavailable(ex))
            {
                _failed = true;
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    /// <summary>Chemin du journal, créé vide s'il n'existe pas encore (pour l'ouvrir) ; nul si le dossier n'est pas accessible.</summary>
    public string? Ensure()
    {
        lock (_gate)
        {
            try
            {
                _writer ??= Open();
                return FilePath;
            }
            catch (Exception ex) when (Unavailable(ex)) { return null; }
        }
    }

    /// <summary>Dossier ou fichier inutilisable (droits, chemin invalide, disque) : le journal se tait, l'application continue.</summary>
    private static bool Unavailable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException or ArgumentException;

    private StreamWriter Open()
    {
        System.IO.Directory.CreateDirectory(Directory);
        var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        return new StreamWriter(fs, new UTF8Encoding(false));
    }

    private void Rotate()
    {
        _writer!.Dispose();
        _writer = null;
        // fichier verrouillé (antivirus, autre instance) : on garde le fichier courant, la rotation sera retentée à la ligne suivante
        try { File.Move(FilePath, Path.Combine(Directory, OldFileName), overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
