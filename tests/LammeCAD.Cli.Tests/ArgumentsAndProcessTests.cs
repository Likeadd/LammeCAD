using System.Diagnostics;
using FluentAssertions;
using Xunit;

namespace LammeCAD.Cli.Tests;

public class ArgumentsTests
{
    private static readonly CommandSpec Spec = new("t", new HashSet<string> { "--a", "--b" }, new HashSet<string> { "--f" });

    [Fact]
    public void Values_flags_equals_form_and_positionals_are_parsed()
    {
        var a = CliArguments.Parse(new[] { "x.vcad", "--a", "1", "--b=2", "--f", "y", "--", "--z" }, Spec);
        a.Positional.Should().Equal("x.vcad", "y", "--z");
        a.Value("--a").Should().Be("1");
        a.Value("--b").Should().Be("2");
        a.Has("--f").Should().BeTrue();
        a.Has("--g").Should().BeFalse();
    }

    [Theory]
    [InlineData("--unknown")] [InlineData("-x")] [InlineData("--a")] [InlineData("--a=")] [InlineData("--f=1")]
    public void Violations_are_usage_errors(string arg) =>
        FluentActions.Invoking(() => CliArguments.Parse(new[] { arg }, Spec)).Should().Throw<UsageException>();

    [Fact]
    public void Repeated_options_and_missing_values_are_usage_errors()
    {
        FluentActions.Invoking(() => CliArguments.Parse(new[] { "--a", "1", "--a", "2" }, Spec)).Should().Throw<UsageException>();
        FluentActions.Invoking(() => CliArguments.Parse(new[] { "--a", "--b", "2" }, Spec)).Should().Throw<UsageException>();
        FluentActions.Invoking(() => CliArguments.Parse(new[] { "--f", "--f" }, Spec)).Should().Throw<UsageException>();
    }

    [Fact]
    public void Choice_rejects_values_outside_the_list()
    {
        var a = CliArguments.Parse(new[] { "--a", "zzz" }, Spec);
        a.Choice("--b", "d", "d", "e").Should().Be("d");
        FluentActions.Invoking(() => a.Choice("--a", "d", "d", "e")).Should().Throw<UsageException>();
    }

    [Fact]
    public void CliText_replaces_control_characters_but_keeps_tabs()
    {
        CliText.Clean("a\u001b[0mb\tc\u007fd\u0085e\nf").Should().Be("a�[0mb\tc�d�e�f");
        CliText.Clean(null).Should().BeEmpty();
        CliText.Clean("propre é").Should().Be("propre é");
    }
}

public class ProcessSmokeTest
{
    [Fact]
    public void The_real_binary_prints_its_version_and_reports_usage_errors()
    {
        var dll = typeof(CliApp).Assembly.Location;
        (int Code, string Out, string Err) Run(params string[] args)
        {
            var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.ArgumentList.Add(dll);
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            var e = p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, o, e);
        }
        var v = Run("--version");
        v.Code.Should().Be(0);
        v.Out.Should().StartWith("lammecad ").And.EndWith("\n").And.NotContain("\r");
        var bad = Run("check");
        bad.Code.Should().Be(2);
        bad.Out.Should().BeEmpty();
        bad.Err.Should().Contain("Usage");
        Run("check", "absent.vcad").Code.Should().Be(3);
    }
}
