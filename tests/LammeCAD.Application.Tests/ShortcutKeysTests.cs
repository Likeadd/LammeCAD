using System.Text.Json;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Help;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tagging;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;
using static LammeCAD.Application.Tests.TestEnv;

namespace LammeCAD.Application.Tests;

public class ShortcutRulesTests
{
    [Theory]
    [InlineData("ctrl+shift+s", "Ctrl+Shift+S")]
    [InlineData("Shift+Ctrl+Alt+F7", "Ctrl+Alt+Shift+F7")]
    [InlineData("w", "W")]
    [InlineData(" Ctrl + 1 ", "Ctrl+1")]
    [InlineData("Return", "Enter")]
    [InlineData("alt+Return", "Alt+Enter")]
    [InlineData("Ctrl+Next", "Ctrl+PageDown")]
    [InlineData("ctrl+oemcomma", "Ctrl+OemComma")]
    [InlineData("esc", "Escape")]
    public void TryParse_gives_the_canonical_form(string input, string expected)
    {
        ShortcutRules.TryParse(input, out var c).Should().BeTrue();
        c.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+")]
    [InlineData("+A")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+Foo")]
    [InlineData("Hyper+A")]
    [InlineData("A+B")]
    [InlineData("Ctrl++A")]
    [InlineData("F25")]
    public void TryParse_refuses_malformed_input(string? input) => ShortcutRules.TryParse(input, out _).Should().BeFalse();

    [Fact]
    public void TryParse_refuses_an_oversized_string_without_parsing_it() =>
        ShortcutRules.TryParse(new string('A', 5000), out _).Should().BeFalse();

    [Theory]
    [InlineData("W", true)]
    [InlineData("Shift+R", true)]
    [InlineData("5", true)]
    [InlineData("OemComma", true)]
    [InlineData("Space", true)]
    [InlineData("Ctrl+W", false)]
    [InlineData("Alt+1", false)]
    [InlineData("F7", false)]
    [InlineData("Enter", false)]
    [InlineData("Escape", false)]
    [InlineData("Delete", false)]
    public void Bare_keys_are_the_typing_keys_without_ctrl_or_alt(string s, bool bare) => ShortcutRules.IsBare(s).Should().Be(bare);

    [Fact]
    public void Escape_and_AltF4_are_reserved_except_for_their_own_command()
    {
        ShortcutRules.ReservedReason("Escape", "draw.select").Should().BeNull();
        ShortcutRules.ReservedReason("Escape", "draw.wire").Should().NotBeNull();
        ShortcutRules.ReservedReason("Alt+F4", "file.exit").Should().BeNull();
        ShortcutRules.ReservedReason("Alt+F4", "draw.wire").Should().NotBeNull();
        ShortcutRules.ReservedReason("W", "draw.wire").Should().BeNull();
    }
}

public class RegistryShortcutEditingTests
{
    private static CommandRegistry Make()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        r.Register(new CommandDef("draw.wire", "Fil", "Insertion", "F-04", "W", IsTool: true), _ => { });
        r.Register(new CommandDef("draw.text", "Texte", "Insertion", "F-02", "T", IsTool: true), _ => { });
        r.Register(new CommandDef("draw.select", "Sélection", "Édition", "F-02", "Escape", IsTool: true), _ => { });
        r.Register(new CommandDef("file.exit", "Quitter", "Fichier", "F-01", "Alt+F4"), _ => { });
        r.Register(new CommandDef("tools.free", "Libre", "Outils", "F-01"), _ => { });
        return r;
    }

    [Fact]
    public void Check_reports_ok_conflict_reserved_and_invalid_without_changing_anything()
    {
        var r = Make();
        r.CheckShortcut("tools.free", "q").Status.Should().Be(ShortcutCheckStatus.Ok);
        var conflict = r.CheckShortcut("tools.free", "w");
        conflict.Status.Should().Be(ShortcutCheckStatus.Conflict);
        conflict.Conflict.Should().Be("draw.wire");
        var universal = r.CheckShortcut("tools.free", "ctrl+s");
        universal.Status.Should().Be(ShortcutCheckStatus.Protected, "Ctrl+S est protégé");
        universal.Conflict.Should().Be("file.save");
        r.CheckShortcut("tools.free", "Escape").Status.Should().Be(ShortcutCheckStatus.Reserved);
        r.CheckShortcut("tools.free", "Alt+F4").Status.Should().Be(ShortcutCheckStatus.Reserved);
        r.CheckShortcut("tools.free", "Ctrl+Nope").Status.Should().Be(ShortcutCheckStatus.Invalid);
        r.CheckShortcut("tools.free", "").Status.Should().Be(ShortcutCheckStatus.Ok, "vide = retrait");
        r.Overrides.Should().BeEmpty();
        r.ShortcutOf("file.save").Should().Be("Ctrl+S");
    }

    [Fact]
    public void Assign_refuses_a_conflict_unless_asked_to_replace_and_then_the_other_command_loses_its_key()
    {
        var r = Make();
        r.Assign("tools.free", "W").Status.Should().Be(ShortcutCheckStatus.Conflict);
        r.ShortcutOf("tools.free").Should().BeNull();
        r.ShortcutOf("draw.wire").Should().Be("W");

        var done = r.Assign("tools.free", "W", replaceConflict: true);
        done.Status.Should().Be(ShortcutCheckStatus.Ok);
        r.ShortcutOf("tools.free").Should().Be("W");
        r.ShortcutOf("draw.wire").Should().BeNull();
        r.CommandFor("w").Should().Be("tools.free");
    }

    [Fact]
    public void Assign_a_default_shortcut_removes_the_override_and_reset_restores_the_default()
    {
        var r = Make();
        r.Assign("draw.wire", "Q").Status.Should().Be(ShortcutCheckStatus.Ok);
        r.IsCustomized("draw.wire").Should().BeTrue();
        r.Assign("draw.wire", "w").Status.Should().Be(ShortcutCheckStatus.Ok);
        r.IsCustomized("draw.wire").Should().BeFalse("la valeur d'origine ne s'enregistre pas");

        r.Assign("draw.wire", "Q");
        r.ResetShortcut("draw.wire");
        r.ShortcutOf("draw.wire").Should().Be("W");
        r.DefaultShortcutOf("draw.wire").Should().Be("W");
    }

    [Fact]
    public void Assign_an_empty_shortcut_removes_it_and_a_removed_default_key_becomes_free()
    {
        var r = Make();
        r.Assign("draw.wire", "").Status.Should().Be(ShortcutCheckStatus.Ok);
        r.ShortcutOf("draw.wire").Should().BeNull();
        r.IsCustomized("draw.wire").Should().BeTrue();
        r.Assign("tools.free", "W").Status.Should().Be(ShortcutCheckStatus.Ok, "la touche n'est plus prise");
    }

    [Fact]
    public void Assign_notifies_once_and_never_throws_for_an_unknown_command_check()
    {
        var r = Make();
        int changed = 0;
        r.Changed += (_, _) => changed++;
        r.Assign("tools.free", "Q");
        changed.Should().Be(1);
        r.Invoking(x => x.CheckShortcut("nope", "Q")).Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void Reset_all_clears_every_override()
    {
        var r = Make();
        r.Assign("draw.wire", "Q");
        r.Assign("tools.free", "J");
        r.ResetShortcuts();
        r.Overrides.Should().BeEmpty();
    }

    // ---------- import hostile ----------

    [Fact]
    public void Import_applies_valid_entries_and_reports_unknown_invalid_and_conflicting_ones()
    {
        var r = Make();
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["tools.free"] = "ctrl+j",                 // valide, forme canonique enregistrée
            ["ghost.cmd"] = "Q",                       // commande inconnue
            ["draw.text"] = "Ctrl+Nope",               // raccourci mal formé
            ["draw.wire"] = "Ctrl+S",                  // raccourci protégé de file.save
        });
        var result = r.ImportProfile(json);
        result.Unknown.Should().Equal("ghost.cmd");
        result.Invalid.Should().Equal("draw.text");
        result.Protected.Should().Equal("draw.wire");
        result.Applied.Should().Equal("tools.free");
        result.Conflicts.Should().BeEmpty();
        r.ShortcutOf("tools.free").Should().Be("Ctrl+J");
        r.ShortcutOf("draw.wire").Should().Be("W", "l'entrée refusée n'est pas appliquée");
        r.ShortcutOf("draw.text").Should().Be("T");
    }

    /// <summary>Revue P19 I3 : une entrée refusée garde son raccourci actuel ; une autre entrée ne peut pas le reprendre (jamais deux commandes sur Ctrl+C).</summary>
    [Theory]
    [InlineData("{\"edit.copy\":42,\"edit.delete\":\"Ctrl+C\"}")]
    [InlineData("{\"edit.copy\":\"Ctrl+S\",\"edit.delete\":\"Ctrl+C\"}")]
    [InlineData("{\"edit.copy\":\"Escape\",\"edit.delete\":\"Ctrl+C\"}")]
    [InlineData("{\"edit.copy\":\"\",\"edit.delete\":\"Ctrl+C\"}")]
    public void A_refused_entry_never_frees_its_shortcut_for_another_entry(string json)
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("edit.copy", "Copier", "Édition", "F-02", "Ctrl+C"), _ => { });
        r.Register(new CommandDef("edit.delete", "Supprimer", "Édition", "F-02", "Delete"), _ => { });
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        var result = r.ImportProfile(json);
        result.Applied.Should().BeEmpty();
        result.Refused.Should().Contain("edit.copy").And.Contain("edit.delete");
        r.ShortcutOf("edit.copy").Should().Be("Ctrl+C");
        r.ShortcutOf("edit.delete").Should().Be("Delete");
        r.CommandFor("Ctrl+C").Should().Be("edit.copy");
        r.Overrides.Should().BeEmpty();
    }

    /// <summary>Revue P19 I3 : un candidat refusé pour conflit garde son raccourci, qu'un autre candidat ne peut plus prendre (point fixe).</summary>
    [Fact]
    public void A_conflicting_entry_keeps_its_key_and_the_chain_is_refused_too()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("a.one", "Un", "Outils", "F-01", "F5"), _ => { });
        r.Register(new CommandDef("b.two", "Deux", "Outils", "F-01", "F6"), _ => { });
        r.Register(new CommandDef("c.three", "Trois", "Outils", "F-01", "F7"), _ => { });
        // a.one veut F7 (tenu par c.three, non importé) : conflit, a.one garde F5 ; b.two voulait F5 : conflit à son tour
        var result = r.ImportProfile("{\"a.one\":\"F7\",\"b.two\":\"F5\"}");
        result.Conflicts.Should().Equal("a.one", "b.two");
        result.Applied.Should().BeEmpty();
        (r.ShortcutOf("a.one"), r.ShortcutOf("b.two"), r.ShortcutOf("c.three")).Should().Be(("F5", "F6", "F7"));
        ShortcutImportReport(result).Should().Contain("a.one").And.Contain("b.two");
        // entrée refusée (valeur non textuelle) : son raccourci F5 n'est pas libéré
        var refused = r.ImportProfile("{\"a.one\":42,\"b.two\":\"F5\"}");
        refused.Invalid.Should().Equal("a.one");
        refused.Conflicts.Should().Equal("b.two");
        r.CommandFor("F5").Should().Be("a.one");
    }

    private static string ShortcutImportReport(ShortcutImportResult r) => string.Join(",", r.Refused.Concat(r.Conflicts));

    /// <summary>Revue P19 I4 : les raccourcis universels ne changent jamais par import ; dans l'éditeur, seulement avec confirmation.</summary>
    [Fact]
    public void Universal_shortcuts_are_protected_from_import_and_need_confirmation_in_the_editor()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("edit.copy", "Copier", "Édition", "F-02", "Ctrl+C"), _ => { });
        r.Register(new CommandDef("edit.paste", "Coller", "Édition", "F-02", "Ctrl+V"), _ => { });
        r.Register(new CommandDef("edit.delete", "Supprimer", "Édition", "F-02", "Delete"), _ => { });
        r.Register(new CommandDef("file.exit", "Quitter", "Fichier", "F-01", "Alt+F4"), _ => { });
        var a = r.ImportProfile("{\"edit.copy\":\"\",\"edit.delete\":\"Ctrl+C\"}");
        a.Protected.Should().Equal("edit.copy", "edit.delete");
        var b = r.ImportProfile("{\"edit.paste\":\"\",\"file.exit\":\"Ctrl+V\"}");
        b.Protected.Should().Equal("edit.paste", "file.exit");
        r.Overrides.Should().BeEmpty();
        r.CommandFor("Ctrl+C").Should().Be("edit.copy");
        r.CommandFor("Ctrl+V").Should().Be("edit.paste");

        var check = r.Assign("edit.delete", "Ctrl+C");
        check.Status.Should().Be(ShortcutCheckStatus.Protected);
        check.Conflict.Should().Be("edit.copy");
        r.Overrides.Should().BeEmpty("rien sans confirmation");
        r.Assign("edit.copy", "").Status.Should().Be(ShortcutCheckStatus.Protected);
        r.Assign("edit.delete", "Ctrl+C", confirmProtected: true).Status.Should().Be(ShortcutCheckStatus.Ok);
        r.CommandFor("Ctrl+C").Should().Be("edit.delete");
        r.ShortcutOf("edit.copy").Should().BeNull("confirmé : l'autre commande perd la touche");
    }

    /// <summary>Revue P19 M2/M3 : alias d'une même touche (Oem1 = OemSemicolon, Return, Esc, Del, Control) normalisés à l'identique.</summary>
    [Theory]
    [InlineData("Oem1", "OemSemicolon")]
    [InlineData("Ctrl+Oem2", "Ctrl+OemQuestion")]
    [InlineData("Return", "Enter")]
    [InlineData("Esc", "Escape")]
    [InlineData("Del", "Delete")]
    [InlineData("Control+K", "Ctrl+K")]
    [InlineData("Backspace", "Back")]
    public void Key_aliases_normalize_to_the_same_shortcut(string a, string b) =>
        CommandRegistry.Normalize(a).Should().Be(CommandRegistry.Normalize(b));

    [Fact]
    public void Two_aliases_of_one_key_in_a_profile_are_a_conflict()
    {
        var r = Make();
        var result = r.ImportProfile("{\"draw.text\":\"Oem1\",\"tools.free\":\"OemSemicolon\"}");
        result.Applied.Should().Equal("draw.text");
        result.Conflicts.Should().Equal("tools.free");
    }

    /// <summary>Revue P19 M4 : R et M restent les touches de rotation et de miroir pendant la pose : les affecter ailleurs est un conflit.</summary>
    [Fact]
    public void Tool_keys_R_and_M_are_part_of_the_conflict_check()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("edit.rotate", "Pivoter", "Édition", "F-05", null), _ => { });
        r.Register(new CommandDef("edit.mirror", "Miroir", "Édition", "F-05", null), _ => { });
        r.Register(new CommandDef("tools.free", "Libre", "Outils", "F-01"), _ => { });
        var c = r.CheckShortcut("tools.free", "R");
        c.Status.Should().Be(ShortcutCheckStatus.Conflict);
        c.Conflict.Should().Be("edit.rotate");
        r.ImportProfile("{\"tools.free\":\"M\"}").Conflicts.Should().Equal("tools.free");
        r.CheckShortcut("edit.rotate", "R").Status.Should().Be(ShortcutCheckStatus.Ok);
    }

    [Fact]
    public void Import_ignores_null_and_non_string_values_instead_of_crashing()
    {
        var r = Make();
        var result = r.ImportProfile("{\"draw.wire\":null,\"draw.text\":42,\"tools.free\":[\"Q\"],\"file.save\":{\"a\":1},\"file.exit\":true}");
        result.Applied.Should().BeEmpty();
        result.Invalid.Should().BeEquivalentTo("draw.wire", "draw.text", "tools.free", "file.save", "file.exit");
        r.Overrides.Should().BeEmpty();
    }

    [Fact]
    public void Import_refuses_reserved_keys_and_keeps_the_first_of_two_entries_claiming_the_same_key()
    {
        var r = Make();
        var result = r.ImportProfile("{\"tools.free\":\"Escape\",\"draw.text\":\"Q\",\"draw.wire\":\"q\"}");
        result.Invalid.Should().Equal("tools.free");
        result.Applied.Should().Equal("draw.text");        // ordre des identifiants : draw.text avant draw.wire
        result.Conflicts.Should().Equal("draw.wire");
    }

    [Fact]
    public void Import_swapping_two_keys_is_not_a_conflict_because_both_commands_are_in_the_profile()
    {
        var r = Make();
        var result = r.ImportProfile("{\"draw.wire\":\"T\",\"draw.text\":\"W\"}");
        result.Applied.Should().BeEquivalentTo("draw.wire", "draw.text");
        r.ShortcutOf("draw.wire").Should().Be("T");
        r.ShortcutOf("draw.text").Should().Be("W");
    }

    [Fact]
    public void Import_empty_value_removes_the_shortcut()
    {
        var r = Make();
        r.ImportProfile("{\"draw.wire\":\"\"}").Applied.Should().Equal("draw.wire");
        r.ShortcutOf("draw.wire").Should().BeNull();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("\"texte\"")]
    [InlineData("42")]
    [InlineData("")]
    [InlineData("{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":{\"f\":{\"g\":{\"h\":{\"i\":1}}}}}}}}}")]
    public void Import_of_something_that_is_not_a_flat_profile_throws_JsonException_and_changes_nothing(string json)
    {
        var r = Make();
        r.Invoking(x => x.ImportProfile(json)).Should().Throw<JsonException>();
        r.Overrides.Should().BeEmpty();
    }

    [Fact]
    public void Import_refuses_an_oversized_profile()
    {
        var r = Make();
        var big = "{\"draw.wire\":\"" + new string('x', CommandRegistry.MaxProfileChars) + "\"}";
        r.Invoking(x => x.ImportProfile(big)).Should().Throw<JsonException>();
        r.Overrides.Should().BeEmpty();
    }

    [Fact]
    public void Import_truncates_long_unknown_ids_in_the_report_and_survives_many_entries()
    {
        var r = Make();
        var entries = Enumerable.Range(0, 5000).Select(i => $"\"x.{i}\":\"Q\"");
        var result = r.ImportProfile("{" + string.Join(',', entries) + ",\"" + new string('k', 500) + "\":\"Z\"}");
        result.Applied.Should().BeEmpty();
        result.Unknown.Should().HaveCount(5001);
        result.Unknown.Should().OnlyContain(s => s.Length <= 64);
    }

    [Fact]
    public void Legacy_import_returns_the_unknown_ids()
    {
        var r = Make();
        r.ImportShortcutProfile("{\"tools.free\":\"J\",\"nope\":\"K\"}").Should().Equal("nope");
        r.ShortcutOf("tools.free").Should().Be("J");
    }

    [Fact]
    public void LoadOverrides_restores_saved_choices_silently_even_when_they_clash_and_skips_null_or_unknown()
    {
        var r = Make();
        int changed = 0;
        r.Changed += (_, _) => changed++;
        r.LoadOverrides(new Dictionary<string, string?> { ["tools.free"] = "W", ["ghost"] = "Q", ["draw.text"] = null }.AsEnumerable());
        changed.Should().Be(0);
        r.CommandFor("W").Should().Be("tools.free", "la redéfinition de l'utilisateur l'emporte");
        r.ShortcutOf("draw.text").Should().Be("T");
    }

    [Fact]
    public void Profile_round_trips_through_export_and_import()
    {
        var a = Make();
        a.Assign("draw.wire", "Q");
        a.Assign("tools.free", "");
        var b = Make();
        var result = b.ImportProfile(a.ExportShortcutProfile());
        result.Conflicts.Should().BeEmpty();
        b.ShortcutOf("draw.wire").Should().Be("Q");
        b.ShortcutOf("tools.free").Should().BeNull();
    }
}

public class ShortcutSheetTests
{
    [Fact]
    public void Sheet_lists_effective_shortcuts_grouped_by_menu_and_follows_overrides()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDef("draw.wire", "Fil", "Insertion", "F-04", "W"), _ => { });
        r.Register(new CommandDef("draw.text", "Texte", "Insertion", "F-02", "T"), _ => { });
        r.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01", "Ctrl+S"), _ => { });
        r.Register(new CommandDef("tools.free", "Libre", "Outils", "F-01"), _ => { });
        r.Assign("draw.wire", "Q");
        r.Assign("file.save", "").Status.Should().Be(ShortcutCheckStatus.Protected, "retirer Ctrl+S demande une confirmation");
        r.Assign("file.save", "", confirmProtected: true).Status.Should().Be(ShortcutCheckStatus.Ok);
        using var culture = Text.Use(Text.French);
        var sheet = ShortcutsDoc.Sheet(r, Text.French);
        sheet.SelectMany(g => g.Entries).Select(e => (e.Id, e.Shortcut)).Should().BeEquivalentTo(new[] { ("draw.wire", "Q"), ("draw.text", "T") });
        sheet.Should().HaveCount(1, "un menu sans raccourci n'apparaît pas");
    }
}

public class WireDefaultsTests
{
    [Fact]
    public void A_drawn_wire_gets_the_default_color_of_the_context_and_empty_by_default()
    {
        var t = new TestEnv();
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 40, 10); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single().Color.Should().BeEmpty();

        t.Ctx.DefaultWireColor = "BU";
        Click(tool, 10, 50); Click(tool, 40, 50); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single(w => w.Points[0].Y == 50).Color.Should().Be("BU");
    }

    [Fact]
    public void Auto_numbering_numbers_the_wire_in_a_second_undoable_transaction()
    {
        var t = new TestEnv();
        t.Ctx.Tagging = new TaggingService(t.Doc, t.Catalog);
        t.Ctx.AutoNumberWires = true;
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 40, 10); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single().Number.Should().NotBeNullOrEmpty();
        t.Doc.UndoName.Should().Be("Numérotation des fils");
        t.Doc.Undo();
        t.Of<Wire>().Single().Number.Should().BeNullOrEmpty();
        t.Doc.UndoName.Should().Be("Fil");
    }

    [Fact]
    public void Without_auto_numbering_the_wire_stays_unnumbered()
    {
        var t = new TestEnv();
        t.Ctx.Tagging = new TaggingService(t.Doc, t.Catalog);
        var tool = new WireTool(t.Ctx);
        Click(tool, 10, 10); Click(tool, 40, 10); tool.KeyDown(ToolKey.Enter);
        t.Of<Wire>().Single().Number.Should().BeNullOrEmpty();
    }
}
