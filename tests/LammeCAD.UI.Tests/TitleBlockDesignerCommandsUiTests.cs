using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Printing;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Commandes de l'éditeur de cartouche et des images du projet (P26) : enregistrement, titres fr/en, enchaînement, refus sans écriture.</summary>
public class TitleBlockDesignerCommandsUiTests
{
    private static readonly string[] Commands =
    {
        "titleblock.design", "titleblock.images", "titleblock.image.add", "titleblock.image.rename", "titleblock.image.replace", "titleblock.image.remove",
    };

    private static string Png(Rig rig, string name, SKColor color)
    {
        using var bmp = new SKBitmap(16, 8);
        bmp.Erase(color);
        using var img = SKImage.FromBitmap(bmp);
        var p = Path.Combine(rig.Root, name);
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
    public void Design_opens_the_editor_on_a_copy_of_a_built_in_and_save_embeds_it_in_the_project()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        TitleBlockDesigner? opened = null;
        vm.TitleBlockDesignerOpener = (_, d) => opened = d;
        vm.Registry.Execute("titleblock.design", "standard").Should().BeTrue();
        opened.Should().NotBeNull();
        vm.LastTitleBlockDesigner.Should().BeSameAs(opened);
        opened!.DefinitionId.Should().BeNull();
        opened.AddCell(NewCellKind.Image, new Point2(130, 2), "image.client");
        vm.SaveTitleBlockDesign(opened).Should().Contain("absente", "la cellule désigne une image qui n'existe pas");
        // PNG minimal : signature, IHDR 40 × 20 (8 bits RVB), CRC factice (comme tests/_shared/ImageKit.cs)
        vm.ProjectImages.Add(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 40, 0, 0, 0, 20, 8, 2, 0, 0, 0, 0, 0, 0, 0 }, "client.png", "client");
        vm.SaveTitleBlockDesign(opened).Should().BeNull();
        var def = vm.Doc.All<TitleBlockDefinition>().Single();
        def.Template.Id.Should().Be("standard-perso");
        vm.Doc.Undo();
        vm.Doc.All<TitleBlockDefinition>().Should().BeEmpty();
    }

    [Fact]
    public void Save_returns_the_refusal_message_and_writes_nothing_when_the_template_is_invalid()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        vm.TitleBlockDesignerOpener = null;
        vm.Registry.Execute("titleblock.design", "").Should().BeTrue();
        var d = vm.LastTitleBlockDesigner!;
        d.AddCell(NewCellKind.Field, new Point2(5, 5), "champ.inconnu");
        int n = vm.Doc.UndoHistory.Count;
        vm.SaveTitleBlockDesign(d).Should().Contain("champ inconnu");
        vm.Doc.UndoHistory.Count.Should().Be(n);
    }

    [Fact]
    public void Export_writes_a_valid_vtb_file_atomically_and_refuses_an_invalid_template()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        vm.TitleBlockDesignerOpener = null;
        vm.Registry.Execute("titleblock.design", "extended");
        var d = vm.LastTitleBlockDesigner!;
        var path = Path.Combine(rig.Root, "perso.vtb");
        vm.ExportTitleBlockDesign(d, path).Should().BeNull();
        TitleBlocks.TryDecode(File.ReadAllBytes(path)).Value.Should().Be(d.Template);
        d.SetSize(-5, 10);
        vm.ExportTitleBlockDesign(d, Path.Combine(rig.Root, "bad.vtb")).Should().NotBeNull();
        File.Exists(Path.Combine(rig.Root, "bad.vtb")).Should().BeFalse();
    }

    [Fact]
    public void Image_commands_add_rename_replace_and_remove_through_transactions_and_undo()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(Png(rig, "societe.png", SKColors.Red), "societe")).Should().BeTrue();
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(Png(rig, "certif.png", SKColors.Blue))).Should().BeTrue();
        var images = vm.ProjectImages.List();
        images.Select(i => i.Image.Name).Should().BeEquivalentTo("societe", "certif");

        var id = images.Single(i => i.Image.Name == "certif").Image.Id;
        vm.Registry.Execute("titleblock.image.rename", new ProjectImageArgs(Name: "iso9001", Id: id));
        vm.Doc.Get<ImageAsset>(id)!.Name.Should().Be("iso9001");
        vm.Registry.Execute("titleblock.image.replace", new ProjectImageArgs(Png(rig, "new.png", SKColors.Green), Id: id));
        vm.Doc.Get<ImageAsset>(id)!.Name.Should().Be("iso9001");
        vm.Registry.Execute("titleblock.image.remove", new ProjectImageArgs(Id: id));
        vm.Doc.Get<ImageAsset>(id).Should().BeNull();
        vm.Doc.Undo();
        vm.Doc.Get<ImageAsset>(id).Should().NotBeNull();
    }

    [Fact]
    public void Image_refusals_are_reported_without_any_write()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(Png(rig, "a.png", SKColors.Red), "a"));
        var a = vm.ProjectImages.List().Single().Image;
        int n = vm.Doc.UndoHistory.Count;

        var bad = Path.Combine(rig.Root, "x.png");
        File.WriteAllText(bad, "pas une image");
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(bad, "b"));
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(Path.Combine(rig.Root, "absent.png"), "c"));
        vm.Registry.Execute("titleblock.image.add", new ProjectImageArgs(Png(rig, "d.png", SKColors.Red), "a"));
        vm.Registry.Execute("titleblock.image.rename", new ProjectImageArgs(Name: "logo", Id: a.Id));
        vm.Registry.Execute("titleblock.image.rename", new ProjectImageArgs(Name: "x"));

        vm.Doc.UndoHistory.Count.Should().Be(n);
        ui.Messages.Count(m => m.StartsWith("warn:")).Should().Be(5);

        // image utilisée : suppression refusée
        var svc = vm.TitleBlockDesign;
        var d = svc.Open("");
        d.AddCell(NewCellKind.Image, new Point2(2, 2), "image.a");
        svc.Save(d);
        n = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("titleblock.image.remove", new ProjectImageArgs(Id: a.Id));
        vm.Doc.UndoHistory.Count.Should().Be(n);
        vm.Doc.Get<ImageAsset>(a.Id).Should().NotBeNull();
    }

    [Fact]
    public void Images_command_opens_the_window_hook()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        int opened = 0;
        vm.ProjectImagesOpener = _ => opened++;
        vm.Registry.Execute("titleblock.images", null).Should().BeTrue();
        opened.Should().Be(1);
    }
}
