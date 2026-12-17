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
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Interlocked.Increment(ref Requests) < 0 ? throw new InvalidOperationException() : Task.FromResult(routes.TryGetValue(request.RequestUri!.AbsoluteUri, out var body)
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

    private static (MainViewModel Vm, FakeUi Ui, Handler Http, Func<UpdatePlan?> Launched) Startup(Rig rig, string tag = "v0.2.0")
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var app = Path.Combine(rig.Root, "installed");
        Directory.CreateDirectory(app);
        File.WriteAllBytes(Path.Combine(app, "unins000.exe"), [0]);
        var (handler, _) = Server(tag, [5, 5]);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", handler);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        vm.AppDirectory = app;
        UpdatePlan? launched = null;
        vm.LaunchUpdate = (plan, _) => launched = plan;
        return (vm, ui, handler, () => launched);
    }

    private static int _forms;

    private static void Choose(FakeUi ui, string key, string? version = null) => ui.FormEdit = f =>
    {
        Interlocked.Increment(ref _forms);
        f.Should().ContainSingle("les trois choix dans un seul champ");
        f[0].Text = version == null ? LammeCAD.Application.Localization.Text.Get(key) : LammeCAD.Application.Localization.Text.Format(key, version);
    };

    [Fact]
    public async Task At_startup_a_newer_version_is_offered_later_then_installed_and_checks_are_spaced_out()
    {
        using var rig = new Rig();
        var (vm, ui, http, launched) = Startup(rig);
        var now = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
        vm.UpdateClock = () => now;
        vm.Registry.Find("help.update.auto").Should().NotBeNull();
        vm.AutoUpdateCheck.Should().BeTrue("activée par défaut");

        Choose(ui, "update.choice.later");
        await vm.CheckForUpdateAtStartupAsync();
        http.Requests.Should().Be(1);
        launched().Should().BeNull("plus tard : rien téléchargé");

        await vm.CheckForUpdateAtStartupAsync();
        http.Requests.Should().Be(1, "pas de nouvelle recherche avant l'intervalle");

        now = now.AddDays(1);
        Choose(ui, "update.choice.install");
        await vm.CheckForUpdateAtStartupAsync();
        launched().Should().NotBeNull();
        File.ReadAllBytes(launched()!.Source).Should().Equal(5, 5);
        vm.Results.Should().Contain(r => r.Contains("100"), "progression du téléchargement dans le journal");
    }

    [Fact]
    public async Task A_skipped_version_is_no_longer_offered_at_startup_but_the_manual_check_still_offers_it()
    {
        using var rig = new Rig();
        var (vm, ui, http, launched) = Startup(rig);
        var now = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
        vm.UpdateClock = () => now;
        Choose(ui, "update.choice.skip", "0.2.0");
        await vm.CheckForUpdateAtStartupAsync();
        vm.UiPrefs.PrefText(PrefKeys.UpdateSkip, "").Should().Be("0.2.0");
        launched().Should().BeNull();

        now = now.AddDays(2);
        ui.FormEdit = _ => throw new InvalidOperationException("version ignorée : rien ne doit être montré");
        await vm.CheckForUpdateAtStartupAsync();
        http.Requests.Should().Be(2);

        ui.YesNo = false;
        int asked = ui.Questions;
        await vm.CheckForUpdateAsync();
        ui.Questions.Should().Be(asked + 1, "la commande manuelle propose toujours");
    }

    [Fact]
    public async Task Startup_check_is_silent_without_network_or_when_up_to_date_and_can_be_turned_off()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var offline = new Handler(new());
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", offline);
        vm.CurrentVersion = new Version(0, 1, 0, 0);
        var now = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
        vm.UpdateClock = () => now;
        await vm.CheckForUpdateAtStartupAsync();
        offline.Requests.Should().Be(1);
        ui.Messages.Should().BeEmpty("sans réseau au démarrage : aucune fenêtre");

        var (upToDate, _) = Server("v0.1.0", [1]);
        vm.Updater = new UpdateClient("Likeadd", "LammeCAD", upToDate);
        now = now.AddDays(1);
        await vm.CheckForUpdateAtStartupAsync();
        upToDate.Requests.Should().Be(1);
        ui.Messages.Should().BeEmpty("à jour : aucune fenêtre au démarrage");

        vm.Registry.Execute("help.update.auto").Should().BeTrue();
        vm.AutoUpdateCheck.Should().BeFalse();
        now = now.AddDays(1);
        await vm.CheckForUpdateAtStartupAsync();
        upToDate.Requests.Should().Be(1, "désactivée : aucun accès réseau");
        vm.Registry.Execute("help.update.auto");
        vm.AutoUpdateCheck.Should().BeTrue();
    }

    [Fact]
    public void Release_notes_are_reduced_to_readable_lines_and_a_changelog_link()
    {
        var (lines, url) = UpdateNotes.Clean("## Nouveautés\r\n* Fenêtre **Nouveau folio**\r\n- [Audit](https://x.y/z) `complet`\r\n\r\n**Full Changelog**: https://github.com/Likeadd/LammeCAD/compare/v0.3.0...v0.3.1");
        lines.Should().Equal("Nouveautés", "• Fenêtre Nouveau folio", "• Audit complet");
        url.Should().Be("https://github.com/Likeadd/LammeCAD/compare/v0.3.0...v0.3.1");
        UpdateNotes.Clean(null).Lines.Should().BeEmpty();
    }

    [Fact]
    public async Task The_update_window_drives_install_later_and_skip_and_only_startup_may_skip()
    {
        using var rig = new Rig();
        var (vm, ui, _, launched) = Startup(rig);
        ui.Update = _ => UpdateChoice.Later;
        await vm.CheckForUpdateAsync(silent: true);
        launched().Should().BeNull();
        ui.LastOffer.Should().NotBeNull();
        ui.LastOffer!.CanSkip.Should().BeTrue();
        ui.LastOffer.Latest.Should().Be("0.2.0");
        ui.LastOffer.Current.Should().Be("0.1.0");

        ui.Update = _ => UpdateChoice.Skip;
        await vm.CheckForUpdateAsync(silent: true);
        vm.UiPrefs.PrefText(PrefKeys.UpdateSkip, "").Should().Be("0.2.0");

        ui.Update = _ => UpdateChoice.Install;
        await vm.CheckForUpdateAsync();
        ui.LastOffer!.CanSkip.Should().BeFalse("la commande manuelle n'ignore pas");
        launched().Should().NotBeNull();
    }

    [Fact]
    public void The_update_window_builds_with_its_three_buttons_and_records_the_choice()
    {
        StaHost.Run(() =>
        {
            var w = new UpdateWindow(new UpdateOffer("0.3.0", "0.3.1", "de l'installation", 93.9, "* a\n* b", true));
            w.SkipButton.Should().NotBeNull();
            w.Close(UpdateChoice.Skip);
            w.Choice.Should().Be(UpdateChoice.Skip);
            new UpdateWindow(new UpdateOffer("0.3.0", "0.3.1", "x", 1, "", false)).SkipButton.Should().BeNull();
            return 0;
        });
    }
}
