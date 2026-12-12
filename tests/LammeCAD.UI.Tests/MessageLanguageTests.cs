using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Les boîtes de message suivent la langue de l'interface, pas celle de Windows.</summary>
public class MessageLanguageTests
{
    [Fact]
    public void Message_buttons_are_translated_in_the_interface_language()
    {
        MessageWindow.ButtonLabels(MessageButtons.YesNoCancel, Text.ForLanguage("fr")).Should().Equal("Oui", "Non", "Annuler");
        MessageWindow.ButtonLabels(MessageButtons.YesNoCancel, Text.ForLanguage("en")).Should().Equal("Yes", "No", "Cancel");
        MessageWindow.ButtonLabels(MessageButtons.Ok, Text.ForLanguage("fr")).Should().Equal("OK");
    }

    [Fact]
    public void The_interface_never_uses_the_untranslated_Windows_message_box()
    {
        var ui = Path.Combine(RealSymbols.Root(), "src", "LammeCAD.UI");
        var offenders = Directory.EnumerateFiles(ui, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("MessageBox.Show("))
            .Select(Path.GetFileName);
        offenders.Should().BeEmpty("MessageBox prend ses boutons dans la langue de Windows : utiliser MessageWindow");
    }
}
