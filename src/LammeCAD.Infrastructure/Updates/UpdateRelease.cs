using System.Text.Json;

namespace LammeCAD.Infrastructure.Updates;

/// <summary>Fichier d'une version publiée : nom, adresse de téléchargement, taille et empreinte SHA-256 annoncées par GitHub.</summary>
public sealed record UpdateAsset(string Name, Uri Url, long Size, string Sha256);

/// <summary>Version publiée sur GitHub (dernière release non brouillon, non préversion).</summary>
public sealed record UpdateRelease(Version Version, string Tag, string Notes, Uri Page, UpdateAsset? Portable, UpdateAsset? Installer)
{
    public const string PortableSuffix = "-win-x64-portable.zip";
    public const string InstallerSuffix = "-setup.exe";

    /// <summary>
    /// Lit la réponse de l'API GitHub « releases/latest ». Entrée non fiable : seules les adresses de téléchargement
    /// https://github.com/{owner}/{repo}/releases/download/… sont retenues, et un fichier sans empreinte SHA-256 est ignoré.
    /// </summary>
    /// <returns>Null pour un brouillon, une préversion ou une étiquette qui n'est pas un numéro de version.</returns>
    public static UpdateRelease? Parse(string json, string owner, string repo)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;
        if (Bool(r, "draft") || Bool(r, "prerelease")) return null;
        var tag = Str(r, "tag_name");
        if (tag is null || ParseVersion(tag) is not { } version) return null;
        var notes = Str(r, "body") ?? "";
        if (notes.Length > 4000) notes = notes[..4000] + "…";
        var page = Uri.TryCreate(Str(r, "html_url"), UriKind.Absolute, out var p) && p.Scheme == Uri.UriSchemeHttps && p.Host == "github.com"
            ? p : new Uri($"https://github.com/{owner}/{repo}/releases");
        UpdateAsset? portable = null, installer = null;
        if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            foreach (var a in assets.EnumerateArray())
            {
                if (Asset(a, owner, repo) is not { } asset) continue;
                if (asset.Name.EndsWith(PortableSuffix, StringComparison.OrdinalIgnoreCase)) portable ??= asset;
                else if (asset.Name.EndsWith(InstallerSuffix, StringComparison.OrdinalIgnoreCase)) installer ??= asset;
            }
        return new UpdateRelease(version, tag, notes, page, portable, installer);
    }

    private static UpdateAsset? Asset(JsonElement a, string owner, string repo)
    {
        if (a.ValueKind != JsonValueKind.Object) return null;
        var name = Str(a, "name");
        var url = Str(a, "browser_download_url");
        var digest = Str(a, "digest");
        if (name is null || url is null || digest is null) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host != "github.com"
            || !u.AbsolutePath.StartsWith($"/{owner}/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
        if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
        var hash = digest[7..].ToLowerInvariant();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return null;
        var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
        if (size <= 0 || size > UpdateClient.MaxAssetBytes) return null;
        return new UpdateAsset(name, u, size, hash);
    }

    /// <summary>Numéro de version d'une étiquette « v1.2.3 » ou « 1.2 » ; null si un suffixe (préversion) ou un autre texte est présent.</summary>
    public static Version? ParseVersion(string tag)
    {
        var t = tag.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        return Version.TryParse(t, out var v) && t.All(c => char.IsAsciiDigit(c) || c == '.') ? Normalize(v) : null;
    }

    /// <summary>Version à 4 composants (les composants absents valent 0), pour que 1.2 et 1.2.0 soient égales.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    public static bool IsNewer(Version candidate, Version current) => Normalize(candidate) > Normalize(current);

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
