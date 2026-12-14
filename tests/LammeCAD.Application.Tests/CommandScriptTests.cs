using FluentAssertions;
using LammeCAD.Application.Commands;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Enregistrement de commandes : seules les commandes de premier niveau ; paramètres simples gardés ; fichier non fiable validé.</summary>
public class CommandScriptTests
{
    private sealed record Complex(int X);

    private static (CommandRegistry R, List<string> Log) Registry()
    {
        var r = new CommandRegistry();
        var log = new List<string>();
        r.Register(new CommandDef("a.text", "A", "M", "F"), p => log.Add("a:" + p));
        r.Register(new CommandDef("b.nested", "B", "M", "F"), _ => { log.Add("b"); r.Execute("a.text", "depuis b"); });
        r.Register(new CommandDef("c.never", "C", "M", "F"), _ => log.Add("c"), _ => false);
        r.Register(new CommandDef("macro.record", "R", "M", "F"), _ => { });
        return (r, log);
    }

    [Fact]
    public void Only_top_level_successful_commands_are_recorded_with_their_simple_parameter()
    {
        var (r, _) = Registry();
        var rec = new CommandRecorder(r);
        r.Execute("a.text", "avant");
        rec.Start();
        r.Execute("macro.record");
        r.Execute("a.text", "x");
        r.Execute("b.nested");                 // a.text lancé par b n'est pas noté
        r.Execute("c.never");                  // non exécutable : rien
        r.Execute("a.text", true);
        r.Execute("a.text", 3);
        r.Execute("a.text", 2.5);
        r.Execute("a.text", new Complex(1));
        rec.Count.Should().Be(6);
        var s = rec.Stop("essai");
        rec.IsRecording.Should().BeFalse();
        s.Steps.Select(x => (x.Id, x.Parameter, x.Interactive)).Should().Equal(
            ("a.text", (object?)"x", false), ("b.nested", null, false), ("a.text", true, false),
            ("a.text", 3, false), ("a.text", 2.5, false), ("a.text", null, true));
        s.Steps[3].Parameter.Should().BeOfType<int>();
    }

    [Fact]
    public void A_script_round_trips_and_a_hostile_file_is_refused()
    {
        var (r, log) = Registry();
        bool Known(string id) => r.Find(id) != null;
        var script = new CommandScript { Name = "n", Steps = new[] { CommandScript.StepOf("a.text", "é\"x")!, CommandScript.StepOf("a.text", 7)! } };
        var back = CommandScript.Parse(CommandScript.Write(script), Known);
        back.Steps.Select(s => s.Parameter).Should().Equal("é\"x", 7);

        var bad = new Dictionary<string, string>
        {
            ["format"] = """{"format":"autre/1","steps":[{"id":"a.text"}]}""",
            ["vide"] = """{"format":"lammecad-commands/1","steps":[]}""",
            ["inconnue"] = """{"format":"lammecad-commands/1","steps":[{"id":"file.delete.everything"}]}""",
            ["récursion"] = """{"format":"lammecad-commands/1","steps":[{"id":"macro.record"}]}""",
            ["deux paramètres"] = """{"format":"lammecad-commands/1","steps":[{"id":"a.text","text":"x","flag":true}]}""",
            ["propriété inconnue"] = """{"format":"lammecad-commands/1","steps":[{"id":"a.text","script":"rm"}]}""",
            ["entier faux"] = """{"format":"lammecad-commands/1","steps":[{"id":"a.text","number":2.5,"integer":true}]}""",
            ["sans format"] = """{"steps":[{"id":"a.text"}]}""",
            ["pas du json"] = "{{{",
        };
        foreach (var (why, text) in bad)
            FluentActions.Invoking(() => CommandScript.Parse(text, Known)).Should().Throw<FormatException>(why);
        FluentActions.Invoking(() => CommandScript.Parse(new string(' ', CommandScript.MaxInput + 1), Known)).Should().Throw<FormatException>();
        log.Should().BeEmpty("la lecture n'exécute rien");
    }
}
