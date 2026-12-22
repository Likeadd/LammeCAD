using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Infrastructure.Cloud;

namespace LammeCAD.UI.ViewModels;

/// <summary>
/// Compte en ligne (serveur de développement, sans base de données) : connexion, envoi du folio actif et ouverture d'un projet
/// partagé avec l'atelier web. L'adresse du serveur est enregistrée dans les réglages utilisateur, le jeton aussi mais chiffré (<see cref="SessionSecret"/>).
/// </summary>
public sealed partial class MainViewModel
{
    private CloudClient? _cloud;
    private string _cloudCachedUrl = "";

    /// <summary>Client du serveur de comptes (remplacé par les tests).</summary>
    public CloudClient? CloudOverride { get; set; }

    public string CloudServerUrl => string.IsNullOrWhiteSpace(Settings.CloudUrl) ? CloudClient.DefaultUrl : Settings.CloudUrl.Trim();
    public bool CloudSignedIn => SessionSecret.Unprotect(Settings.CloudToken).Length > 0;
    public string CloudEmail => Settings.CloudEmail;

    private CloudClient CloudFor(string url) =>
        CloudOverride ?? (string.Equals(url, _cloudCachedUrl, StringComparison.OrdinalIgnoreCase) && _cloud != null ? _cloud : new CloudClient(url));

    private void RegisterCloudCommands()
    {
        const string F = "Fichier";
        if (SessionSecret.IsPlain(Settings.CloudToken))   // réglages d'une version antérieure : jeton en clair
        {
            Settings.CloudToken = SessionSecret.Protect(Settings.CloudToken);
            SaveSettings();
        }
        Reg("cloud.signin", "Compte en ligne : se connecter…", F, "F-01", null, _ => CloudSignIn(), null, sep: true);
        Reg("cloud.signout", "Compte en ligne : se déconnecter", F, "F-01", null, _ => CloudSignOut(), _ => CloudSignedIn);
        Reg("cloud.push", "Envoyer le projet en ligne…", F, "F-01", null, p => CloudPush(p as string), _ => CloudSignedIn && HasFolio(null));
        Reg("file.open.web", "Ouvrir un fichier de l'atelier en ligne…", F, "F-01", null, p => OpenWebFile(p as string));
        Reg("cloud.pull", "Ouvrir un projet en ligne…", F, "F-01", null, p => CloudPull(p as string), _ => CloudSignedIn);
        Reg("cloud.delete", "Supprimer un projet en ligne…", F, "F-01", null, _ => CloudDelete(), _ => CloudSignedIn);
    }

    private static string CloudErrorText(CloudException ex) => ex.Message switch
    {
        "bad_credentials" => Text.Get("cloud.err.credentials"),
        "email_taken" => Text.Get("cloud.err.exists"),
        "invalid_email" => Text.Get("cloud.err.email"),
        "invalid_password" => Text.Get("cloud.err.password"),
        _ => ex.Reason switch
        {
            "network" => Text.Get("cloud.err.network"),
            "unauthorized" => Text.Get("cloud.err.unauthorized"),
            "exists" => Text.Get("cloud.err.exists"),
            "notfound" => Text.Get("cloud.err.notfound"),
            "toolarge" => Text.Get("cloud.err.toolarge"),
            "invalid" => Text.Get("cloud.err.invalid"),
            _ => Text.Format("cloud.err.server", ex.Message)
        }
    };

    /// <summary>Signale l'échec ; une session refusée (jeton expiré ou révoqué) est effacée des réglages.</summary>
    private void CloudFailed(CloudException ex)
    {
        if (ex.Reason == "unauthorized")
        {
            Settings.CloudToken = "";
            Settings.CloudEmail = "";
            SaveSettings();
            MenusChanged?.Invoke();
        }
        Ui.Warn(CloudErrorText(ex));
    }

    // ---------- connexion ----------

    private void CloudSignIn()
    {
        string url = CloudServerUrl, email = Settings.CloudEmail, password = "";
        string signin = Text.Get("cloud.signin.mode.signin"), signup = Text.Get("cloud.signin.mode.signup");
        string action = signin;
        var fields = new List<FormField>
        {
            new(Text.Get("cloud.field.action"), () => action, v => action = v, new[] { signin, signup }),
            new(Text.Get("cloud.field.server"), () => url, v => url = v),
            new(Text.Get("cloud.field.email"), () => email, v => email = v),
            new(Text.Get("cloud.field.password"), () => password, v => password = v, secret: true),
        };
        string? Check()
        {
            var cleanUrl = url.Trim();
            if (cleanUrl.Length == 0 || !CloudClient.IsAllowedServer(cleanUrl))
                return Text.Get("cloud.bad.server");
            var mail = email.Trim();
            if (mail.Length > 200 || mail.IndexOf('@') < 1 || mail.IndexOf('.') < 0) return Text.Get("cloud.bad.email");
            if (password.Length < 8 || password.Length > 200) return Text.Get("cloud.bad.password");
            return null;
        }
        if (!Ui.EditForm(Text.Get("cloud.signin.title"), fields, Check)) return;
        var cleanUrlText = url.Trim();
        bool creating = action == signup;
        try
        {
            var client = CloudFor(cleanUrlText);
            var session = creating
                ? client.RegisterAsync(email.Trim(), password).GetAwaiter().GetResult()
                : client.LoginAsync(email.Trim(), password).GetAwaiter().GetResult();
            Settings.CloudUrl = cleanUrlText;
            Settings.CloudToken = SessionSecret.Protect(session.Token);
            Settings.CloudEmail = session.Email;
            _cloud = CloudOverride == null ? client : null;
            _cloudCachedUrl = cleanUrlText;
            SaveSettings();
            Log(Text.Format(creating ? "cloud.account.created" : "cloud.signed.in", session.Email));
            MenusChanged?.Invoke();
        }
        catch (CloudException ex) { Ui.Warn(CloudErrorText(ex)); }
        catch (ArgumentException ex) { Ui.Warn(ex.Message); }
    }

    private void CloudSignOut()
    {
        var token = SessionSecret.Unprotect(Settings.CloudToken);
        var client = CloudOverride ?? _cloud;
        _cloud = null;
        _cloudCachedUrl = "";
        Settings.CloudToken = "";
        Settings.CloudEmail = "";
        SaveSettings();
        if (!string.IsNullOrEmpty(token) && client != null)
        {
            try { client.LogoutAsync(token).GetAwaiter().GetResult(); }
            catch (CloudException) { /* déconnexion locale quand même */ }
        }
        Log(Text.Get("cloud.signed.out"));
        MenusChanged?.Invoke();
    }

    // ---------- envoi du projet complet (tous les folios) ----------

    private void CloudPush(string? given)
    {
        if (ActiveFolio == null) { Ui.Warn(Text.Get("cloud.push.empty")); return; }
        var docName = (Doc.Info?.Name ?? "").Trim();
        if (docName.Length == 0) docName = Text.Get("mvm-commands.026");
        var name = given ?? Ui.PromptText(Text.Get("cloud.push.title"), Text.Get("cloud.push.name"), docName);
        if (name == null) return;
        name = name.Trim();
        if (name.Length is < 1 or > 200) { Ui.Warn(Text.Get("cloud.bad.name")); return; }
        var folios = Doc.Entities.OfType<Folio>().OrderBy(f => f.Number).ThenBy(f => f.Id.Value)
            .Select(f => new WebFolio(f.Name, Doc.EntitiesOf(f.Id).OfType<FolioEntity>().ToList()))
            .ToList();
        if (folios.Count == 0 || folios.All(f => f.Entities.Count == 0)) { Ui.Warn(Text.Get("cloud.push.empty")); return; }
        var encoded = WebProjectCodec.EncodeProject(name, folios, Doc.Entities.ToList());
        try
        {
            var client = CloudFor(CloudServerUrl);
            var token = SessionSecret.Unprotect(Settings.CloudToken);
            var list = client.ListProjectsAsync(token).GetAwaiter().GetResult();
            var existing = list.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
            var saved = client.SaveProjectAsync(token, existing?.Id, name, encoded.Json).GetAwaiter().GetResult();
            Log(Text.Format(existing == null ? "cloud.push.created" : "cloud.push.updated", saved.Name, folios.Count, encoded.Exported));
            if (encoded.Skipped > 0) Log(Text.Format("cloud.push.skipped", encoded.Skipped));
        }
        catch (CloudException ex) { CloudFailed(ex); }
        catch (ArgumentException ex) { Ui.Warn(ex.Message); }
    }

    // ---------- ouverture d'un projet en ligne ----------

    private void CloudPull(string? given)
    {
        var client = CloudFor(CloudServerUrl);
        var token = SessionSecret.Unprotect(Settings.CloudToken);
        try
        {
            var list = client.ListProjectsAsync(token).GetAwaiter().GetResult();
            if (list.Count == 0) { Ui.Info(Text.Get("cloud.none")); return; }
            CloudProjectInfo chosen;
            if (given != null)
            {
                var found = list.FirstOrDefault(p => p.Id == given);
                if (found == null) { Ui.Warn(Text.Get("cloud.err.notfound")); return; }
                chosen = found;
            }
            else
            {
                var labels = list.Select(p => Text.Format("cloud.pull.item", p.Name, p.UpdatedAt)).ToList();
                if (ChooseIndex(Text.Get("cloud.pull.title"), Text.Get("cloud.pull.field"), labels) is not { } i) return;
                chosen = list[i];
            }
            var json = client.GetProjectAsync(token, chosen.Id).GetAwaiter().GetResult();
            var decoded = WebProjectCodec.DecodeProject(json);
            OpenWebProject(decoded, chosen.Name);
        }
        catch (CloudException ex) { CloudFailed(ex); }
        catch (InvalidDataException) { Ui.Warn(Text.Get("cloud.err.data")); }
        catch (ArgumentException) { Ui.Warn(Text.Get("cloud.err.data")); }
    }

    /// <summary>Remplace le document par un projet de l'atelier (nouveau fichier, à enregistrer en .vcad).</summary>
    private void OpenWebProject(WebProjectDocument decoded, string name)
    {
        var fresh = new ProjectDocument();
        fresh.Load(decoded.ToEntities());
        if (!ConfirmDiscard()) return;
        _autosave.Discard(_path);
        SetDocument(fresh, null, null, true);
        Log(Text.Format("cloud.pull.done", name, decoded.Folios.Count, decoded.Folios.Sum(f => f.Entities.Count)));
        if (decoded.Skipped > 0) Log(Text.Format("cloud.pull.skipped", decoded.Skipped));
    }

    /// <summary>Ouvre un fichier <c>.lammecad.json</c> téléchargé depuis l'atelier en ligne (sans compte ni connexion).</summary>
    private void OpenWebFile(string? given)
    {
        var path = given ?? Ui.PickOpenFile(Text.Get("web.open.filter"), Text.Get("web.open.title"));
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (new FileInfo(path).Length > WebProjectCodec.MaxJsonBytes) { Ui.Warn(Text.Get("web.open.bad")); return; }
            var decoded = WebProjectCodec.DecodeProject(File.ReadAllText(path));
            OpenWebProject(decoded, decoded.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Ui.Warn(ex.Message); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException) { Ui.Warn(Text.Get("web.open.bad")); }
    }

    // ---------- suppression d'un projet en ligne ----------

    private void CloudDelete()
    {
        var client = CloudFor(CloudServerUrl);
        var token = SessionSecret.Unprotect(Settings.CloudToken);
        try
        {
            var list = client.ListProjectsAsync(token).GetAwaiter().GetResult();
            if (list.Count == 0) { Ui.Info(Text.Get("cloud.none")); return; }
            var labels = list.Select(p => Text.Format("cloud.pull.item", p.Name, p.UpdatedAt)).ToList();
            if (ChooseIndex(Text.Get("cloud.delete.title"), Text.Get("cloud.pull.field"), labels) is not { } i) return;
            var chosen = list[i];
            if (!Ui.AskYesNo(Text.Format("cloud.delete.confirm", chosen.Name), warning: true)) return;
            client.DeleteProjectAsync(token, chosen.Id).GetAwaiter().GetResult();
            Log(Text.Format("cloud.delete.done", chosen.Name));
        }
        catch (CloudException ex) { CloudFailed(ex); }
    }
}
