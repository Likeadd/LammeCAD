using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Audit design et UX du 22/12/2026 : boutons qui nomment l'action, erreurs lisibles, colonnes de nombres à droite, vues vides utiles.</summary>
[Collection("MainWindow")]
public class DesignAuditTests
{
    private sealed record Row(IReadOnlyList<string> Cells);

    [Theory]
    [InlineData("12", true)]
    [InlineData("-2,5", true)]
    [InlineData("1 250,75", true)]
    [InlineData("6 kA", true)]
    [InlineData("0,8 %", true)]
    [InlineData("0", true)]
    [InlineData("042", false)]
    [InlineData("K1", false)]
    [InlineData("24V", false)]
    [InlineData("2026-12-22", false)]
    [InlineData("", false)]
    public void Numbers_are_told_from_tags(string text, bool expected) => NumericColumns.IsNumber(text).Should().Be(expected);

    [Fact]
    public void A_column_is_numeric_when_every_known_value_is_a_number()
    {
        NumericColumns.AreNumbers(new[] { "1", "?", "", "12,5" }).Should().BeTrue();
        NumericColumns.AreNumbers(new[] { "1", "X1" }).Should().BeFalse();
        NumericColumns.AreNumbers(new[] { "", null }).Should().BeFalse("colonne vide : rien à aligner");
    }

    [Fact]
    public void Only_number_columns_are_right_aligned_and_they_follow_the_rows()
    {
        ThemeHotSwitchTests.OnSta(() =>
        {
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { new Row(new[] { "K1", "4" }), new Row(new[] { "K2", "12" }) } };
            for (int i = 0; i < 2; i++) grid.Columns.Add(new DataGridTextColumn { Header = "c", Binding = new Binding($"Cells[{i}]") });
            NumericColumns.Align(grid);
            grid.Columns.Select(NumericColumns.IsNumeric).Should().Equal(false, true);
            ((DataGridTextColumn)grid.Columns[1]).ElementStyle.Setters.OfType<Setter>().Should().Contain(s => s.Property == TextBlock.TextAlignmentProperty && Equals(s.Value, TextAlignment.Right));

            grid.ItemsSource = new[] { new Row(new[] { "3", "X" }) };
            NumericColumns.Align(grid);
            grid.Columns.Select(NumericColumns.IsNumeric).Should().Equal(true, false);
            return 0;
        });
    }

    [Fact]
    public void The_accept_button_names_the_action_of_the_title()
    {
        using (Text.Use(Text.French))
        {
            DialogVerb.For(Text.Get("cmd.layer.delete")).Should().Be("Supprimer");
            DialogVerb.For(Text.Get("cmd.edit.find.replace")).Should().Be("Rechercher et remplacer");
            DialogVerb.For(Text.Get("cmd.titleblock.revision.new")).Should().Be("Créer");
            DialogVerb.For(Text.Get("cmd.cable.properties")).Should().Be("Appliquer");
            DialogVerb.For(Text.Get("cloud.signin.title")).Should().Be("Se connecter");
        }
        using (Text.Use(Text.English))
        {
            DialogVerb.For(Text.Get("cmd.layer.delete")).Should().Be("Delete");
            DialogVerb.For(Text.Get("cmd.edit.find.replace")).Should().Be("Find and replace");
            DialogVerb.For(Text.Get("cmd.cable.properties")).Should().Be("Apply");
        }
    }
}
