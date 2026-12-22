using System.Net;
using System.Text;
using FluentAssertions;
using LammeCAD.Infrastructure.Cloud;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Client du serveur de développement des comptes : requêtes envoyées, réponses, erreurs réseau et bornes.</summary>
public class CloudClientTests
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public List<(string Method, string Url, string? Auth, string? Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return reply(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static CloudClient Client(Stub stub) => new("http://127.0.0.1:8787/", stub);

    [Fact]
    public async Task Login_returns_the_session_and_posts_email_and_password()
    {
        var stub = new Stub(_ => Json(HttpStatusCode.OK, "{\"token\":\"tok\",\"email\":\"dev@example.com\"}"));
        var session = await Client(stub).LoginAsync("dev@example.com", "motdepasse1");

        session.Token.Should().Be("tok");
        session.Email.Should().Be("dev@example.com");
        var req = stub.Requests.Single();
        req.Method.Should().Be("POST");
        req.Url.Should().Be("http://127.0.0.1:8787/api/auth/login");
        req.Body.Should().Contain("dev@example.com").And.Contain("motdepasse1");
    }

    [Fact]
    public async Task Register_maps_an_existing_account_to_exists()
    {
        var stub = new Stub(_ => Json(HttpStatusCode.Conflict, "{\"error\":\"email_taken\"}"));
        Func<Task> act = async () => await Client(stub).RegisterAsync("dev@example.com", "motdepasse1");

        var ex = await act.Should().ThrowAsync<CloudException>();
        ex.Which.Reason.Should().Be("exists");
        ex.Which.Message.Should().Be("email_taken");
    }

    [Fact]
    public async Task Unauthorized_and_bad_credentials_are_distinct()
    {
        var bad = new Stub(_ => Json(HttpStatusCode.Unauthorized, "{\"error\":\"bad_credentials\"}"));
        Func<Task> login = async () => await Client(bad).LoginAsync("a@b.fr", "mauvais123");
        var ex1 = await login.Should().ThrowAsync<CloudException>();
        ex1.Which.Reason.Should().Be("unauthorized");
        ex1.Which.Message.Should().Be("bad_credentials");

        var expired = new Stub(_ => Json(HttpStatusCode.Unauthorized, "{\"error\":\"unauthorized\"}"));
        Func<Task> list = async () => await Client(expired).ListProjectsAsync("tok");
        var ex2 = await list.Should().ThrowAsync<CloudException>();
        ex2.Which.Reason.Should().Be("unauthorized");
        ex2.Which.Message.Should().Be("unauthorized");
    }

    [Fact]
    public async Task List_get_save_and_delete_use_the_bearer_token_and_expected_routes()
    {
        var id = Guid.NewGuid().ToString();
        var stub = new Stub(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            var method = req.Method.Method;
            if (method == "GET" && path == "/api/projects") return Json(HttpStatusCode.OK, "{\"projects\":[{\"id\":\"" + id + "\",\"name\":\"Atelier\",\"updatedAt\":\"2026-12-19T10:00:00.000Z\"}]}");
            if (method == "GET" && path == "/api/projects/" + id) return Json(HttpStatusCode.OK, "{\"id\":\"" + id + "\",\"name\":\"Atelier\",\"updatedAt\":\"2026-12-19T10:00:00.000Z\",\"data\":{\"name\":\"Atelier\",\"entities\":[]}}");
            if (method == "POST" && path == "/api/projects") return Json(HttpStatusCode.Created, "{\"id\":\"" + id + "\",\"name\":\"Atelier\",\"updatedAt\":\"2026-12-19T10:00:00.000Z\"}");
            if (method == "PUT" && path == "/api/projects/" + id) return Json(HttpStatusCode.OK, "{\"id\":\"" + id + "\",\"name\":\"Atelier 2\",\"updatedAt\":\"2026-12-19T11:00:00.000Z\"}");
            if (method == "DELETE" && path == "/api/projects/" + id) return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "POST" && path == "/api/auth/logout") return new HttpResponseMessage(HttpStatusCode.NoContent);
            return Json(HttpStatusCode.NotFound, "{\"error\":\"not_found\"}");
        });
        var client = Client(stub);
        const string data = "{\"name\":\"Atelier\",\"entities\":[{\"kind\":\"symbol\",\"symbolKey\":\"k\",\"x\":1,\"y\":2}]}";

        var list = await client.ListProjectsAsync("tok");
        list.Should().ContainSingle().Which.Should().Be(new CloudProjectInfo(id, "Atelier", "2026-12-19T10:00:00.000Z"));

        var raw = await client.GetProjectAsync("tok", id);
        System.Text.Json.JsonDocument.Parse(raw).RootElement.GetProperty("entities").GetArrayLength().Should().Be(0);

        var created = await client.SaveProjectAsync("tok", null, "Atelier", data);
        created.Id.Should().Be(id);

        var updated = await client.SaveProjectAsync("tok", id, "Atelier 2", data);
        updated.Name.Should().Be("Atelier 2");

        await client.DeleteProjectAsync("tok", id);
        await client.LogoutAsync("tok");

        stub.Requests.Should().OnlyContain(r => r.Auth == "Bearer tok", "le jeton voyage dans Authorization");
        stub.Requests.Select(r => r.Method + " " + new Uri(r.Url).AbsolutePath).Should().Equal(
            "GET /api/projects", "GET /api/projects/" + id, "POST /api/projects", "PUT /api/projects/" + id,
            "DELETE /api/projects/" + id, "POST /api/auth/logout");
        stub.Requests[2].Body.Should().StartWith("{\"name\":\"Atelier\",\"data\":{").And.Contain("\"entities\":[{\"kind\":\"symbol\"");
        stub.Requests[3].Body.Should().StartWith("{\"name\":\"Atelier 2\",\"data\":{").And.Contain("\"entities\":[{\"kind\":\"symbol\"");
    }

    [Fact]
    public async Task Network_failure_is_reported_as_network()
    {
        var stub = new Stub(_ => throw new HttpRequestException("refusé"));
        Func<Task> act = async () => await Client(stub).ListProjectsAsync("tok");

        var ex = await act.Should().ThrowAsync<CloudException>();
        ex.Which.Reason.Should().Be("network");
    }

    [Fact]
    public async Task Invalid_data_or_oversized_response_is_refused()
    {
        var noData = new Stub(_ => Json(HttpStatusCode.OK, "{\"id\":\"x\",\"name\":\"x\"}"));
        Func<Task> read = async () => await Client(noData).GetProjectAsync("tok", Guid.NewGuid().ToString());
        (await read.Should().ThrowAsync<CloudException>()).Which.Reason.Should().Be("invalid");

        var tooBig = new Stub(_ => Json(HttpStatusCode.OK, "{\"token\":\"" + new string('a', CloudClient.MaxResponseBytes) + "\",\"email\":\"a@b.fr\"}"));
        Func<Task> login = async () => await Client(tooBig).LoginAsync("a@b.fr", "motdepasse1");
        (await login.Should().ThrowAsync<CloudException>()).Which.Reason.Should().Be("toolarge");
    }

    [Fact]
    public async Task Invalid_arguments_are_refused_before_any_request()
    {
        var stub = new Stub(_ => Json(HttpStatusCode.OK, "{}"));
        var client = Client(stub);

        Action badUrl = () => new CloudClient("ftp://exemple");
        badUrl.Should().Throw<ArgumentException>();

        Func<Task> badId = async () => await client.SaveProjectAsync("tok", "pas-un-guid", "Nom", "{\"entities\":[]}");
        (await badId.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().NotBeNullOrEmpty();

        Func<Task> badData = async () => await client.SaveProjectAsync("tok", null, "Nom", "pas du json");
        (await badData.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().NotBeNullOrEmpty();

        Func<Task> noToken = async () => await client.DeleteProjectAsync("", Guid.NewGuid().ToString());
        (await noToken.Should().ThrowAsync<CloudException>()).Which.Reason.Should().Be("unauthorized");

        stub.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://comptes.example.com", true)]
    [InlineData("http://127.0.0.1:8787", true)]
    [InlineData("http://localhost:8787", true)]
    [InlineData("http://comptes.example.com", false)]
    [InlineData("http://192.168.1.10:8787", false)]
    [InlineData("ftp://127.0.0.1", false)]
    public void Clear_text_http_is_refused_outside_this_computer(string url, bool allowed)
    {
        CloudClient.IsAllowedServer(url).Should().Be(allowed);
        var create = () => new CloudClient(url);
        if (allowed) create.Should().NotThrow(); else create.Should().Throw<ArgumentException>();
    }
}
