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

    private void RegisterUpdateCommands()
    {
        Reg("help.update.check", "Rechercher une mise à jour…", "Aide", "F-17", null, async _ => await CheckForUpdateAsync(), _ => !_updateBusy);
    }

    /// <summary>Recherche la dernière version ; si elle est plus récente, propose de la télécharger puis de redémarrer pour l'appliquer.</summary>
    internal async Task CheckForUpdateAsync()
    {
        if (_updateBusy) return;
        _updateBusy = true;
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        try
        {
            var release = await Updater.LatestAsync();
            if (release is null || !UpdateRelease.IsNewer(release.Version, CurrentVersion))
            {
                Ui.Info(Text.Format("update.uptodate", Show(CurrentVersion)));
                return;
            }
            var kind = UpdateInstaller.Detect(AppDirectory);
            var asset = UpdateInstaller.AssetFor(release, kind);
            if (asset is null)
            {
                Ui.Warn(Text.Format("update.noasset", Show(release.Version), release.Page));
                return;
            }
            if (kind == InstallKind.Portable && !UpdateInstaller.CanWrite(AppDirectory))
            {
                Ui.Warn(Text.Format("update.readonly", AppDirectory, release.Page));
                return;
            }
            var notes = string.IsNullOrWhiteSpace(release.Notes) ? "" : "\n\n" + release.Notes.Trim();
            var kindText = Text.Get(kind == InstallKind.Installed ? "update.kind.installed" : "update.kind.portable");
            if (!Ui.AskYesNo(Text.Format("update.available", Show(release.Version), Show(CurrentVersion), kindText,
                    Math.Round(asset.Size / 1048576.0, 1), notes))) return;
            if (!ConfirmDiscard()) return;

            var work = Path.Combine(Path.GetTempPath(), "LammeCAD-update", Show(release.Version));
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            var file = await Updater.DownloadAsync(asset, work);
            var plan = await Task.Run(() => UpdateInstaller.Prepare(kind, file, AppDirectory, work));
            LaunchUpdate(plan, Environment.ProcessId);
            Ui.Info(Text.Format("update.restart", Show(release.Version)));
            ExitRequested?.Invoke();
        }
        catch (UpdateException ex)
        {
            Ui.Warn(Text.Format("update.error." + ex.Reason, Updater.ReleasesPage, ex.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Ui.Warn(Text.Format("update.error.network", Updater.ReleasesPage, ex.Message));
        }
        finally
        {
            _updateBusy = false;
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private static string Show(Version v) => v.Revision > 0 ? v.ToString(4) : v.ToString(3);
}
