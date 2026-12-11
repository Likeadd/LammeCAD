using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Projects;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using Xunit;

namespace LammeCAD.Application.Tests;

/// <summary>Contenu documentaire : une étape d'annulation par action, refus sans écriture.</summary>
public class ProjectContentServiceTests
{
    [Fact]
    public void Attachments_get_unique_names_and_each_change_is_one_undo_step()
    {
        var doc = ProjectDocument.CreateNew("T");
        var svc = new ProjectContentService(doc);
        int steps = doc.UndoHistory.Count;
        svc.AddAttachment("plan.pdf", new byte[] { 1 });
        var second = svc.AddAttachment(@"D:\x\PLAN.pdf", new byte[] { 2 });
        second.Name.Should().Be("PLAN (2).pdf");
        doc.UndoHistory.Count.Should().Be(steps + 2);
        FluentActions.Invoking(() => svc.AddAttachment("vide.pdf", Array.Empty<byte>())).Should().Throw<ArgumentException>();
        svc.RemoveAttachment(second.Id);
        svc.Attachments.Select(a => a.Name).Should().Equal("plan.pdf");
        doc.Undo();
        svc.Attachments.Should().HaveCount(2);
    }

    [Fact]
    public void Total_attachment_size_is_bounded_and_long_duplicate_names_still_fit()
    {
        var doc = ProjectDocument.CreateNew("T");
        var svc = new ProjectContentService(doc);
        var big = new byte[ProjectAttachment.MaxBytes];
        int fits = (int)(ProjectAttachment.MaxTotalBytes / ProjectAttachment.MaxBytes);
        for (int i = 0; i < fits; i++) svc.AddAttachment($"f{i}.bin", big);
        int steps = doc.UndoHistory.Count;
        FluentActions.Invoking(() => svc.AddAttachment("trop.bin", big)).Should().Throw<InvalidOperationException>();
        doc.UndoHistory.Count.Should().Be(steps);

        var doc2 = ProjectDocument.CreateNew("T");
        var svc2 = new ProjectContentService(doc2);
        var name = new string('a', ProjectAttachment.MaxName - 4) + ".pdf";
        svc2.AddAttachment(name, new byte[] { 1 });
        var second = svc2.AddAttachment(name, new byte[] { 2 });
        second.Name.Length.Should().BeLessThanOrEqualTo(ProjectAttachment.MaxName);
        second.Name.Should().EndWith(" (2).pdf");
    }

    [Fact]
    public void Import_reports_sources_absent_from_the_project()
    {
        var doc = ProjectDocument.CreateNew("T");
        var svc = new ProjectContentService(doc);
        svc.ImportTranslations("source;en\r\nTexte inconnu;Unknown\r\n").Unknown.Should().Be(1);
    }

    [Fact]
    public void Refused_translations_and_signatures_write_nothing_and_import_replaces_the_glossary()
    {
        var doc = ProjectDocument.CreateNew("T");
        var svc = new ProjectContentService(doc);
        int steps = doc.UndoHistory.Count;
        svc.ImportTranslations("source;it\r\nA;B\r\n").Errors.Should().NotBeEmpty();
        FluentActions.Invoking(() => svc.SetOutputLanguage("it")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetSignatures(null, new Dictionary<string, string> { ["titleblock.company"] = "x" })).Should().Throw<ArgumentException>();
        doc.UndoHistory.Count.Should().Be(steps);

        svc.ImportTranslations("source;en\r\nA;B\r\n").Entries.Should().Be(1);
        svc.ImportTranslations("source;de\r\nC;D\r\nE;F\r\n").Entries.Should().Be(2);
        doc.All<TextGlossary>().Should().ContainSingle().Which.Entries.Select(e => e.Source).Should().Equal("C", "E");
        svc.SetSignatures(null, new Dictionary<string, string> { [FolioSignatures.DrawnBy] = "A. B." }).Should().BeTrue();
        svc.SetSignatures(null, new Dictionary<string, string> { [FolioSignatures.DrawnBy] = "A. B." }).Should().BeFalse();
        svc.ExportTranslations().Should().Contain("C;;;D;");
    }
}
