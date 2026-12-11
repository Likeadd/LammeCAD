using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;
using Xunit;

namespace LammeCAD.Domain.Tests.Projects;

/// <summary>Signataires par folio, nom de pièce jointe sûr, glossaire CSV (entrée non fiable) et traduction des sorties.</summary>
public class ProjectContentTests
{
    private static ProjectInfo Info(params (string Key, string Value)[] settings) =>
        new() { Id = EntityId.New(), Settings = settings.Aggregate(ValueMap.Empty, (m, s) => m.With(s.Key, s.Value)) };

    [Fact]
    public void Title_block_signatures_take_the_folio_value_before_the_project_value()
    {
        var info = Info((FolioSignatures.CheckedBy, "Projet"), (FolioSignatures.ApprovedBy, "Chef"));
        var folio = new Folio { Id = EntityId.New(), Properties = ValueMap.Empty.With(FolioSignatures.CheckedBy, "Folio").With(FolioSignatures.ApprovedBy, "  ") };
        var fields = TitleBlocks.Fields(info, folio, 1);
        fields[FolioSignatures.CheckedBy].Should().Be("Folio");
        fields[FolioSignatures.ApprovedBy].Should().Be("Chef", "un blanc sur le folio suit le projet");
        fields[FolioSignatures.DrawnDate].Should().BeEmpty();
        FolioSignatures.Error(new string('a', 65)).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("notice.pdf", true)]
    [InlineData("PV essai (2).docx", true)]
    [InlineData("..\\secret.txt", false)]
    [InlineData("a/b.pdf", false)]
    [InlineData("CON.txt", false)]
    [InlineData("com1", false)]
    [InlineData("fin.", false)]
    [InlineData("CONIN$", false)]
    [InlineData("CON .txt", false)]
    [InlineData("", false)]
    public void Attachment_names_are_plain_safe_file_names(string name, bool valid) =>
        (ProjectAttachment.NameError(name) == null).Should().Be(valid);

    [Fact]
    public void Attachment_size_is_bounded_and_empty_files_are_refused()
    {
        ProjectAttachment.Check(new ProjectAttachment { Id = EntityId.New(), Name = "a.pdf", Data = new byte[] { 1 } }).Should().BeNull();
        ProjectAttachment.Check(new ProjectAttachment { Id = EntityId.New(), Name = "a.pdf" }).Should().NotBeNull();
        ProjectAttachment.Check(new ProjectAttachment { Id = EntityId.New(), Name = "a.pdf", Data = new byte[ProjectAttachment.MaxBytes + 1] }).Should().NotBeNull();
    }

    [Fact]
    public void Csv_round_trips_quotes_separators_and_keeps_unused_glossary_entries()
    {
        var glossary = new TextGlossary
        {
            Id = EntityId.New(),
            Entries = ValueList.Of(new GlossaryEntry("Ancien", ValueMap.Empty.With("en", "Old")), new GlossaryEntry("Pompe; \"P1\"", ValueMap.Empty.With("de", "Pumpe; \"P1\""))),
        };
        var csv = ProjectTranslation.ToCsv(new[] { "Moteur", "Pompe; \"P1\"" }, glossary);
        csv.Should().StartWith("source;fr;en;de;es\r\n");
        var (entries, errors) = ProjectTranslation.FromCsv("\uFEFF" + csv);
        errors.Should().BeEmpty();
        entries.Select(e => e.Source).Should().Equal("Pompe; \"P1\"", "Ancien");
        entries[0].Translations["de"].Should().Be("Pumpe; \"P1\"");
    }

    [Fact]
    public void Spreadsheet_quirks_are_tolerated_and_formula_like_cells_are_protected()
    {
        var csv = ProjectTranslation.ToCsv(new[] { "+24V", "-K1", "=A1" }, null);
        csv.Should().Contain("'+24V;").And.Contain("'-K1;").And.Contain("'=A1;");
        // « ; » final de l'en-tête, fins de ligne CR seules, cellules vides en trop, préfixe « ' » retiré
        var (entries, errors) = ProjectTranslation.FromCsv("source;en;\r'+24V;'+24 V DC;\rK1;Relay;;\r");
        errors.Should().BeEmpty();
        entries.Select(e => (e.Source, e.Translations["en"])).Should().Equal(("+24V", "+24 V DC"), ("K1", "Relay"));
    }

    [Fact]
    public void Csv_errors_name_the_physical_line_and_are_capped()
    {
        var (_, errors) = ProjectTranslation.FromCsv("source;en\r\n\"A\r\nB\";x\r\n;y\r\n");
        errors.Should().ContainSingle().Which.Should().StartWith("ligne 4");
        ProjectTranslation.FromCsv("source;" + string.Join(';', Enumerable.Repeat("zz", 100000))).Errors.Should().HaveCount(1);
        ProjectTranslation.FromCsv("source;en\r\n" + new string('a', TextGlossary.MaxText + 1) + ";b\r\n").Errors.Single().Should().StartWith("ligne 2");
    }

    [Theory]
    [InlineData("texte;en\r\nA;B\r\n")]
    [InlineData("source;xx\r\nA;B\r\n")]
    [InlineData("source;en\r\nA;B;C\r\n")]
    [InlineData("source;en\r\nA;\"B\r\n")]
    [InlineData("source;en\r\nA;B\"C\r\n")]
    [InlineData("source;en\r\nA;B\r\nA;C\r\n")]
    [InlineData("source;en;en\r\nA;B;C\r\n")]
    public void Malformed_csv_is_refused_as_a_whole(string csv)
    {
        var (entries, errors) = ProjectTranslation.FromCsv(csv);
        errors.Should().NotBeEmpty();
        entries.Should().BeEmpty();
    }

    [Fact]
    public void Output_language_translates_free_texts_and_folio_title_only_in_outputs()
    {
        var info = Info((ProjectTranslation.Setting, "en"));
        var folio = new Folio { Id = EntityId.New(), Title = "Puissance" };
        var text = new TextItem { Id = EntityId.New(), FolioId = folio.Id, Text = "Armoire" };
        var other = new TextItem { Id = EntityId.New(), FolioId = folio.Id, Text = "Sans traduction" };
        var glossary = new TextGlossary
        {
            Id = EntityId.New(),
            Entries = ValueList.Of(new GlossaryEntry("Armoire", ValueMap.Empty.With("en", "Cabinet")), new GlossaryEntry("Puissance", ValueMap.Empty.With("en", "Power"))),
        };
        var entities = new List<Entity> { info, folio, text, other, glossary };
        var tr = ProjectTranslation.Translator(entities, info);
        tr("Armoire").Should().Be("Cabinet");
        tr("Sans traduction").Should().Be("Sans traduction");
        ProjectTranslation.Translator(entities, info with { Settings = ValueMap.Empty })("Armoire").Should().Be("Armoire");
        ProjectTranslation.Texts(entities).Should().Equal("Armoire", "Puissance", "Sans traduction");
        TextGlossary.Check(glossary with { Entries = ValueList.Of(new GlossaryEntry("A", ValueMap.Empty.With("it", "x"))) }).Should().NotBeNull();
    }
}
