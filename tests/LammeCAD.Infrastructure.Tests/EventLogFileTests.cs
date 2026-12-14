using System.Text;
using FluentAssertions;
using LammeCAD.Infrastructure.Diagnostics;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Journal d'événements persistant : lignes horodatées, rotation à une génération, jamais d'exception.</summary>
public sealed class EventLogFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-events-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static string Shared(string path)
    {
        using var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(read, Encoding.UTF8).ReadToEnd();
    }

    [Fact]
    public void Messages_are_written_one_per_line_with_an_iso_timestamp_and_can_be_read_while_open()
    {
        using var log = new EventLogFile(_dir);
        log.Append(new DateTime(2026, 12, 14, 9, 5, 7), "Projet ouvert : été.vcad");
        log.Append(new DateTime(2026, 12, 14, 9, 5, 8), "ligne 1\r\nligne 2");
        log.Append(new DateTime(2026, 12, 14, 9, 5, 9), new string('x', EventLogFile.MaxLine + 50));

        using var read = new FileStream(log.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var lines = new StreamReader(read, Encoding.UTF8).ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(3);
        lines[0].Should().Be("2026-12-14T09:05:07  Projet ouvert : été.vcad");
        lines[1].Should().Be("2026-12-14T09:05:08  ligne 1 ligne 2");
        lines[2].Should().HaveLength(21 + EventLogFile.MaxLine + 1).And.EndWith("x…");
    }

    [Fact]
    public void Past_the_size_limit_the_file_becomes_the_previous_generation()
    {
        using var log = new EventLogFile(_dir);
        var big = new string('a', 3000);
        for (int i = 0; i < EventLogFile.MaxBytes / 3000 + 2; i++) log.Append(DateTime.Now, big);
        File.Exists(Path.Combine(_dir, EventLogFile.OldFileName)).Should().BeTrue();
        new FileInfo(Path.Combine(_dir, EventLogFile.OldFileName)).Length.Should().BeGreaterThan(EventLogFile.MaxBytes);
        log.Append(DateTime.Now, "après rotation");
        new FileInfo(log.FilePath).Length.Should().BeLessThan(EventLogFile.MaxBytes);
        Shared(log.FilePath).Should().EndWith("après rotation" + Environment.NewLine);
    }

    [Fact]
    public void An_unwritable_folder_disables_the_log_without_throwing()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "fichier");
        File.WriteAllText(blocker, "");
        using var log = new EventLogFile(Path.Combine(blocker, "sous-dossier"));   // un fichier n'est pas un dossier
        var act = () => log.Append(DateTime.Now, "message");
        act.Should().NotThrow();
        log.Enabled.Should().BeFalse();
        log.Ensure().Should().BeNull();
    }
}
