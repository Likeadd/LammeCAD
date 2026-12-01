using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Commandes « logo du cartouche » et « Nouvelle révision » (F-13) : enregistrement, titres fr/en, enchaînement, refus.</summary>
public class TitleBlockLogoCommandsUiTests
{
    private static readonly string[] Commands = { "titleblock.logo.set", "titleblock.logo.remove", "titleblock.revision.new" };

    private static string RealPng(Rig rig)
    {
        using var bmp = new SKBitmap(16, 8);
        bmp.Erase(SKColors.Green);
        using var img = SKImage.FromBitmap(bmp);
        var p = Path.Combine(rig.Root, "logo.png");
        File.WriteAllBytes(p, img.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        return p;
    }

    [Fact]
    public void Commands_are_registered_with_french_and_english_titles()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        foreach (var id in Commands)
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            Text.Get("cmd." + id, Text.French).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, Text.English).Should().NotBe(Text.Get("cmd." + id, Text.French), id);
        }
    }

    [Fact]
    public void Logo_and_revision_commands_run_through_transactions_and_undo()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        vm.Registry.Execute("titleblock.logo.set", RealPng(rig)).Should().BeTrue();
        vm.TitleBlockEdit.Logo.Should().NotBeNull();
        vm.Registry.Execute("titleblock.revision.new", new NewRevisionRequest("", "2026-05-06", "JD", "test", true)).Should().BeTrue();
        vm.Doc.Info!.Revisions.Should().ContainSingle();
        vm.Doc.Undo();
        vm.Doc.Info!.Revisions.Count.Should().Be(0);
        vm.Registry.Execute("titleblock.logo.remove", null).Should().BeTrue();
        vm.TitleBlockEdit.Logo.Should().BeNull();
        vm.Doc.All<ImageAsset>().Should().BeEmpty();
    }

    [Fact]
    public void A_non_image_file_is_refused_with_a_message_and_no_change()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        var bad = Path.Combine(rig.Root, "x.png");
        File.WriteAllText(bad, "ceci n'est pas une image");
        int n = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("titleblock.logo.set", bad);
        vm.Doc.UndoHistory.Count.Should().Be(n);
        vm.Doc.All<ImageAsset>().Should().BeEmpty();

        vm.Registry.Execute("titleblock.logo.set", Path.Combine(rig.Root, "absent.png"));
        vm.Doc.UndoHistory.Count.Should().Be(n);
    }

    [Fact]
    public void Full_title_block_is_proposed_among_the_built_in_ones()
    {
        TitleBlocks.Find("full", Array.Empty<TitleBlockDefinition>()).Should().Be(TitleBlocks.Full);
    }
}
