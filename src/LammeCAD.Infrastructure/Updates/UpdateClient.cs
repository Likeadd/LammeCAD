using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace LammeCAD.Infrastructure.Updates;

/// <summary>Échec d'une recherche ou d'un téléchargement de mise à jour ; <see cref="Reason"/> est une clé de message.</summary>
public sealed class UpdateException(string reason, string? detail = null) : Exception(detail ?? reason)
{
    /// <summary>notfound, network, invalid, toolarge, integrity.</summary>
    public string Reason { get; } = reason;
}

/// <summary>Interroge les releases GitHub du dépôt de l'application et télécharge un fichier en vérifiant taille et SHA-256.</summary>
public sealed class UpdateClient(string owner, string repo, HttpMessageHandler? handler = null)
{
    public const string DefaultOwner = "Likeadd";
    public const string DefaultRepo = "LammeCAD";
    public const long MaxAssetBytes = 1L << 30;      // 1 Gio
    public const int MaxApiBytes = 2 * 1024 * 1024;

    private readonly HttpClient _http = CreateClient(handler);

    public string Owner { get; } = owner;
    public string Repo { get; } = repo;
    public Uri ReleasesPage => new($"https://github.com/{Owner}/{Repo}/releases");

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromMinutes(30);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LammeCAD-Updater", "1"));
        return http;
    }

    /// <summary>Dernière version publiée ; null si l'étiquette n'est pas un numéro de version stable.</summary>
    /// <exception cref="UpdateException">Dépôt ou release introuvable (notfound, cas d'un dépôt privé), réseau, réponse invalide.</exception>
    public async Task<UpdateRelease?> LatestAsync(CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new UpdateException("network", ex.Message); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new UpdateException("network", ex.Message); }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) throw new UpdateException("notfound");
            if (!response.IsSuccessStatusCode) throw new UpdateException("network", $"HTTP {(int)response.StatusCode}");
            var bytes = await ReadBoundedAsync(response.Content, MaxApiBytes, ct).ConfigureAwait(false);
            try { return UpdateRelease.Parse(System.Text.Encoding.UTF8.GetString(bytes), Owner, Repo); }
            catch (System.Text.Json.JsonException ex) { throw new UpdateException("invalid", ex.Message); }
        }
    }

    /// <summary>Télécharge <paramref name="asset"/> dans <paramref name="directory"/> ; le fichier est supprimé si sa taille ou son SHA-256 diffère de l'annonce.</summary>
    public async Task<string> DownloadAsync(UpdateAsset asset, string directory, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.GetFileName(asset.Name));
        HttpResponseMessage response;
        try { response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new UpdateException("network", ex.Message); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new UpdateException("network", ex.Message); }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new UpdateException("network", $"HTTP {(int)response.StatusCode}");
            if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps) throw new UpdateException("invalid", final.ToString());
            using var sha = SHA256.Create();
            long total = 0;
            try
            {
                await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > asset.Size) throw new UpdateException("integrity", "taille");
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        progress?.Report((double)total / asset.Size);
                    }
                }
                sha.TransformFinalBlock([], 0, 0);
                if (total != asset.Size) throw new UpdateException("integrity", "taille");
                if (!string.Equals(Convert.ToHexString(sha.Hash!), asset.Sha256, StringComparison.OrdinalIgnoreCase)) throw new UpdateException("integrity", "sha256");
                return path;
            }
            catch
            {
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int max, CancellationToken ct)
    {
        await using var s = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await s.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > max) throw new UpdateException("toolarge");
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }
}
