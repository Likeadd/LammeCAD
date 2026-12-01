using FluentAssertions;
using LammeCAD.Application.Commands;
using Xunit;

namespace LammeCAD.Application.Tests;

public class CommandRegistryTests
{
    private static CommandRegistry Make()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        r.Register(new CommandDef("edit.undo", "Annuler", "Édition", "F-02", "Ctrl+Z"), _ => { });
        r.Register(new CommandDef("draw.wire", "Fil", "Dessin", "F-03", "W", IsTool: true), _ => { });
        return r;
    }

    [Fact]
    public void Overridden_shortcut_keeps_the_typed_form_for_display_and_still_matches_any_spelling()
    {
        var r = Make();
        r.SetShortcut("draw.wire", "Ctrl+Shift+W");
        r.ShortcutOf("draw.wire").Should().Be("Ctrl+Shift+W");
        r.CommandFor("shift+ctrl+w").Should().Be("draw.wire");
        r.ImportShortcutProfile("{\"draw.wire\":\"alt+z\"}");
        r.ShortcutOf("draw.wire").Should().Be("Alt+Z");
        r.ImportProfile("{\"edit.undo\":\"Alt+Y\"}").Protected.Should().Equal("edit.undo");
        r.ShortcutOf("edit.undo").Should().Be("Ctrl+Z", "raccourci universel protégé");
    }

    [Fact]
    public void A_user_override_wins_over_a_default_shortcut_then_the_lowest_id()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("tools.search", "Rechercher", "Outils", "F-17", "Ctrl+K"), _ => { });
        r.Register(new CommandDef("zz.other", "Autre", "Outils", "F-17"), _ => { });
        r.Register(new CommandDef("b.two", "Deux", "Outils", "F-17", "Ctrl+J"), _ => { });
        r.Register(new CommandDef("a.one", "Un", "Outils", "F-17", "Ctrl+J"), _ => { });
        r.CommandFor("Ctrl+J").Should().Be("a.one", "défauts en conflit : ordre d'identifiant");
        r.CommandFor("Ctrl+K").Should().Be("tools.search");
        r.SetShortcut("zz.other", "Ctrl+K").Should().Be("tools.search");
        r.CommandFor("Ctrl+K").Should().Be("zz.other", "la surcharge utilisateur l'emporte sur le défaut");
    }

    [Fact]
    public void Executed_is_raised_after_a_command_ran_and_not_when_it_is_refused()
    {
        var r = new CommandRegistry();
        var log = new List<string>();
        bool allowed = false;
        r.Register(new CommandDef("a.b", "AB", "M", "F"), _ => log.Add("run"), _ => allowed);
        r.Executed += id => log.Add("executed " + id);
        r.Execute("a.b");
        log.Should().BeEmpty();
        allowed = true;
        r.Execute("a.b");
        log.Should().Equal("run", "executed a.b");
    }

    [Fact]
    public void Register_find_execute_and_can_execute()
    {
        var r = new CommandRegistry();
        object? got = null;
        bool allowed = false;
        r.Register(new CommandDef("a.b", "AB", "M", "F"), p => got = p, _ => allowed);
        r.Find("a.b")!.Title.Should().Be("AB");
        r.Find("x").Should().BeNull();
        r.Execute("a.b", 1).Should().BeFalse();
        r.CanExecute("a.b").Should().BeFalse();
        allowed = true;
        r.Execute("a.b", 42).Should().BeTrue();
        got.Should().Be(42);
        r.Execute("inconnu").Should().BeFalse();
        r.CanExecute("inconnu").Should().BeFalse();
    }

    [Fact]
    public void Duplicate_and_invalid_ids_are_rejected()
    {
        var r = Make();
        r.Invoking(x => x.Register(new CommandDef("file.save", "Autre", "Fichier", "F"), _ => { })).Should().Throw<InvalidOperationException>();
        foreach (var bad in new[] { "", " ", "File.Save", "file save" })
            r.Invoking(x => x.Register(new CommandDef(bad, "t", "m", "f"), _ => { })).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Changed_event_fires_on_register_and_shortcut_change()
    {
        var r = Make();
        int n = 0;
        r.Changed += (_, _) => n++;
        r.Register(new CommandDef("x.y", "XY", "M", "F"), _ => { });
        r.SetShortcut("x.y", "Ctrl+Y");
        n.Should().Be(2);
    }

    [Fact]
    public void Shortcuts_default_override_remove_and_lookup_are_normalized()
    {
        var r = Make();
        r.ShortcutOf("file.save").Should().Be("Ctrl+S");
        r.CommandFor("ctrl+s").Should().Be("file.save");
        r.SetShortcut("file.save", "Shift+Ctrl+S").Should().BeNull();
        r.CommandFor("Ctrl+Shift+S").Should().Be("file.save");
        r.CommandFor("Ctrl+S").Should().BeNull();
        r.SetShortcut("file.save", "").Should().BeNull();
        r.ShortcutOf("file.save").Should().BeNull();
        r.ResetShortcuts();
        r.ShortcutOf("file.save").Should().Be("Ctrl+S");
        r.Invoking(x => x.SetShortcut("nope", "A")).Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void Conflicting_shortcut_is_reported()
    {
        var r = Make();
        r.SetShortcut("edit.undo", "ctrl+s").Should().Be("file.save");
        r.SetShortcut("edit.undo", "Ctrl+Z").Should().BeNull();
    }

    [Fact]
    public void Profile_export_import_roundtrip_ignores_unknown()
    {
        var a = Make();
        a.SetShortcut("file.save", "Ctrl+Alt+S");
        a.SetShortcut("draw.wire", null);
        var json = a.ExportShortcutProfile();
        var b = Make();
        var rb = b.ImportProfile(json);
        rb.Unknown.Should().BeEmpty();
        rb.Protected.Should().Equal(new[] { "file.save" }, "Ctrl+S est un raccourci universel protégé : un import ne le retire pas");
        b.ShortcutOf("file.save").Should().Be("Ctrl+S");
        b.ShortcutOf("draw.wire").Should().BeNull();
        b.ShortcutOf("edit.undo").Should().Be("Ctrl+Z");
        var d = Make();
        d.SetShortcut("draw.wire", "Ctrl+Alt+W");
        var wire = d.ExportShortcutProfile();
        b.ImportShortcutProfile(wire).Should().BeEmpty();
        b.ShortcutOf("draw.wire").Should().Be("Ctrl+Alt+W");

        var c = new CommandRegistry();
        c.Register(new CommandDef("file.save", "S", "F", "F"), _ => { });
        c.ImportShortcutProfile(json).Should().BeEquivalentTo("draw.wire");
        c.ShortcutOf("file.save").Should().Be("Ctrl+Alt+S");
    }

    [Fact]
    public void Search_requires_all_words_and_ranks_prefix_first()
    {
        var r = Make();
        r.Search("fil").Select(d => d.Id).Should().Equal("draw.wire", "file.save");
        r.Search("edit undo").Should().ContainSingle().Which.Id.Should().Be("edit.undo");
        r.Search("dessin fil").Should().ContainSingle();
        r.Search("zzz").Should().BeEmpty();
        r.Search("").Should().HaveCount(3);
        r.Search("", max: 2).Should().HaveCount(2);
        r.All.Select(d => d.Menu).Should().BeInAscendingOrder(StringComparer.Ordinal);
    }
}
