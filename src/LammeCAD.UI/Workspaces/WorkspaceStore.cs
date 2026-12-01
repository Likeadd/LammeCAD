using System.Text;
using System.Xml;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Infrastructure.Settings;

namespace LammeCAD.UI.Workspaces;

/// <summary>
/// Espaces de travail nommés : dispositions AvalonDock sérialisées (<c>&lt;nom&gt;.layout.xml</c>) dans <c>%APPDATA%\LammeCAD\workspaces</c>.
/// Les fichiers sont une entrée non fiable : taille bornée avant lecture, DTD interdite, résolveur nul, racine attendue.
/// Écriture atomique (temporaire unique dans le même dossier puis remplacement). Le dernier espace est dans <c>last.layout.xml</c>
/// (nom <c>last</c> réservé : jamais listé ni utilisable par l'utilisateur). Les identifiants des préréglages intégrés ne sont jamais enregistrés (spec 18 § 9).
/// </summary>
public sealed class WorkspaceStore
{
    public const int MaxNameLength = 64;
    public const long MaxBytes = 1024 * 1024;
    private const string Suffix = ".layout.xml";
    private const string LastName = "last";
    private const string RootElement = "LayoutRoot";
    private static readonly char[] ForbiddenChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "COM0", "LPT0", "CONIN$", "CONOUT$", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly string _dir;

    /// <param name="directory">Dossier des espaces (nul : <c>%APPDATA%\LammeCAD\workspaces</c>).</param>
    public WorkspaceStore(string? directory = null) => _dir = directory ?? Path.Combine(AppSettings.DefaultDirectory, "workspaces");

    /// <summary>Motif de refus d'un nom, ou nul s'il est valide (1-64 caractères, sans <c>&lt;&gt;:"/\|?*</c>, sans contrôle, ni nom réservé de Windows).</summary>
    public static string? CheckName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Text.Get("p14.ws.name.empty");
        if (name.Length > MaxNameLength) return Text.Format("p14.ws.name.long", MaxNameLength);
        if (name != name.Trim() || name.EndsWith('.')) return Text.Get("p14.ws.name.edge");
        if (name.Any(char.IsControl) || name.IndexOfAny(ForbiddenChars) >= 0) return Text.Get("p14.ws.name.chars");
        var stem = name.Split('.')[0].TrimEnd();
        if (Reserved.Contains(stem) || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && "¹²³".Contains(stem[3]))) return Text.Get("p14.ws.name.reserved");
        if (string.Equals(name, LastName, StringComparison.OrdinalIgnoreCase)) return Text.Get("p14.ws.name.reserved");
        return null;
    }

    private string PathOf(string name) => Path.Combine(_dir, name + Suffix);

    /// <summary>Noms des espaces enregistrés (tri ordinal insensible à la casse) ; temporaires, étrangers et nom réservé ignorés.</summary>
    public IReadOnlyList<string> List()
    {
        if (!Directory.Exists(_dir)) return Array.Empty<string>();
        var names = new List<string>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*" + Suffix))
            {
                var file = Path.GetFileName(f);
                var name = file[..^Suffix.Length];
                if (CheckName(name) == null) names.Add(name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>Enregistre un espace (atomique). Nom ou XML invalide : <see cref="ArgumentException"/>, rien n'est écrit.</summary>
    /// <param name="name">Nom de l'espace (voir <see cref="CheckName"/>).</param>
    /// <param name="layoutXml">Disposition sérialisée (voir <see cref="CheckXml"/>).</param>
    /// <param name="onTempWritten">Diagnostic/tests : appelé une fois le temporaire écrit, avant le remplacement.</param>
    public void Save(string name, string layoutXml, Action<string>? onTempWritten = null)
    {
        if (CheckName(name) is { } bad) throw new ArgumentException(bad, nameof(name));
        if (LayoutPresets.IsReservedName(name)) throw new ArgumentException(Text.Get("layouts.name.preset"), nameof(name));
        Write(PathOf(name), layoutXml, onTempWritten);
    }

    /// <summary>Lit un espace ; refus (absent, trop gros, XML invalide ou avec DTD) : message, jamais d'exception.</summary>
    public Result<string, string> Load(string name)
    {
        if (CheckName(name) is { } bad) return Result<string, string>.Fail(bad);
        return Read(PathOf(name));
    }

    public void Delete(string name)
    {
        if (CheckName(name) is { } bad) throw new ArgumentException(bad, nameof(name));
        try { File.Delete(PathOf(name)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new IOException(Text.Format("p14.ws.io", ex.Message), ex); }
    }

    /// <summary>Dernière disposition (enregistrée à la fermeture, restaurée au démarrage).</summary>
    public void SaveLast(string layoutXml) => Write(PathOf(LastName), layoutXml, null);

    public Result<string, string> LoadLast() => Read(PathOf(LastName));

    /// <summary>Validation commune : taille, XML bien formé sans DTD, racine <c>LayoutRoot</c>. Nul si valide.</summary>
    public static string? CheckXml(string xml)
    {
        if (Encoding.UTF8.GetByteCount(xml) > MaxBytes) return Text.Get("p14.ws.xml.big");
        try
        {
            using var sr = new StringReader(xml);
            return CheckReader(sr);
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException) { return Text.Format("p14.ws.xml.invalid", ex.Message); }
    }

    private static string? CheckReader(TextReader tr)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 1024, MaxCharactersInDocument = MaxBytes };
        using var xr = XmlReader.Create(tr, settings);
        bool root = false;
        int depth = 0;
        while (xr.Read())
        {
            if (xr.NodeType != XmlNodeType.Element) continue;
            if (!root) { if (xr.Name != RootElement) return Text.Get("p14.ws.xml.root"); root = true; }
            depth = Math.Max(depth, xr.Depth);
            if (depth > 64) return Text.Get("p14.ws.xml.deep");
        }
        return root ? null : Text.Get("p14.ws.xml.root");
    }

    private void Write(string path, string xml, Action<string>? onTempWritten)
    {
        if (CheckXml(xml) is { } bad) throw new ArgumentException(bad, nameof(xml));
        Directory.CreateDirectory(_dir);
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, xml, new UTF8Encoding(false));
            onTempWritten?.Invoke(tmp);
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static Result<string, string> Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return Result<string, string>.Fail(Text.Get("p14.ws.missing"));
            if (info.Length > MaxBytes) return Result<string, string>.Fail(Text.Get("p14.ws.xml.big"));
            var bytes = File.ReadAllBytes(path);
            if (bytes.LongLength > MaxBytes) return Result<string, string>.Fail(Text.Get("p14.ws.xml.big"));
            string xml;
            try { xml = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
            catch (ArgumentException) { return Result<string, string>.Fail(Text.Get("p14.ws.xml.encoding")); }
            if (xml.Length > 0 && xml[0] == '﻿') xml = xml[1..];
            return CheckXml(xml) is { } bad ? Result<string, string>.Fail(bad) : Result<string, string>.Ok(xml);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Result<string, string>.Fail(Text.Format("p14.ws.io", ex.Message));
        }
    }
}
