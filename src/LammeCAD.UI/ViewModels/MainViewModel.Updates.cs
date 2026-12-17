using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Updates;

namespace LammeCAD.UI.ViewModels;

/// <summary>Recherche d'une nouvelle version sur les releases GitHub et mise à jour sans désinstallation.</summary>
public partial class MainViewModel
{
    /// <summary>Client des releases GitHub (remplacé par les tests).</summary>
    public UpdateClient Updater { get; set; } = new(UpdateClient.DefaultOwner, UpdateClient.DefaultRepo);

    /// <summary>Lancement du script de mise à jour (remplacé par les tests pour ne démarrer aucun processus).</summary>
    internal Action<UpdatePlan, int> LaunchUpdate { get; set; } = UpdateInstaller.Launch;

    /// <summary>Dossier de l'application à mettre à jour (remplacé par les tests).</summary>
    internal string AppDirectory { get; set; } = AppContext.BaseDirectory;

    /// <summary>Version en cours d'exécution.</summary>
    internal Version CurrentVersion { get; set; } =
        UpdateRelease.ParseVersion(AboutInfo.VersionOf(typeof(MainViewModel).Assembly)) ?? new Version(0, 0, 0, 0);

    private bool _updateBusy;

    /// <summary>Heure courante (remplacée par les tests).</summary>
    internal Func<DateTimeOffset> UpdateClock { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>Intervalle minimal entre deux recherches automatiques (limite de l'API GitHub, démarrages répétés).</summary>
    internal static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(20);

    /// <summary>Recherche automatique au démarrage (réglage Général, activée par défaut).</summary>
    public bool AutoUpdateCheck => UiPrefs.PrefBool(PrefKeys.UpdateAuto, true);

    /// <summary>
    /// Au démarrage : recherche discrète (au plus une fois par <see cref="AutoCheckInterval"/>), jamais de message si rien de neuf ou sans réseau ;
    /// une version plus récente, non ignorée, est proposée : installer maintenant, plus tard, ou ignorer cette version.
    /// </summary>
    internal async Task CheckForUpdateAtStartupAsync()
    {
        if (!AutoUpdateCheck) return;
        var now = UpdateClock();
        if (DateTimeOffset.TryParse(UiPrefs.PrefText(PrefKeys.UpdateLast, ""), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var last) && now - last < AutoCheckInterval && last <= now) return;
        StorePreference(PrefKeys.UpdateLast, now.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        await CheckForUpdateAsync(silent: true);
    }

    private void RegisterUpdateCommands()
    {
        Reg("help.update.check", "Rechercher une mise à jour…", "Aide", "F-17", null, async _ => await CheckForUpdateAsync(), _ => !_updateBusy);
        Reg("help.update.auto", "Rechercher les mises à jour au démarrage", "Aide", "F-17", null, _ => SetAutoUpdateCheck(!AutoUpdateCheck));
    }

    private void SetAutoUpdateCheck(bool on)
    {
        StorePreference(PrefKeys.UpdateAuto, on);
        Log(Text.Get(on ? "update.auto.on" : "update.auto.off"));
    }

    /// <summary>
    /// Recherche la dernière version ; si elle est plus récente, propose de la télécharger puis de redémarrer pour l'appliquer.
    /// <paramref name="silent"/> (démarrage) : aucun message si à jour, sans réseau ou sans fichier adapté (journal seulement) ; version ignorée
    /// par l'utilisateur non reproposée ; choix « installer / plus tard / ignorer cette version ». La commande manuelle propose toujours.
    /// </summary>
    internal async Task CheckForUpdateAsync(bool silent = false)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        try
        {
            var release = await Updater.LatestAsync();
            if (release is null || !UpdateRelease.IsNewer(release.Version, CurrentVersion))
            {
                if (silent) Log(Text.Format("update.uptodate", Show(CurrentVersion)));
                else Ui.Info(Text.Format("update.uptodate", Show(CurrentVersion)));
                return;
            }
            if (silent && UiPrefs.PrefText(PrefKeys.UpdateSkip, "") == Show(release.Version))
            {
                Log(Text.Format("update.skipped", Show(release.Version)));
                return;
            }
            var kind = UpdateInstaller.Detect(AppDirectory);
            var asset = UpdateInstaller.AssetFor(release, kind);
            if (asset is null)
            {
                Notify(silent, Text.Format("update.noasset", Show(release.Version), release.Page));
                return;
            }
            if (kind == InstallKind.Portable && !UpdateInstaller.CanWrite(AppDirectory))
            {
                Notify(silent, Text.Format("update.readonly", AppDirectory, release.Page));
                return;
            }
            var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : "\n\n" + release.Notes.Trim();
            var kindText = Text.Get(kind == InstallKind.Installed ? "update.kind.installed" : "update.kind.portable");
            var question = Text.Format("update.available", Show(release.Version), Show(CurrentVersion), kindText, Math.Round(asset.Size / 1048576.0, 1), notes);
            var offer = new UpdateOffer(Show(CurrentVersion), Show(release.Version), kindText, asset.Size / 1048576.0, release.Notes ?? "", CanSkip: silent);
            if (Ui.AskUpdate(offer) is { } window)
            {
                if (window == UpdateChoice.Skip)
                {
                    StorePreference(PrefKeys.UpdateSkip, Show(release.Version));
                    Log(Text.Format("update.skipped", Show(release.Version)));
                }
                if (window != UpdateChoice.Install) return;
            }
            else if (silent)
            {
                var choices = new[] { Text.Get("update.choice.install"), Text.Get("update.choice.later"), Text.Format("update.choice.skip", Show(release.Version)) };
                int? pick = ChooseIndex(Text.Get("update.title"), question, choices);
                if (pick == 2)
                {
                    StorePreference(PrefKeys.UpdateSkip, Show(release.Version));
                    Log(Text.Format("update.skipped", Show(release.Version)));
                }
                if (pick != 0) return;
            }
            else if (!Ui.AskYesNo(question)) return;
            if (!ConfirmDiscard()) return;

            var work = Path.Combine(Path.GetTempPath(), "LammeCAD-update", Show(release.Version));
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            int shown = -1;
            var progress = new Progress<double>(p =>
            {
                int pct = (int)Math.Floor(Math.Clamp(p, 0, 1) * 100);
                if (pct / 10 == shown / 10) return;   // une ligne tous les 10 %
                shown = pct;
                Log(Text.Format("update.downloading", Show(release.Version), pct));
            });
            var file = await Updater.DownloadAsync(asset, work, progress);
            var plan = await Task.Run(() => UpdateInstaller.Prepare(kind, file, AppDirectory, work));
            LaunchUpdate(plan, Environment.ProcessId);
            Ui.Info(Text.Format("update.restart", Show(release.Version)));
            ExitRequested?.Invoke();
        }
        catch (UpdateException ex)
        {
            Notify(silent, Text.Format("update.error." + ex.Reason, Updater.ReleasesPage, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Notify(silent, Text.Format("update.error.network", Updater.ReleasesPage, ex.Message));
        }
        finally
        {
            _updateBusy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Avertissement ; au démarrage (recherche discrète), seulement dans le journal.</summary>
    private void Notify(bool silent, string message)
    {
        if (silent) Log(message); else Ui.Warn(message);
    }

    private static string Show(Version v) => v.Revision > 0 ? v.ToString(4) : v.ToString(3);
}
