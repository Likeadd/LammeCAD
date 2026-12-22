using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace LammeCAD.Infrastructure.Cloud;

/// <summary>Échec d'un appel au serveur de comptes ; <see cref="Reason"/> : network, unauthorized, exists, notfound, invalid, toolarge, server.</summary>
public sealed class CloudException(string reason, string? detail = null) : Exception(detail ?? reason)
{
    public string Reason { get; } = reason;
}

/// <summary>Session ouverte sur le serveur de comptes (jeton porteur et adresse du compte).</summary>
public sealed record CloudSession(string Token, string Email);

/// <summary>Projet stocké sur le serveur de comptes (résumé, sans le contenu).</summary>
public sealed record CloudProjectInfo(string Id, string Name, string UpdatedAt);

/// <summary>
/// Client du serveur de développement des comptes et des projets partagés (<c>web/server/dev-server.mjs</c>).
/// Développement uniquement : HTTP en clair vers 127.0.0.1 par défaut, jeton porteur dans l'en-tête Authorization.
/// </summary>
public sealed class CloudClient(string baseUrl, HttpMessageHandler? handler = null)
{
    public const string DefaultUrl = "http://127.0.0.1:8787";
    public const int MaxResponseBytes = 8 * 1024 * 1024;
    public const int MaxDataBytes = 3 * 1024 * 1024;

    private readonly HttpClient _http = CreateClient(handler);
    private readonly string _root = NormalizeRoot(baseUrl);

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LammeCAD-Cloud", "1"));
        return http;
    }

    private static string NormalizeRoot(string url)
    {
        var text = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim();
        if (!IsAllowedServer(text)) throw new ArgumentException("Adresse du serveur invalide (https:// attendu ; http:// accepté seulement sur ce poste).");
        return new Uri(text, UriKind.Absolute).ToString().TrimEnd('/');
    }

    /// <summary>HTTPS partout ; HTTP en clair seulement vers ce poste (le mot de passe et le jeton ne circulent jamais en clair sur le réseau).</summary>
    public static bool IsAllowedServer(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

    /// <summary>Ouvre une session : <c>register</c> crée le compte, sinon connexion.</summary>
    public Task<CloudSession> RegisterAsync(string email, string password, CancellationToken ct = default) =>
        AuthenticateAsync("/api/auth/register", email, password, ct);

    public Task<CloudSession> LoginAsync(string email, string password, CancellationToken ct = default) =>
        AuthenticateAsync("/api/auth/login", email, password, ct);

    private async Task<CloudSession> AuthenticateAsync(string path, string email, string password, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string> { ["email"] = email.Trim(), ["password"] = password });
        var json = await SendAsync(HttpMethod.Post, path, null, body, ct).ConfigureAwait(false);
        return ParseSession(json);
    }

    /// <summary>Ferme la session côté serveur (le jeton devient inutilisable).</summary>
    public async Task LogoutAsync(string token, CancellationToken ct = default)
    {
        RequireToken(token);
        await SendAsync(HttpMethod.Post, "/api/auth/logout", token, null, ct).ConfigureAwait(false);
    }

    /// <summary>Projets du compte, du plus récemment modifié au plus ancien.</summary>
    public async Task<IReadOnlyList<CloudProjectInfo>> ListProjectsAsync(string token, CancellationToken ct = default)
    {
        RequireToken(token);
        var json = await SendAsync(HttpMethod.Get, "/api/projects", token, null, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("projects", out var arr) || arr.ValueKind != JsonValueKind.Array) return Array.Empty<CloudProjectInfo>();
            var list = new List<CloudProjectInfo>();
            foreach (var el in arr.EnumerateArray())
            {
                var info = ReadInfo(el);
                if (info != null) list.Add(info);
            }
            return list;
        }
        catch (JsonException) { throw new CloudException("invalid"); }
    }

    /// <summary>Contenu d'un projet (JSON du projet web : <c>{ name, entities }</c>).</summary>
    public async Task<string> GetProjectAsync(string token, string id, CancellationToken ct = default)
    {
        RequireToken(token);
        RequireId(id);
        var json = await SendAsync(HttpMethod.Get, "/api/projects/" + id, token, null, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                throw new CloudException("invalid");
            return data.GetRawText();
        }
        catch (JsonException) { throw new CloudException("invalid"); }
    }

    /// <summary>Crée un projet (<paramref name="id"/> nul) ou remplace un projet existant.</summary>
    public async Task<CloudProjectInfo> SaveProjectAsync(string token, string? id, string name, string dataJson, CancellationToken ct = default)
    {
        RequireToken(token);
        if (id != null) RequireId(id);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200) throw new ArgumentException("Nom de projet invalide.", nameof(name));
        if (string.IsNullOrWhiteSpace(dataJson) || !dataJson.TrimStart().StartsWith('{')) throw new ArgumentException("Contenu de projet invalide.", nameof(dataJson));
        if (Encoding.UTF8.GetByteCount(dataJson) > MaxDataBytes) throw new CloudException("toolarge");
        var body = "{\"name\":" + JsonSerializer.Serialize(name.Trim()) + ",\"data\":" + dataJson + "}";
        var json = id == null
            ? await SendAsync(HttpMethod.Post, "/api/projects", token, body, ct).ConfigureAwait(false)
            : await SendAsync(HttpMethod.Put, "/api/projects/" + id, token, body, ct).ConfigureAwait(false);
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ReadInfo(doc.RootElement) ?? throw new CloudException("invalid");
        }
        catch (JsonException) { throw new CloudException("invalid"); }
    }

    /// <summary>Supprime un projet du compte.</summary>
    public async Task DeleteProjectAsync(string token, string id, CancellationToken ct = default)
    {
        RequireToken(token);
        RequireId(id);
        await SendAsync(HttpMethod.Delete, "/api/projects/" + id, token, null, ct).ConfigureAwait(false);
    }

    // ---------- transport ----------

    private async Task<string> SendAsync(HttpMethod method, string path, string? token, string? jsonBody, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, _root + path);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (jsonBody != null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (HttpRequestException ex) { throw new CloudException("network", ex.Message); }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new CloudException("network", ex.Message); }
        using (response)
        {
            var bytes = await ReadBoundedAsync(response.Content, MaxResponseBytes, ct).ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(bytes);
            if (response.IsSuccessStatusCode) return text;
            var code = ErrorCode(text);
            var reason = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "unauthorized",
                HttpStatusCode.Conflict => "exists",
                HttpStatusCode.NotFound => code == "not_found" ? "notfound" : "notfound",
                HttpStatusCode.RequestEntityTooLarge => "toolarge",
                HttpStatusCode.BadRequest => "invalid",
                _ => "server"
            };
            throw new CloudException(reason, string.IsNullOrEmpty(code) ? $"HTTP {(int)response.StatusCode}" : code);
        }
    }

    private static string? ErrorCode(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static CloudSession ParseSession(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new CloudException("invalid");
            var token = root.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            var email = root.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(email)) throw new CloudException("invalid");
            return new CloudSession(token, email);
        }
        catch (JsonException) { throw new CloudException("invalid"); }
    }

    private static CloudProjectInfo? ReadInfo(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        string? S(string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var id = S("id");
        var name = S("name");
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) return null;
        return new CloudProjectInfo(id, name, S("updatedAt") ?? "");
    }

    private static void RequireToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new CloudException("unauthorized");
    }

    private static void RequireId(string id)
    {
        if (!Guid.TryParse(id, out _)) throw new ArgumentException("Identifiant de projet invalide.", nameof(id));
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int max, CancellationToken ct)
    {
        await using var s = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await s.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > max) throw new CloudException("toolarge");
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }
}
