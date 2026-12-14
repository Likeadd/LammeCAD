using System.Text;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Infrastructure.Export;

namespace LammeCAD.UI.ViewModels;

/// <summary>Enregistrement et relecture de suites de commandes (<c>macro.record</c>, <c>macro.run</c>, format <c>lammecad-commands/1</c>).</summary>
public sealed partial class MainViewModel
{
    private CommandRecorder? _recorder;
    private CommandRecorder Recorder => _recorder ??= new CommandRecorder(Registry);

    /// <summary>Enregistrement en cours.</summary>
    public bool IsRecordingCommands => _recorder?.IsRecording == true;

    /// <summary>Dernière suite enregistrée dans cette session (rejouable sans fichier).</summary>
    public CommandScript? LastCommandScript { get; private set; }

    private static string CommandScriptFilter => Text.Get("cmdrec.filter");

    private void RegisterCommandScriptCommands()
    {
        const string T = "Outils", M = "F-13";
        Reg("macro.record", "Enregistrer des commandes (démarrer / arrêter)", T, M, null, p => Guard(() => ToggleRecording(p as string)), sep: true);
        Reg("macro.run", "Rejouer des commandes enregistrées…", T, M, null, p => Guard(() => RunCommandScript(p)), _ => !IsRecordingCommands);
        _ = Recorder;   // abonné au registre dès le départ
    }

    /// <summary>Démarre, ou arrête puis enregistre (paramètre : chemin du fichier ; sans chemin : question puis choix du fichier).</summary>
    private void ToggleRecording(string? path)
    {
        if (!Recorder.IsRecording)
        {
            Recorder.Start();
            Log(Text.Get("cmdrec.started"));
            return;
        }
        var script = Recorder.Stop(Doc.Info?.Name ?? "");
        if (script.Steps.Count == 0) { Log(Text.Get("cmdrec.empty")); return; }
        LastCommandScript = script;
        Log(Text.Format("cmdrec.stopped", script.Steps.Count));
        foreach (var s in script.Steps) Log("  " + StepText(s));
        path ??= Ui.AskYesNo(Text.Format("cmdrec.ask.save", script.Steps.Count))
            ? Ui.PickSaveFile(CommandScriptFilter, Text.Get("cmdrec.save.title"), ".json", "commandes") : null;
        if (path == null) return;
        var text = CommandScript.Write(script);
        TableExport.AtomicWrite(path, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(false)));
        Log(Text.Format("cmdrec.saved", path));
    }

    private string StepText(CommandStep s) =>
        Registry.Title(s.Id) + $" ({s.Id})" + (s.Parameter is { } p ? " = " + Convert.ToString(p, System.Globalization.CultureInfo.InvariantCulture)
            : s.Interactive ? " " + Text.Get("cmdrec.interactive") : "");

    /// <summary>
    /// Rejoue une suite : <see cref="CommandScript"/>, chemin de fichier, ou rien (dernière suite de la session sur confirmation, sinon fichier).
    /// Un fichier est non fiable : format, taille et commandes vérifiés, puis la liste est montrée avant toute exécution.
    /// Chaque commande garde sa propre étape d'annulation ; la relecture s'arrête à la première commande non exécutable ou en échec.
    /// Sécurité : depuis un fichier, un paramètre texte (chemin…) ou oui/non (« sans question ») n'est jamais transmis — la commande redemande
    /// à l'utilisateur ; seuls les nombres sont repris. Une suite enregistrée dans cette session garde ses paramètres.
    /// </summary>
    private void RunCommandScript(object? p)
    {
        CommandScript? script = p as CommandScript;
        bool fromFile = false;
        if (script == null)
        {
            var path = p as string;
            if (path == null && LastCommandScript != null && Ui.AskYesNo(Text.Format("cmdrec.ask.last", LastCommandScript.Steps.Count))) script = LastCommandScript;
            else
            {
                path ??= Ui.PickOpenFile(CommandScriptFilter, Text.Get("cmdrec.open.title"));
                if (path == null) return;
                if (new FileInfo(path).Length > CommandScript.MaxInput) throw new FormatException(Text.Get("cmdrec.toobig"));
                script = CommandScript.Parse(File.ReadAllText(path, Encoding.UTF8), id => Registry.Find(id) != null);
                fromFile = true;
            }
        }
        if (script.Error(id => Registry.Find(id) != null) is { } err) throw new FormatException(Text.Format("cmdrec.invalid", err));
        if (fromFile)
        {
            script = script with { Steps = script.Steps.Select(s => s.Text != null || s.Flag != null ? new CommandStep { Id = s.Id, Interactive = true } : s).ToList() };
            var list = string.Join(Environment.NewLine, script.Steps.Select((s, i) => $"{i + 1}. {StepText(s)}"));   // liste complète, rien de caché
            if (!Ui.AskYesNo(Text.Format("cmdrec.ask.run", script.Steps.Count) + Environment.NewLine + Environment.NewLine + list, warning: true)) return;
        }
        for (int i = 0; i < script.Steps.Count; i++)
        {
            var s = script.Steps[i];
            int failures = Registry.Failures;
            if (!Registry.Execute(s.Id, s.Interactive ? null : s.Parameter) || Registry.Failures != failures)
            {
                Report(Text.Format("cmdrec.stopped.at", i + 1, StepText(s)));
                return;
            }
        }
        Log(Text.Format("cmdrec.done", script.Steps.Count));
    }
}
