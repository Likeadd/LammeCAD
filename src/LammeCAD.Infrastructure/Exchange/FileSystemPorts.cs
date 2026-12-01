using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Import;

namespace LammeCAD.Infrastructure.Exchange;

/// <summary>Lecture tabulaire (port Application) par <see cref="TabularReader"/>.</summary>
public sealed class TabularFileReader : ITabularFileReader
{
    public TabularTable Read(string path, TabularReadOptions? options = null) => TabularReader.ReadTable(path, options);
    public IReadOnlyList<string> Sheets(string path) => TabularReader.Sheets(path);
}

/// <summary>Écriture atomique : fichier temporaire voisin puis remplacement ; jamais de fichier partiel, jamais de remplacement sans <c>overwrite</c>.</summary>
public sealed class AtomicFileWriter : IAtomicFileWriter
{
    public bool Exists(string path) => File.Exists(path);

    public void Write(string path, Action<Stream> write, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(write);
        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(full);
        if (name.Length == 0 || name.Contains(':')) throw new IOException($"nom de fichier de sortie refusé : {name}");
        if (!overwrite && File.Exists(full)) throw new IOException($"le fichier existe déjà : {name}");
        var tmp = Path.Combine(Path.GetDirectoryName(full)!, name + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(fs);
                fs.Flush(flushToDisk: true);   // contenu durable avant le renommage
            }
            if (overwrite) File.Move(tmp, full, overwrite: true);
            else File.Move(tmp, full);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
