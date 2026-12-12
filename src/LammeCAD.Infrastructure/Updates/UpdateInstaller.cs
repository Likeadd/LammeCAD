using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace LammeCAD.Infrastructure.Updates;

/// <summary>Installation par l'installateur (désinstalleur Inno Setup présent) ou dossier portable.</summary>
public enum InstallKind { Installed, Portable }

/// <summary>Mise à jour prête à appliquer après la fermeture de l'application.</summary>
/// <param name="Kind">Type d'installation.</param>
/// <param name="Source">Installateur téléchargé, ou dossier extrait de la version portable.</param>
/// <param name="AppDirectory">Dossier de l'application à mettre à jour.</param>
/// <param name="Executable">Exécutable relancé après la mise à jour.</param>
/// <param name="Script">Script PowerShell qui applique la mise à jour.</param>
public sealed record UpdatePlan(InstallKind Kind, string Source, string AppDirectory, string Executable, string Script);

/// <summary>
/// Prépare et lance la mise à jour sans désinstallation : un script PowerShell attend la fermeture de LammeCAD, puis
/// lance l'installateur en mode silencieux (même dossier, grâce à l'AppId) ou recopie la version portable par-dessus
/// le dossier actuel (les fichiers ajoutés par l'utilisateur sont conservés), et relance l'application.
/// </summary>
public static class UpdateInstaller
{
    public const string ExecutableName = "LammeCAD.exe";

    /// <summary>Dossier installé par l'installateur si le désinstalleur Inno Setup s'y trouve, sinon dossier portable.</summary>
    public static InstallKind Detect(string appDirectory) =>
        File.Exists(Path.Combine(appDirectory, "unins000.exe")) ? InstallKind.Installed : InstallKind.Portable;

    /// <summary>Fichier à télécharger pour ce type d'installation ; null si la release ne le fournit pas.</summary>
    public static UpdateAsset? AssetFor(UpdateRelease release, InstallKind kind) => kind == InstallKind.Installed ? release.Installer : release.Portable;

    /// <summary>Vrai si l'application peut écrire dans son dossier (indispensable pour la version portable).</summary>
    public static bool CanWrite(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".lammecad-write-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Prépare la mise à jour à partir du fichier téléchargé (déjà vérifié) : extraction de la version portable dans
    /// <paramref name="workDirectory"/> et écriture du script. Rien n'est encore modifié dans le dossier de l'application.
    /// </summary>
    /// <exception cref="UpdateException">Archive invalide ou sans <c>LammeCAD.exe</c> à sa racine.</exception>
    public static UpdatePlan Prepare(InstallKind kind, string downloaded, string appDirectory, string workDirectory)
    {
        Directory.CreateDirectory(workDirectory);
        var source = downloaded;
        if (kind == InstallKind.Portable)
        {
            source = Path.Combine(workDirectory, "portable");
            if (Directory.Exists(source)) Directory.Delete(source, recursive: true);
            try { ZipFile.ExtractToDirectory(downloaded, source); }   // refuse les chemins qui sortent du dossier cible
            catch (Exception ex) when (ex is InvalidDataException or IOException) { throw new UpdateException("invalid", ex.Message); }
            if (!File.Exists(Path.Combine(source, ExecutableName))) throw new UpdateException("invalid", ExecutableName);
        }
        var script = Path.Combine(workDirectory, "apply-update.ps1");
        File.WriteAllText(script, Script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));   // BOM : Windows PowerShell 5.1
        return new UpdatePlan(kind, source, appDirectory, Path.Combine(appDirectory, ExecutableName), script);
    }

    /// <summary>Arguments du script ; les chemins sont passés en paramètres, jamais insérés dans le texte du script.</summary>
    public static IReadOnlyList<string> Arguments(UpdatePlan plan, int processId) =>
    [
        "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", plan.Script,
        "-ProcessId", processId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "-Mode", plan.Kind == InstallKind.Installed ? "installer" : "portable",
        "-Source", plan.Source, "-Target", plan.AppDirectory, "-Exe", plan.Executable,
    ];

    /// <summary>Lance le script détaché ; il attend la fin du processus <paramref name="processId"/> avant de toucher aux fichiers.</summary>
    public static void Launch(UpdatePlan plan, int processId)
    {
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in Arguments(plan, processId)) psi.ArgumentList.Add(a);
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Script d'application (texte fixe, aucune donnée insérée).</summary>
    public const string Script = """
        param([int]$ProcessId, [string]$Mode, [string]$Source, [string]$Target, [string]$Exe)
        $ErrorActionPreference = 'Stop'
        $log = Join-Path $PSScriptRoot 'update.log'
        Wait-Process -Id $ProcessId -Timeout 900 -ErrorAction SilentlyContinue
        try {
          if ($Mode -eq 'installer') {
            $p = Start-Process -FilePath $Source -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-' -Wait -PassThru
            if ($p.ExitCode -ne 0) { throw "Installateur : code $($p.ExitCode)" }
          } else {
            & robocopy.exe $Source $Target /E /R:10 /W:2 /NFL /NDL /NJH /NJS /NP | Out-Null
            if ($LASTEXITCODE -ge 8) { throw "Copie des fichiers : code robocopy $LASTEXITCODE" }
          }
          "Mise a jour appliquee $(Get-Date -Format s)" | Out-File -FilePath $log -Encoding utf8
          Start-Process -FilePath $Exe
        } catch {
          "$(Get-Date -Format s) $($_.Exception.Message)" | Out-File -FilePath $log -Encoding utf8
          Add-Type -AssemblyName PresentationFramework
          [System.Windows.MessageBox]::Show("La mise à jour de LammeCAD a échoué : $($_.Exception.Message)`nJournal : $log", 'LammeCAD') | Out-Null
          if (Test-Path -LiteralPath $Exe) { Start-Process -FilePath $Exe }
        }
        """;
}
