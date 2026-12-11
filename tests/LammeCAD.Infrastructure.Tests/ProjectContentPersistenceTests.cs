using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Projects;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Pièces jointes, glossaire, signataires et langue de sortie : relus à l'identique depuis le fichier projet.</summary>
public class ProjectContentPersistenceTests
{
    [Fact]
    public void Attachments_glossary_signatures_and_output_language_round_trip()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P");
        var svc = new ProjectContentService(doc);
        var bytes = Enumerable.Range(0, 70000).Select(i => (byte)(i * 7)).ToArray();
        var a = svc.AddAttachment(@"C:\docs\notice.pdf", bytes, "Notice moteur");
        svc.ImportTranslations("source;en\r\nArmoire;Cabinet\r\n").Errors.Should().BeEmpty();
        svc.SetOutputLanguage("en");
        var folio = doc.All<Folio>().First();
        svc.SetSignatures(folio.Id, new Dictionary<string, string> { [FolioSignatures.ApprovedBy] = "J. Martin", [FolioSignatures.ApprovedDate] = "2026-12-11" });

        var path = t.File("c.vcad");
        ProjectStore.Save(doc, path);
        var back = ProjectStore.Open(path);
        foreach (var e in doc.Entities) back.Get(e.Id).Should().Be(e);
        back.Get<ProjectAttachment>(a.Id)!.Data.Should().Equal(bytes);
        back.Get<ProjectAttachment>(a.Id)!.Name.Should().Be("notice.pdf");
        new ProjectContentService(back).Glossary!.Entries.Single().Translations["en"].Should().Be("Cabinet");
        FolioSignatures.Of(back.Info, back.Get<Folio>(folio.Id)!, FolioSignatures.ApprovedBy).Should().Be("J. Martin");
        ProjectTranslation.Language(back.Info).Should().Be("en");
    }
}
