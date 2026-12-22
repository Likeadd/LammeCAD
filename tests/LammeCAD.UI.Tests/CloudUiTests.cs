using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Cloud;
using LammeCAD.Infrastructure.Settings;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Compte en ligne (serveur de développement) : connexion, envoi du folio actif, ouverture et suppression de projets partagés.</summary>
public class CloudUiTests
{
    private static readonly string[] CommandIds = { "cloud.signin", "cloud.signout", "cloud.push", "cloud.pull", "cloud.delete" };

    /// <summary>Faux serveur des comptes en mémoire : mêmes routes et mêmes réponses que web/server/dev-server.mjs.</summary>
    private sealed class FakeCloud : HttpMessageHandler
    {
        public string Email { get; set; } = "dev@example.com";
        public string Password { get; set; } = "motdepasse1";
        public string Token { get; set; } = "tok-1";
        public bool Expired { get; set; }
        public Dictionary<string, (string Name, string Data)> Projects { get; } = new();
        public List<string> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var method = request.Method.Method;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add($"{method} {path}");
            HttpResponseMessage J(HttpStatusCode code, string json) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            string Info(string id, string name) =>
                $"{{\"id\":\"{id}\",\"name\":{JsonSerializer.Serialize(name)},\"updatedAt\":\"2026-12-19T10:00:00.000Z\"}}";

            if (path == "/api/auth/register" && method == "POST")
            {
                using var doc = JsonDocument.Parse(body);
                var email = doc.RootElement.GetProperty("email").GetString()!;
                if (email == Email) return J(HttpStatusCode.Conflict, "{\"error\":\"email_taken\"}");
                return J(HttpStatusCode.Created, $"{{\"token\":\"{Token}\",\"email\":\"{email}\"}}");
            }
            if (path == "/api/auth/login" && method == "POST")
            {
                using var doc = JsonDocument.Parse(body);
                var email = doc.RootElement.GetProperty("email").GetString();
                var password = doc.RootElement.GetProperty("password").GetString();
                if (email != Email || password != Password) return J(HttpStatusCode.Unauthorized, "{\"error\":\"bad_credentials\"}");
                return J(HttpStatusCode.OK, $"{{\"token\":\"{Token}\",\"email\":\"{Email}\"}}");
            }
            if (Expired || request.Headers.Authorization?.ToString() != "Bearer " + Token) return J(HttpStatusCode.Unauthorized, "{\"error\":\"unauthorized\"}");
            if (path == "/api/auth/logout") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (path == "/api/projects" && method == "GET")
            {
                var items = Projects.Select(kv => Info(kv.Key, kv.Value.Name));
                return J(HttpStatusCode.OK, "{\"projects\":[" + string.Join(",", items) + "]}");
            }
            if (path == "/api/projects" && method == "POST")
            {
                var (name, data) = ReadProject(body);
                var id = Guid.NewGuid().ToString();
                Projects[id] = (name, data);
                return J(HttpStatusCode.Created, Info(id, name));
            }
            var match = Regex.Match(path, @"^/api/projects/([0-9a-f-]{36})$");
            if (match.Success)
            {
                var id = match.Groups[1].Value;
                if (!Projects.ContainsKey(id)) return J(HttpStatusCode.NotFound, "{\"error\":\"not_found\"}");
                if (method == "PUT")
                {
                    var (name, data) = ReadProject(body);
                    Projects[id] = (name, data);
                    return J(HttpStatusCode.OK, Info(id, name));
                }
                if (method == "GET")
                {
                    var info = Info(id, Projects[id].Name);
                    return J(HttpStatusCode.OK, info[..^1] + ",\"data\":" + Projects[id].Data + "}");
                }
                if (method == "DELETE")
                {
                    Projects.Remove(id);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
            }
            return J(HttpStatusCode.NotFound, "{\"error\":\"not_found\"}");
        }

        private static (string Name, string Data) ReadProject(string body)
        {
            using var doc = JsonDocument.Parse(body);
            return (doc.RootElement.GetProperty("name").GetString()!, doc.RootElement.GetProperty("data").GetRawText());
        }
    }

    private static MainViewModel Vm(Rig rig, FakeUi ui, FakeCloud cloud)
    {
        var vm = rig.Vm(ui);
        vm.CloudOverride = new CloudClient("https://dev.local", cloud);
        return vm;
    }

    private static void SignIn(FakeUi ui, MainViewModel vm)
    {
        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("cloud.field.email"), "dev@example.com");
            FakeUi.Fill(fields, Text.Get("cloud.field.password"), "motdepasse1");
        };
        vm.Registry.Execute("cloud.signin");
    }

    private static void Add(MainViewModel vm, params Entity[] entities)
    {
        using var tx = vm.Doc.Begin("scène");
        foreach (var e in entities) tx.Add(e);
        tx.Commit();
    }

    [Fact]
    public void Commands_are_registered_with_french_and_english_titles_and_need_an_account()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in CommandIds)
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
        vm.Registry.CanExecute("cloud.signin").Should().BeTrue();
        vm.Registry.CanExecute("cloud.pull").Should().BeFalse("aucun compte connecté");
        vm.Registry.CanExecute("cloud.push").Should().BeFalse();
        vm.Registry.CanExecute("cloud.signout").Should().BeFalse();
    }

    [Fact]
    public void Sign_in_stores_the_session_and_sign_out_clears_it()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);

        SignIn(ui, vm);

        vm.CloudSignedIn.Should().BeTrue();
        vm.CloudEmail.Should().Be("dev@example.com");
        var stored = AppSettings.Load(rig.Settings).CloudToken;
        stored.Should().StartWith("dpapi:").And.NotContain("tok-1", "le jeton n'est jamais écrit en clair");
        SessionSecret.Unprotect(stored).Should().Be("tok-1");
        SessionSecret.Unprotect("ancien-jeton").Should().Be("ancien-jeton", "jeton en clair d'une version antérieure");
        SessionSecret.Unprotect("dpapi:AAAA").Should().Be("", "réglages copiés d'un autre poste");
        AppSettings.Load(rig.Settings).CloudEmail.Should().Be("dev@example.com");
        vm.Results.Should().Contain(r => r.Contains("dev@example.com"));
        vm.Registry.CanExecute("cloud.pull").Should().BeTrue();
        vm.Registry.CanExecute("cloud.push").Should().BeTrue();

        vm.Registry.Execute("cloud.signout");

        vm.CloudSignedIn.Should().BeFalse();
        AppSettings.Load(rig.Settings).CloudToken.Should().Be("");
        cloud.Calls.Should().Contain("POST /api/auth/logout");
        vm.Registry.CanExecute("cloud.pull").Should().BeFalse();
    }

    [Fact]
    public void Register_creates_the_account_and_bad_credentials_do_not_sign_in()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);

        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("cloud.field.action"), Text.Get("cloud.signin.mode.signup"));
            FakeUi.Fill(fields, Text.Get("cloud.field.email"), "nouveau@example.com");
            FakeUi.Fill(fields, Text.Get("cloud.field.password"), "motdepasse1");
        };
        vm.Registry.Execute("cloud.signin");

        vm.CloudSignedIn.Should().BeTrue();
        vm.CloudEmail.Should().Be("nouveau@example.com");
        cloud.Calls.Should().Contain("POST /api/auth/register");

        vm.Registry.Execute("cloud.signout");
        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("cloud.field.email"), "dev@example.com");
            FakeUi.Fill(fields, Text.Get("cloud.field.password"), "mauvais123");
        };
        vm.Registry.Execute("cloud.signin");

        vm.CloudSignedIn.Should().BeFalse();
        ui.Messages.Last().Should().StartWith("warn:").And.Contain("incorrect");
    }

    [Fact]
    public void Sign_in_form_refuses_bad_addresses_and_short_passwords_without_any_request()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);

        ui.FormEdit = fields =>
        {
            fields.Single(f => f.Label.StartsWith(Text.Get("cloud.field.password"), StringComparison.Ordinal)).Secret.Should().BeTrue("le mot de passe est masqué à l'écran");
            fields.Single(f => f.Label.StartsWith(Text.Get("cloud.field.email"), StringComparison.Ordinal)).Secret.Should().BeFalse();
            FakeUi.Fill(fields, Text.Get("cloud.field.server"), "ftp://mauvais");
            FakeUi.Fill(fields, Text.Get("cloud.field.email"), "dev@example.com");
            FakeUi.Fill(fields, Text.Get("cloud.field.password"), "motdepasse1");
        };
        vm.Registry.Execute("cloud.signin");
        ui.Messages.Last().Should().StartWith("form:");
        vm.CloudSignedIn.Should().BeFalse();

        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, Text.Get("cloud.field.email"), "dev@example.com");
            FakeUi.Fill(fields, Text.Get("cloud.field.password"), "court");
        };
        vm.Registry.Execute("cloud.signin");
        ui.Messages.Last().Should().StartWith("form:");
        cloud.Calls.Should().BeEmpty();
    }

    [Fact]
    public void Push_sends_the_active_folio_and_replaces_a_project_of_the_same_name()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        vm.UseCatalog(RealSymbols.Catalog());
        SignIn(ui, vm);

        var folio = vm.ActiveFolio!.FolioId;
        Add(vm,
            new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 60), Tag = "K1" },
            new Wire { Id = EntityId.New(), FolioId = folio, Points = ValueList.Of(new Point2(10, 10), new Point2(10, 40), new Point2(60, 40)), Number = "W12" },
            new Component { Id = EntityId.New(), Tag = "K1" },
            new GraphicShape { Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Polyline, Points = ValueList.Of(new Point2(0, 0), new Point2(5, 0), new Point2(5, 5)) });

        vm.Registry.Execute("cloud.push", "Atelier");

        cloud.Projects.Should().ContainSingle();
        var saved = cloud.Projects.Values.Single();
        saved.Name.Should().Be("Atelier");
        using (var doc = JsonDocument.Parse(saved.Data))
        {
            var folios = doc.RootElement.GetProperty("folios");
            folios.GetArrayLength().Should().Be(1);
            var entities = folios[0].GetProperty("entities");
            entities.GetArrayLength().Should().Be(2, "le composant et la polyligne ne sont pas représentables en ligne");
            entities.EnumerateArray().Should().Contain(e => e.GetProperty("kind").GetString() == "symbol" && e.GetProperty("symbolKey").GetString() == RealSymbols.Coil);
            entities.EnumerateArray().Should().Contain(e => e.GetProperty("kind").GetString() == "wire" && e.GetProperty("number").GetString() == "W12");
        }
        vm.Results.Should().Contain(r => r.Contains("Atelier"));
        vm.Results.Should().Contain(r => r.Contains("2"));

        var second = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = RealSymbols.ContactNo, Position = new Point2(120, 60), Tag = "K1" };
        Add(vm, second);
        vm.Registry.Execute("cloud.push", "Atelier");

        cloud.Projects.Should().ContainSingle("un projet du même nom est remplacé, pas dupliqué");
        cloud.Calls.Should().Contain(c => c.StartsWith("PUT /api/projects/"));
        cloud.Projects.Values.Single().Data.Should().Contain(RealSymbols.ContactNo);
    }

    [Fact]
    public void Pull_opens_the_online_project_as_a_new_unsaved_project()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        SignIn(ui, vm);
        var id = Guid.NewGuid().ToString();
        cloud.Projects[id] = ("Partagé", """
        {"name":"Partagé","entities":[
          {"id":"a","kind":"symbol","symbolKey":"iec.coil.contactor","x":50,"y":60,"rotation":90,"mirror":false,"tag":"K1","z":0},
          {"id":"b","kind":"shape","shape":"circle","points":[{"x":100,"y":100}],"radius":10,"z":1},
          {"id":"c","kind":"inconnu","x":1}
        ]}
        """);
        ui.FormEdit = _ => { };

        vm.Registry.Execute("cloud.pull");

        vm.Doc.Info!.Name.Should().Be("Partagé");
        vm.CurrentPath.Should().BeNull("projet non enregistré sur disque");
        vm.IsModified.Should().BeTrue();
        var entities = vm.Doc.EntitiesOf(vm.ActiveFolio!.FolioId).ToList();
        entities.OfType<SymbolInstance>().Single().Rotation.Should().Be(Rotation90.R90);
        entities.OfType<GraphicShape>().Single().Radius.Should().Be(10);
        vm.Results.Should().Contain(r => r.Contains("Partagé"));
        cloud.Calls.Should().Contain("GET /api/projects/" + id);
    }

    [Fact]
    public void Push_and_pull_keep_every_folio_of_the_project()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        vm.UseCatalog(RealSymbols.Catalog());
        SignIn(ui, vm);

        var first = vm.ActiveFolio!.FolioId;
        Add(vm, new SymbolInstance { Id = EntityId.New(), FolioId = first, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 60), Tag = "K1" });
        using (var tx = vm.Doc.Begin("second folio"))
        {
            tx.Add(new Folio { Id = EntityId.New(), Name = "Puissance", Number = 2 });
            tx.Commit();
        }
        var second = vm.Doc.Entities.OfType<Folio>().Single(f => f.Name == "Puissance").Id;
        Add(vm, new SymbolInstance { Id = EntityId.New(), FolioId = second, SymbolKey = RealSymbols.ContactNo, Position = new Point2(120, 60), Tag = "K1" });

        vm.Registry.Execute("cloud.push", "Deux folios");

        using (var pushed = JsonDocument.Parse(cloud.Projects.Values.Single().Data))
        {
            var folios = pushed.RootElement.GetProperty("folios");
            folios.GetArrayLength().Should().Be(2);
            folios[1].GetProperty("name").GetString().Should().Be("Puissance");
            folios[1].GetProperty("entities").GetArrayLength().Should().Be(1);
        }

        ui.FormEdit = _ => { };
        ui.YesNoCancel = false;
        vm.Registry.Execute("cloud.pull");

        var pulled = vm.Doc.Entities.OfType<Folio>().OrderBy(f => f.Number).ToList();
        pulled.Should().HaveCount(2);
        pulled[1].Name.Should().Be("Puissance");
        vm.Doc.EntitiesOf(pulled[0].Id).OfType<SymbolInstance>().Single().SymbolKey.Should().Be(RealSymbols.Coil);
        vm.Doc.EntitiesOf(pulled[1].Id).OfType<SymbolInstance>().Single().SymbolKey.Should().Be(RealSymbols.ContactNo);
    }

    [Fact]
    public void Pull_asks_before_replacing_a_modified_project_and_cancel_keeps_it()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        SignIn(ui, vm);
        var id = Guid.NewGuid().ToString();
        cloud.Projects[id] = ("Partagé", "{\"name\":\"Partagé\",\"entities\":[]}");
        Add(vm, new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(50, 50) });
        vm.IsModified.Should().BeTrue();
        ui.FormEdit = _ => { };
        ui.YesNoCancel = null;

        vm.Registry.Execute("cloud.pull");

        vm.Doc.Info!.Name.Should().NotBe("Partagé");
        vm.Doc.EntitiesOf(vm.ActiveFolio.FolioId).Should().ContainSingle("projet courant inchangé");
    }

    [Fact]
    public void Delete_asks_confirmation_and_removes_the_project_from_the_server()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        SignIn(ui, vm);
        var id = Guid.NewGuid().ToString();
        cloud.Projects[id] = ("À supprimer", "{\"name\":\"À supprimer\",\"entities\":[]}");
        ui.FormEdit = _ => { };

        ui.YesNo = false;
        vm.Registry.Execute("cloud.delete");
        cloud.Projects.Should().ContainKey(id, "refus : rien n'est supprimé");

        ui.YesNo = true;
        vm.Registry.Execute("cloud.delete");
        cloud.Projects.Should().BeEmpty();
        cloud.Calls.Should().Contain("DELETE /api/projects/" + id);
        vm.Results.Should().Contain(r => r.Contains("À supprimer"));
    }

    [Fact]
    public void Expired_or_revoked_session_is_cleared_and_reported()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var cloud = new FakeCloud();
        var vm = Vm(rig, ui, cloud);
        SignIn(ui, vm);
        cloud.Expired = true;

        vm.Registry.Execute("cloud.pull");

        vm.CloudSignedIn.Should().BeFalse();
        AppSettings.Load(rig.Settings).CloudToken.Should().Be("");
        ui.Messages.Last().Should().StartWith("warn:").And.Contain("expirée");
    }

    [Fact]
    public void Workshop_file_opens_without_an_account_with_its_title_block_and_cables()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, new FakeCloud());
        var path = Path.Combine(rig.Root, "pompe.lammecad.json");
        File.WriteAllText(path, """
            { "name": "Pompe", "info": { "client": "ACME", "revision": "B" },
              "entities": [ { "id": "a", "kind": "wire", "points": [{"x":10,"y":10},{"x":10,"y":40}], "cable": "W1", "section": "2,5", "z": 0 } ] }
            """);

        vm.Registry.Execute("file.open.web", path);

        vm.Doc.Info!.Client.Should().Be("ACME");
        vm.Doc.Entities.OfType<Folio>().Single().Revision.Should().Be("B");
        vm.Doc.Entities.OfType<Cable>().Single().Tag.Should().Be("W1");

        File.WriteAllText(path, "pas un projet");
        vm.Registry.Execute("file.open.web", path);
        vm.Doc.Info!.Name.Should().Be("Pompe", "fichier illisible : projet courant inchangé");
        ui.Messages.Last().Should().StartWith("warn:");
    }
}
