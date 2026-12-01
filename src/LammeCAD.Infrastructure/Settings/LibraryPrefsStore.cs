using System.Text.Json;
using LammeCAD.Application.Exchange;
using LammeCAD.Infrastructure.Exchange;

namespace LammeCAD.Infrastructure.Settings;

/// <summary>Favoris et derniers symboles insérés (clés de symbole, le plus récent en tête). Préférences d'interface : jamais dans le document.</summary>
public sealed record LibraryPrefs(IReadOnlyList<string> Favorites, IReadOnlyList<string> Recent)
{
    public static LibraryPrefs Empty { get; } = new(Array.Empty<string>(), Array.Empty<string>());
}

/// <summary>
/// <c>%APPDATA%\LammeCAD\library-prefs.json</c> (spec 18 § 6) : 256 Kio au plus, écriture atomique ; fichier absent, trop gros ou illisible = vide.
/// Les clés inconnues du catalogue sont conservées (l'appelant les masque).
/// </summary>
public sealed class LibraryPrefsStore
{
    public const string FileName = "library-prefs.json";
    public const int MaxBytes = 256 * 1024;
    public const int MaxRecent = 30;
    public const int MaxFavorites = 2000;
    public const int MaxKeyLength = 200;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private readonly IAtomicFileWriter _writer;
    private readonly string _path;

    public LibraryPrefsStore(string? directory = null, IAtomicFileWriter? writer = null)
    {
        _path = Path.Combine(directory ?? AppSettings.DefaultDirectory, FileName);
        _writer = writer ?? new AtomicFileWriter();
    }

    private sealed class Dto
    {
        public List<string?>? Favorites { get; set; }
        public List<string?>? Recent { get; set; }
    }

    public LibraryPrefs Load()
    {
        try
        {
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            // lecture bornée : jamais plus que la limite, même si le fichier grandit pendant la lecture
            var buffer = new byte[MaxBytes + 1];
            int read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (read > MaxBytes) return LibraryPrefs.Empty;
            var dto = JsonSerializer.Deserialize<Dto>(buffer.AsSpan(0, read), Json);
            return dto == null ? LibraryPrefs.Empty : new LibraryPrefs(Clean(dto.Favorites, MaxFavorites), Clean(dto.Recent, MaxRecent));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return LibraryPrefs.Empty;
        }
    }

    /// <summary>Écrit atomiquement ; les entrées excédentaires (derniers favoris) sont abandonnées pour tenir dans <see cref="MaxBytes"/>.</summary>
    public void Save(LibraryPrefs prefs)
    {
        var dto = new Dto { Favorites = Clean(prefs.Favorites, MaxFavorites).ToList<string?>(), Recent = Clean(prefs.Recent, MaxRecent).ToList<string?>() };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(dto, Json);
        while (bytes.Length > MaxBytes && dto.Favorites.Count > 0)
        {
            dto.Favorites.RemoveRange(dto.Favorites.Count / 2, dto.Favorites.Count - (dto.Favorites.Count / 2));
            bytes = JsonSerializer.SerializeToUtf8Bytes(dto, Json);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _writer.Write(_path, s => s.Write(bytes, 0, bytes.Length), overwrite: true);
    }

    private static IReadOnlyList<string> Clean(IEnumerable<string?>? keys, int max) =>
        (keys ?? Array.Empty<string?>())
            .Where(k => !string.IsNullOrWhiteSpace(k) && k!.Length <= MaxKeyLength)
            .Select(k => k!)
            .Distinct(StringComparer.Ordinal)
            .Take(max)
            .ToList();
}
