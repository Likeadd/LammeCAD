using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using LammeCAD.Infrastructure.Updates;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Commande « Rechercher une mise à jour » : version à jour, nouvelle version téléchargée puis appliquée à la fermeture.</summary>
public class UpdateUiTests
{
    private sealed class Handler(Dictionary<string, byte[]> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(routes.TryGetValue(request.RequestUri!.AbsoluteUri, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }

    private const string Api = "https://api.github.com/repos/Likeadd/LammeCAD/releases/latest";

    private static (Handler Handler, string Setup) Server(string tag, byte[] setup)
    {
        var name = $"LammeCAD-{tag.TrimStart('v')}-setup.exe";
        var url = $"https://github.com/Likeadd/LammeCAD/releases/download/{tag}/{name}";
        var json = JsonSerializer.Serialize(new
        {
            tag_name = tag, body = "",
            assets = new[] { new { name, size = setup.Length, digest = "sha256:" + Convert.ToHexString(SHA256.HashData(setup)), browser_download_url = url } },
        });
        return (new Handler(new() { [Api] = System.Text.Encoding.UTF8.GetBytes(json), [url] = setup }), name);
    }

    [Fact]
    public async Task The_command_reports_an_up_to_date_application()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Find("help.update.check").Should().NotBeNull();
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", Server("v0.1.0", [1]).Handler);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        await vm.CheckForUpdateAsync();
        ui.Messages.Should().ContainSingle().Which.Should().StartWith("info:").And.Contain("0.1.0");
    }

    [Fact]
    public async Task A_newer_installer_is_downloaded_then_applied_after_closing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = true };
        var vm = rig.Vm(ui);
        var app = Path.Combine(rig.Root, "installed");
        Directory.CreateDirectory(app);
        File.WriteAllBytes(Path.Combine(app, "unins000.exe"), [0]);
        var (handler, name) = Server("v0.2.0", [7, 7, 7]);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", handler);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        vm.AppDirectory = app;
        UpdatePlan? launched = null;
        vm.LaunchUpdate = (plan, _) => launched = plan;
        var exited = false;
        vm.ExitRequested += () => exited = true;

        await vm.CheckForUpdateAsync();

        launched.Should().NotBeNull();
        launched!.Kind.Should().Be(InstallKind.Installed);
        Path.GetFileName(launched.Source).Should().Be(name);
        File.ReadAllBytes(launched.Source).Should().Equal(7, 7, 7);
        exited.Should().BeTrue();
    }

    [Fact]
    public async Task Declining_the_update_downloads_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = rig.Vm(ui);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", Server("v0.2.0", [1]).Handler);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        var app = Path.Combine(rig.Root, "installed");
        Directory.CreateDirectory(app);
        File.WriteAllBytes(Path.Combine(app, "unins000.exe"), [0]);
        vm.AppDirectory = app;
        var launched = false;
        vm.LaunchUpdate = (_, _) => launched = true;
        await vm.CheckForUpdateAsync();
        launched.Should().BeFalse();
        ui.Questions.Should().Be(1);
    }

    [Fact]
    public async Task A_portable_copy_is_told_when_the_release_has_no_portable_archive()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", Server("v0.2.0", [1]).Handler);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        vm.AppDirectory = rig.Root;
        await vm.CheckForUpdateAsync();
        ui.Questions.Should().Be(0);
        ui.Messages.Should().ContainSingle().Which.Should().StartWith("warn:").And.Contain("0.2.0");
    }

    [Fact]
    public async Task A_private_or_empty_repository_gives_a_clear_message()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", new Handler(new()));
        await vm.CheckForUpdateAsync();
        ui.Messages.Should().ContainSingle().Which.Should().StartWith("warn:").And.Contain("github.com/Likeadd/LammeCAD/releases");
    }
}
