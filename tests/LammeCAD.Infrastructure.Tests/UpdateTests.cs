using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LammeCAD.Infrastructure.Updates;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Mise à jour depuis les releases GitHub : lecture de la réponse, comparaison de versions, téléchargement vérifié, préparation.</summary>
public class UpdateTests : IDisposable
{
    private const string Owner = "Likeadd", Repo = "LammeCAD";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-update-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }

    internal static string Sha(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    internal static string ReleaseJson(string tag, IEnumerable<(string Name, byte[] Data)> assets, bool prerelease = false, string? urlPrefix = null) =>
        JsonSerializer.Serialize(new
        {
            tag_name = tag,
            draft = false,
            prerelease,
            body = "Nouveautés",
            html_url = $"https://github.com/{Owner}/{Repo}/releases/tag/{tag}",
            assets = assets.Select(a => new
            {
                name = a.Name,
                size = a.Data.Length,
                digest = "sha256:" + Sha(a.Data),
                browser_download_url = (urlPrefix ?? $"https://github.com/{Owner}/{Repo}/releases/download/{tag}/") + a.Name,
            }),
        });

    /// <summary>Serveur factice : répond par chemin d'URL.</summary>
    internal sealed class FakeHandler(Dictionary<string, (HttpStatusCode Status, byte[] Body)> routes) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            var (status, body) = routes.TryGetValue(request.RequestUri!.AbsoluteUri, out var r) ? r : (HttpStatusCode.NotFound, Array.Empty<byte>());
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body), RequestMessage = request });
        }
    }

    private const string Api = "https://api.github.com/repos/Likeadd/LammeCAD/releases/latest";

    [Theory]
    [InlineData("v0.2.0", "0.2.0.0")]
    [InlineData("1.2", "1.2.0.0")]
    [InlineData("V3.4.5.6", "3.4.5.6")]
    public void Version_tags_are_read_and_normalised(string tag, string expected) =>
        UpdateRelease.ParseVersion(tag).Should().Be(Version.Parse(expected));

    [Theory]
    [InlineData("v1.0.0-beta")]
    [InlineData("latest")]
    [InlineData("")]
    public void Tags_that_are_not_stable_versions_are_ignored(string tag) => UpdateRelease.ParseVersion(tag).Should().BeNull();

    [Fact]
    public void A_newer_version_is_detected_whatever_the_number_of_components()
    {
        UpdateRelease.IsNewer(new Version(0, 2), new Version(0, 1, 0)).Should().BeTrue();
        UpdateRelease.IsNewer(new Version(0, 1), new Version(0, 1, 0, 0)).Should().BeFalse();
        UpdateRelease.IsNewer(new Version(0, 1, 0), new Version(0, 2)).Should().BeFalse();
    }

    [Fact]
    public void The_portable_zip_and_the_installer_are_found_with_their_digest()
    {
        var zip = new byte[] { 1, 2, 3 };
        var setup = new byte[] { 4, 5 };
        var r = UpdateRelease.Parse(ReleaseJson("v0.2.0", [("LammeCAD-0.2.0-win-x64-portable.zip", zip), ("LammeCAD-0.2.0-setup.exe", setup), ("notes.txt", [9])]), Owner, Repo)!;
        r.Version.Should().Be(new Version(0, 2, 0, 0));
        r.Notes.Should().Be("Nouveautés");
        r.Portable!.Sha256.Should().Be(Sha(zip));
        r.Portable.Size.Should().Be(3);
        r.Installer!.Name.Should().Be("LammeCAD-0.2.0-setup.exe");
    }

    [Fact]
    public void Prereleases_are_not_offered() =>
        UpdateRelease.Parse(ReleaseJson("v9.0.0", [], prerelease: true), Owner, Repo).Should().BeNull();

    [Theory]
    [InlineData("https://example.com/Likeadd/LammeCAD/releases/download/v0.2.0/")]
    [InlineData("http://github.com/Likeadd/LammeCAD/releases/download/v0.2.0/")]
    [InlineData("https://github.com/Someone/Else/releases/download/v0.2.0/")]
    public void Download_addresses_outside_the_repository_releases_are_rejected(string prefix)
    {
        var r = UpdateRelease.Parse(ReleaseJson("v0.2.0", [("LammeCAD-0.2.0-setup.exe", [1])], urlPrefix: prefix), Owner, Repo)!;
        r.Installer.Should().BeNull();
    }

    [Fact]
    public void A_file_without_sha256_digest_is_not_offered()
    {
        var json = $$"""{"tag_name":"v0.2.0","assets":[{"name":"LammeCAD-0.2.0-setup.exe","size":1,"browser_download_url":"https://github.com/{{Owner}}/{{Repo}}/releases/download/v0.2.0/LammeCAD-0.2.0-setup.exe"}]}""";
        UpdateRelease.Parse(json, Owner, Repo)!.Installer.Should().BeNull();
    }

    [Fact]
    public async Task A_missing_repository_or_release_is_reported_as_not_found()
    {
        var client = new UpdateClient(Owner, Repo, new FakeHandler(new()));
        var act = () => client.LatestAsync();
        (await act.Should().ThrowAsync<UpdateException>()).Which.Reason.Should().Be("notfound");
    }

    [Fact]
    public async Task The_downloaded_file_is_kept_only_if_its_digest_matches()
    {
        var data = new byte[5000];
        new Random(4).NextBytes(data);
        var name = "LammeCAD-0.2.0-setup.exe";
        var url = $"https://github.com/{Owner}/{Repo}/releases/download/v0.2.0/{name}";
        var json = ReleaseJson("v0.2.0", [(name, data)]);
        var handler = new FakeHandler(new() { [Api] = (HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes(json)), [url] = (HttpStatusCode.OK, data) });
        var client = new UpdateClient(Owner, Repo, handler);

        var release = await client.LatestAsync();
        var path = await client.DownloadAsync(release!.Installer!, _dir);
        File.ReadAllBytes(path).Should().Equal(data);

        var tampered = release.Installer! with { Sha256 = new string('0', 64) };
        var act = () => client.DownloadAsync(tampered, Path.Combine(_dir, "bad"));
        (await act.Should().ThrowAsync<UpdateException>()).Which.Reason.Should().Be("integrity");
        File.Exists(Path.Combine(_dir, "bad", name)).Should().BeFalse();

        var shorter = release.Installer! with { Size = data.Length - 1 };
        var act2 = () => client.DownloadAsync(shorter, Path.Combine(_dir, "short"));
        (await act2.Should().ThrowAsync<UpdateException>()).Which.Reason.Should().Be("integrity");
    }

    [Fact]
    public void The_installation_kind_follows_the_presence_of_the_uninstaller()
    {
        Directory.CreateDirectory(_dir);
        UpdateInstaller.Detect(_dir).Should().Be(InstallKind.Portable);
        File.WriteAllBytes(Path.Combine(_dir, "unins000.exe"), [0]);
        UpdateInstaller.Detect(_dir).Should().Be(InstallKind.Installed);
        UpdateInstaller.CanWrite(_dir).Should().BeTrue();
    }

    [Fact]
    public void A_portable_update_is_extracted_and_the_script_receives_the_paths_as_arguments()
    {
        var zip = Path.Combine(_dir, "p.zip");
        Directory.CreateDirectory(_dir);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("LammeCAD.exe").Open())) w.Write("exe");
            using (var w = new StreamWriter(z.CreateEntry("assets/a.txt").Open())) w.Write("a");
        }
        var app = Path.Combine(_dir, "app dir");
        var plan = UpdateInstaller.Prepare(InstallKind.Portable, zip, app, Path.Combine(_dir, "work"));

        File.Exists(Path.Combine(plan.Source, "LammeCAD.exe")).Should().BeTrue();
        File.Exists(Path.Combine(plan.Source, "assets", "a.txt")).Should().BeTrue();
        File.ReadAllText(plan.Script).Should().Be(UpdateInstaller.Script);
        var args = UpdateInstaller.Arguments(plan, 1234);
        args.Should().ContainInConsecutiveOrder("-File", plan.Script);
        args.Should().ContainInConsecutiveOrder("-ProcessId", "1234", "-Mode", "portable", "-Source", plan.Source, "-Target", app, "-Exe", Path.Combine(app, "LammeCAD.exe"));
        Directory.Exists(app).Should().BeFalse("rien n'est modifié avant la fermeture de l'application");
    }

    [Fact]
    public void An_archive_without_the_application_is_refused()
    {
        Directory.CreateDirectory(_dir);
        var zip = Path.Combine(_dir, "bad.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("other.txt").Open())) w.Write("x");
        var act = () => UpdateInstaller.Prepare(InstallKind.Portable, zip, _dir, Path.Combine(_dir, "work"));
        act.Should().Throw<UpdateException>().Which.Reason.Should().Be("invalid");
    }

    [Fact]
    public void An_installer_update_keeps_the_downloaded_installer_as_source()
    {
        Directory.CreateDirectory(_dir);
        var setup = Path.Combine(_dir, "LammeCAD-0.2.0-setup.exe");
        File.WriteAllBytes(setup, [1]);
        var plan = UpdateInstaller.Prepare(InstallKind.Installed, setup, _dir, Path.Combine(_dir, "work"));
        plan.Source.Should().Be(setup);
        UpdateInstaller.Arguments(plan, 1).Should().ContainInConsecutiveOrder("-Mode", "installer");
    }
}
